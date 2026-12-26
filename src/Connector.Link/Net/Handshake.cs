using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using Connector.Core;

namespace Connector.Platform.Net;

public sealed class VersionMismatchException() : IOException("The two machines run different versions.");

/// <summary>An open, encrypted connection to a peer whose certificate and name are known.</summary>
internal sealed record Link(SslStream Stream, string PeerName, string PeerCertSha256Hex, IPAddress PeerAddress);

/// <summary>TLS setup shared by both ends.</summary>
internal static class Handshake
{
    public static readonly SslApplicationProtocol Control = new("deskmate-control"), Pair = new("deskmate-pair");
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);
    /// <summary>For pairing, once the machine was reached: an old phone that has only just started the app is slow the first time.</summary>
    public static readonly TimeSpan PairTimeout = TimeSpan.FromSeconds(15);

    public static async Task<SslStream> ServerAsync(TcpClient tcp, X509Certificate2 cert, CancellationToken ct)
    {
        tcp.NoDelay = true;
        var ssl = new SslStream(tcp.GetStream());
        await ssl.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
        {
            ServerCertificateContext = SslStreamCertificateContext.Create(cert, null, offline: true),
            ClientCertificateRequired = true,
            // Trust comes from pairing, not from a certificate authority. Callers check the hash.
            RemoteCertificateValidationCallback = (_, c, _, _) => c is not null,
            EnabledSslProtocols = SslProtocols.Tls13,
            ApplicationProtocols = [Control, Pair],
            AllowTlsResume = false,
        }, ct).ConfigureAwait(false);
        return ssl;
    }

    public static async Task<SslStream> ClientAsync(TcpClient tcp, X509Certificate2 cert, SslApplicationProtocol purpose, CancellationToken ct)
    {
        tcp.NoDelay = true;
        var ssl = new SslStream(tcp.GetStream());
        await ssl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
        {
            TargetHost = "deskmate",
            ClientCertificateContext = SslStreamCertificateContext.Create(cert, null, offline: true),
            RemoteCertificateValidationCallback = (_, c, _, _) => c is not null,
            EnabledSslProtocols = SslProtocols.Tls13,
            ApplicationProtocols = [purpose],
            AllowTlsResume = false,
        }, ct).ConfigureAwait(false);
        return ssl;
    }

    public static string PeerHash(SslStream ssl) =>
        MachineCertificate.Sha256Hex(ssl.RemoteCertificate ?? throw new InvalidDataException("The peer has no certificate."));

    public static async Task<Link> HelloAsync(SslStream ssl, TcpClient tcp, int version, string machineName, CancellationToken ct)
    {
        await ssl.WriteAsync(MessageCodec.Encode(new Hello(version, machineName)), ct).ConfigureAwait(false);
        var hello = await ExpectAsync<Hello>(ssl, ct).ConfigureAwait(false);
        if (hello.ProtocolVersion != version) throw new VersionMismatchException();
        var address = ((IPEndPoint)tcp.Client.RemoteEndPoint!).Address;
        return new(ssl, CleanName(hello.MachineName), PeerHash(ssl), address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address);
    }

    public static async Task<T> ExpectAsync<T>(Stream s, CancellationToken ct) where T : ControlMessage =>
        await MessageCodec.ReadAsync(s, ct).ConfigureAwait(false) switch
        {
            T m => m,
            null => throw new IOException("The other machine closed the connection."),
            _ => throw new InvalidDataException("Unexpected message."),
        };

    /// <summary>Names come from the network and are shown to the user.</summary>
    public static string CleanName(string name)
    {
        var s = new string([.. name.Where(c => !char.IsControl(c))]).Trim();
        return s.Length == 0 ? "?" : s.Length > 64 ? s[..64] : s;
    }
}
