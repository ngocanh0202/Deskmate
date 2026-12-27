using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using Connector.Core;

namespace Connector.Platform.Net;

/// <summary>The PC's end. Every failure to connect or pair surfaces as an <see cref="IOException"/>.</summary>
public sealed class PcConnector(X509Certificate2 cert, string machineName)
{
    /// <summary>A tunnel goes round by a data centre, and the name may have to be asked for twice.</summary>
    static readonly TimeSpan WebTimeout = TimeSpan.FromSeconds(15);
    internal int Version { get; set; } = MessageCodec.ProtocolVersion;

    /// <exception cref="VersionMismatchException">The laptop runs a different version.</exception>
    public Task<ControlChannel> ConnectAsync(IPEndPoint ep, string pairedCert, CancellationToken ct) =>
        OpenAsync(ep, Handshake.Control, pairedCert, (link, _) => Task.FromResult(new ControlChannel(link)), ct);

    public Task<PairingSession> PairAsync(IPEndPoint ep, CancellationToken ct) =>
        OpenAsync(ep, Handshake.Pair, null, (link, t) => PairingSession.AsPcAsync(link, MachineCertificate.Sha256Hex(cert), t), ct);

    /// <summary>For remote control on the same network.</summary>
    public Task<RemoteLink> OpenRemoteAsync(IPEndPoint ep, string pairedCert, CancellationToken ct) =>
        OpenAsync(ep, Handshake.Remote, pairedCert, (link, _) => Task.FromResult(new RemoteLink(link, direct: true)), ct);

    /// <summary>For remote control through a tunnel, which sees nothing of what goes through.</summary>
    public Task<RemoteLink> OpenRemoteAsync(Uri web, string pairedCert, CancellationToken ct) =>
        OpenAsync(async t => (await WebLink.ConnectAsync(web, t).ConfigureAwait(false), IPAddress.None), WebTimeout, Handshake.Remote, pairedCert,
            (link, _) => Task.FromResult(new RemoteLink(link, direct: false)), ct);

    /// <summary>For reading copied files, in the direction <paramref name="hello"/> says.</summary>
    public Task<FileLink> OpenFilesAsync(IPEndPoint ep, string pairedCert, FilesHello hello, CancellationToken ct) =>
        OpenAsync(ep, Handshake.Files, pairedCert, async (link, t) =>
        {
            await link.Stream.WriteAsync(MessageCodec.Encode(hello), t).ConfigureAwait(false);
            return new FileLink(link);
        }, ct);

    async Task<T> OpenAsync<T>(IPEndPoint ep, SslApplicationProtocol purpose, string? expectedCert,
        Func<Link, CancellationToken, Task<T>> finish, CancellationToken ct)
    {
        var tcp = new TcpClient(AddressFamily.InterNetwork) { NoDelay = true };
        try
        {
            return await OpenAsync(async t => { await tcp.ConnectAsync(ep, t).ConfigureAwait(false); if (purpose == Handshake.Files) FileLink.KeepAlive(tcp.Client); return (tcp.GetStream(), ep.Address); }, Handshake.Timeout, purpose, expectedCert, finish, ct).ConfigureAwait(false);
        }
        catch { tcp.Dispose(); throw; }
    }

    async Task<T> OpenAsync<T>(Func<CancellationToken, Task<(Stream, IPAddress)>> open, TimeSpan timeout, SslApplicationProtocol purpose, string? expectedCert,
        Func<Link, CancellationToken, Task<T>> finish, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(timeout);
        Stream? stream = null;
        try
        {
            (stream, var address) = await open(limit.Token).ConfigureAwait(false);
            if (purpose == Handshake.Pair) limit.CancelAfter(Handshake.PairTimeout);
            var ssl = await Handshake.ClientAsync(stream, cert, purpose, limit.Token).ConfigureAwait(false);
            if (expectedCert is not null && Handshake.PeerHash(ssl) != expectedCert)
                throw new IOException("This is not the paired laptop.");
            var link = await Handshake.HelloAsync(ssl, address, Version, machineName, limit.Token).ConfigureAwait(false);
            return await finish(link, limit.Token).ConfigureAwait(false);
        }
        catch (Exception e)
        {
            stream?.Dispose();
            if (e is IOException) throw;
            ct.ThrowIfCancellationRequested();
            if (e is SocketException or AuthenticationException or InvalidDataException or OperationCanceledException or ObjectDisposedException)
                throw new IOException("Could not connect to the laptop.", e);
            throw;
        }
    }
}
