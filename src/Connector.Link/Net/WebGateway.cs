using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;

namespace Connector.Platform.Net;

/// <summary>
/// What a tunnel program on this machine talks to. It turns a WebSocket on the secret path into a plain stream, and shows
/// nothing to anyone else. The stream is not trusted yet: who may get in is decided by whoever accepts it.
/// </summary>
public sealed class WebGateway : IDisposable
{
    const int MaxHead = 16 * 1024, MaxWaiting = 32;
    static readonly TimeSpan HeadLimit = TimeSpan.FromSeconds(5);

    readonly TcpListener _tcp = new(IPAddress.Loopback, 0);
    readonly Func<string?> _token;
    readonly Action<Stream> _accept;
    readonly CancellationTokenSource _stop = new();
    int _waiting;

    /// <param name="token">The secret path now, without the slash. Null lets nobody in.</param>
    /// <param name="accept">Gets the stream, and disposes of it.</param>
    public WebGateway(Func<string?> token, Action<Stream> accept)
    {
        (_token, _accept) = (token, accept);
        _tcp.Start();
        _ = Task.Run(Loop);
    }

    public int Port => ((IPEndPoint)_tcp.LocalEndpoint).Port;

    async Task Loop()
    {
        while (!_stop.IsCancellationRequested)
            try
            {
                var tcp = await _tcp.AcceptTcpClientAsync(_stop.Token).ConfigureAwait(false);
                if (Interlocked.Increment(ref _waiting) > MaxWaiting) { Interlocked.Decrement(ref _waiting); tcp.Dispose(); continue; }
                _ = Task.Run(() => Handle(tcp));
            }
            catch (SocketException) { }
            catch (Exception e) when (e is OperationCanceledException or ObjectDisposedException or InvalidOperationException) { return; }
    }

    async Task Handle(TcpClient tcp)
    {
        bool handedOver = false;
        try
        {
            tcp.NoDelay = true;
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
            limit.CancelAfter(HeadLimit);
            var stream = tcp.GetStream();
            var lines = (await ReadHead(stream, limit.Token).ConfigureAwait(false)).Split("\r\n");
            var first = lines[0].Split(' ');
            if (first.Length != 3 || first[0] != "GET" || !IsSecret(first[1])) { await Answer(stream, "404 Not Found", "", limit.Token).ConfigureAwait(false); return; }
            var headers = lines.Skip(1).Select(l => l.Split(':', 2)).Where(h => h.Length == 2).ToLookup(h => h[0].Trim(), h => h[1].Trim(), StringComparer.OrdinalIgnoreCase);
            if (headers["Upgrade"].FirstOrDefault()?.Equals("websocket", StringComparison.OrdinalIgnoreCase) != true || headers["Sec-WebSocket-Key"].FirstOrDefault() is not { Length: > 0 and < 100 } key)
            {
                await Answer(stream, "200 OK", "Link này chỉ mở được trong Deskmate: trên máy chính, dán nó vào mục Điều khiển từ xa.", limit.Token).ConfigureAwait(false);
                return;
            }
            string accept = Convert.ToBase64String(SHA1.HashData(Encoding.ASCII.GetBytes(key + "258EAFA5-E914-47DA-95CA-C5AB0DC85B11"))); // as RFC 6455 has it
            await stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Accept: {accept}\r\n\r\n"), limit.Token).ConfigureAwait(false);
            var socket = WebSocket.CreateFromStream(stream, new WebSocketCreationOptions { IsServer = true, KeepAliveInterval = TimeSpan.Zero });
            handedOver = true;
            _accept(WebLink.AsStream(socket));
        }
        catch (Exception e) when (e is IOException or OperationCanceledException or ObjectDisposedException or InvalidDataException) { }
        finally
        {
            Interlocked.Decrement(ref _waiting);
            if (!handedOver) tcp.Dispose();
        }
    }

    bool IsSecret(string path) => _token() is { Length: > 0 } t && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(path), Encoding.UTF8.GetBytes("/" + t));

    /// <summary>Byte by byte, because what follows the blank line belongs to the WebSocket.</summary>
    static async Task<string> ReadHead(NetworkStream s, CancellationToken ct)
    {
        var head = new List<byte>(1024);
        var one = new byte[1];
        while (await s.ReadAsync(one, ct).ConfigureAwait(false) == 1)
        {
            head.Add(one[0]);
            if (head.Count >= 4 && one[0] == '\n' && head[^2] == '\r' && head[^3] == '\n' && head[^4] == '\r') return Encoding.Latin1.GetString([.. head]);
            if (head.Count > MaxHead) break;
        }
        throw new InvalidDataException("Not a request.");
    }

    static Task Answer(NetworkStream s, string status, string text, CancellationToken ct)
    {
        var body = Encoding.UTF8.GetBytes(text);
        return s.WriteAsync((byte[])[.. Encoding.ASCII.GetBytes($"HTTP/1.1 {status}\r\nContent-Type: text/plain; charset=utf-8\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n"), .. body], ct).AsTask();
    }

    public void Dispose() { _stop.Cancel(); _tcp.Dispose(); }
}
