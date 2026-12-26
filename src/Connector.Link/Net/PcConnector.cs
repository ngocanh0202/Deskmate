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
    internal int Version { get; set; } = MessageCodec.ProtocolVersion;

    /// <exception cref="VersionMismatchException">The laptop runs a different version.</exception>
    public Task<ControlChannel> ConnectAsync(IPEndPoint ep, string pairedCert, CancellationToken ct) =>
        OpenAsync(ep, Handshake.Control, pairedCert, (link, _) => Task.FromResult(new ControlChannel(link)), ct);

    public Task<PairingSession> PairAsync(IPEndPoint ep, CancellationToken ct) =>
        OpenAsync(ep, Handshake.Pair, null, (link, t) => PairingSession.AsPcAsync(link, MachineCertificate.Sha256Hex(cert), t), ct);

    async Task<T> OpenAsync<T>(IPEndPoint ep, SslApplicationProtocol purpose, string? expectedCert,
        Func<Link, CancellationToken, Task<T>> finish, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(Handshake.Timeout);
        var tcp = new TcpClient(AddressFamily.InterNetwork);
        try
        {
            await tcp.ConnectAsync(ep, limit.Token).ConfigureAwait(false);
            if (purpose == Handshake.Pair) limit.CancelAfter(Handshake.PairTimeout);
            var ssl = await Handshake.ClientAsync(tcp, cert, purpose, limit.Token).ConfigureAwait(false);
            if (expectedCert is not null && Handshake.PeerHash(ssl) != expectedCert)
                throw new IOException("This is not the paired laptop.");
            var link = await Handshake.HelloAsync(ssl, tcp, Version, machineName, limit.Token).ConfigureAwait(false);
            return await finish(link, limit.Token).ConfigureAwait(false);
        }
        catch (Exception e)
        {
            tcp.Dispose();
            if (e is IOException) throw;
            ct.ThrowIfCancellationRequested();
            if (e is SocketException or AuthenticationException or InvalidDataException or OperationCanceledException or ObjectDisposedException)
                throw new IOException("Could not connect to the laptop.", e);
            throw;
        }
    }
}
