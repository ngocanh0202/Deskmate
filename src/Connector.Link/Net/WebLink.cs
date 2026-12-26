using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text.Json;

namespace Connector.Platform.Net;

/// <summary>Opens a link that ends at another machine's <see cref="WebGateway"/>.</summary>
public static class WebLink
{
    static readonly HttpClient Lookup = new() { Timeout = TimeSpan.FromSeconds(5) };

    /// <summary>Closing it does not wait: whoever is silent on the other end could otherwise hold up threads here.</summary>
    internal static Stream AsStream(WebSocket socket) => WebSocketStream.Create(socket, WebSocketMessageType.Binary, closeTimeout: TimeSpan.Zero);

    /// <exception cref="IOException">Nobody answers there, or not with a WebSocket.</exception>
    public static async Task<Stream> ConnectAsync(Uri link, CancellationToken ct)
    {
        var socket = new ClientWebSocket();
        socket.Options.KeepAliveInterval = TimeSpan.Zero; // the connection inside says by itself that it is alive
        try
        {
            using var http = new HttpMessageInvoker(new SocketsHttpHandler { ConnectCallback = Open }, disposeHandler: false);
            await socket.ConnectAsync(new UriBuilder(link) { Scheme = link.Scheme == Uri.UriSchemeHttps ? "wss" : "ws" }.Uri, http, ct).ConfigureAwait(false);
            return AsStream(socket);
        }
        catch (Exception e)
        {
            socket.Dispose();
            ct.ThrowIfCancellationRequested();
            throw new IOException("The link does not answer.", e);
        }
    }

    static async ValueTask<Stream> Open(SocketsHttpConnectionContext c, CancellationToken ct)
    {
        var s = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            try { await s.ConnectAsync(c.DnsEndPoint, ct).ConfigureAwait(false); }
            // A link that is seconds old may be asked for too early, and Windows then remembers for long that there is no such name.
            catch (SocketException e) when (e.SocketErrorCode is SocketError.HostNotFound or SocketError.NoData or SocketError.TryAgain)
            {
                s.Dispose();
                s = new(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                await s.ConnectAsync(await Ask(c.DnsEndPoint.Host, ct).ConfigureAwait(false), c.DnsEndPoint.Port, ct).ConfigureAwait(false);
            }
            return new NetworkStream(s, ownsSocket: true);
        }
        catch { s.Dispose(); throw; }
    }

    static async Task<IPAddress[]> Ask(string host, CancellationToken ct)
    {
        using var q = new HttpRequestMessage(HttpMethod.Get, $"https://1.1.1.1/dns-query?name={Uri.EscapeDataString(host)}&type=A");
        q.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/dns-json"));
        using var r = await Lookup.SendAsync(q, ct).ConfigureAwait(false);
        r.EnsureSuccessStatusCode();
        using var json = JsonDocument.Parse(await r.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
        IPAddress[] found = json.RootElement.TryGetProperty("Answer", out var a) ? [.. a.EnumerateArray().Where(x => x.GetProperty("type").GetInt32() == 1).Select(x => IPAddress.Parse(x.GetProperty("data").GetString()!))] : [];
        return found.Length > 0 ? found : throw new IOException("There is no such name.");
    }
}
