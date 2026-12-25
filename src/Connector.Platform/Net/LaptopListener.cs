using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;
using Connector.Core;

namespace Connector.Platform.Net;

/// <summary>The laptop's end: accepts the paired PC, and pairing requests while <see cref="PairingOpen"/>.</summary>
public sealed class LaptopListener(X509Certificate2 cert, string machineName, int port) : IDisposable
{
    const int MaxUnauthenticated = 4;
    static readonly TimeSpan PairingLimit = TimeSpan.FromMinutes(2);

    readonly TcpListener _tcp = new(IPAddress.Any, port);
    readonly SemaphoreSlim _slots = new(MaxUnauthenticated);
    readonly CancellationTokenSource _stop = new();
    int _pairing;

    public string? PairedCert { get; set; }
    public bool PairingOpen { get; set; }
    public int LocalPort => ((IPEndPoint)_tcp.LocalEndpoint).Port;
    internal int Version { get; set; } = MessageCodec.ProtocolVersion;

    public event Action<ControlChannel>? Connected;
    public event Action<PairingSession>? PairingStarted;
    /// <summary>A known PC was turned away. "version" is the only reason today.</summary>
    public event Action<string>? Refused;

    /// <exception cref="SocketException">The port is in use.</exception>
    public void Start()
    {
        _tcp.Start();
        _ = Task.Run(AcceptLoop);
    }

    async Task AcceptLoop()
    {
        while (!_stop.IsCancellationRequested)
        {
            try
            {
                var tcp = await _tcp.AcceptTcpClientAsync(_stop.Token).ConfigureAwait(false);
                if (_slots.Wait(0)) _ = Task.Run(() => Handle(tcp));
                else tcp.Dispose();
            }
            catch (SocketException) { } // that one connection died before it was accepted
            catch (Exception e) when (e is OperationCanceledException or ObjectDisposedException or InvalidOperationException) { return; }
        }
    }

    async Task Handle(TcpClient tcp)
    {
        PairingSession? pairing = null;
        bool handedOver = false, known = false;
        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
            limit.CancelAfter(Handshake.Timeout);
            var ssl = await Handshake.ServerAsync(tcp, cert, limit.Token).ConfigureAwait(false);

            if (ssl.NegotiatedApplicationProtocol == Handshake.Control)
            {
                known = PairedCert is { } p && p == Handshake.PeerHash(ssl);
                if (!known) return;
                var link = await Handshake.HelloAsync(ssl, tcp, Version, machineName, limit.Token).ConfigureAwait(false);
                handedOver = true;
                Connected?.Invoke(new ControlChannel(link));
            }
            else if (ssl.NegotiatedApplicationProtocol == Handshake.Pair && PairingOpen && Interlocked.CompareExchange(ref _pairing, 1, 0) == 0)
            {
                try
                {
                    var link = await Handshake.HelloAsync(ssl, tcp, Version, machineName, limit.Token).ConfigureAwait(false);
                    pairing = await PairingSession.AsLaptopAsync(link, MachineCertificate.Sha256Hex(cert), limit.Token).ConfigureAwait(false);
                    handedOver = true;
                }
                finally { if (pairing is null) Volatile.Write(ref _pairing, 0); }
            }
        }
        catch (VersionMismatchException) when (known) { Refused?.Invoke("version"); }
        catch (Exception) { } // whatever a stranger sends, the listener carries on
        finally
        {
            _slots.Release();
            if (!handedOver) tcp.Dispose();
        }

        if (pairing is null) return;
        PairingStarted?.Invoke(pairing);
        await Task.WhenAny(pairing.Ended, Task.Delay(PairingLimit)).ConfigureAwait(false);
        pairing.Dispose();
        Volatile.Write(ref _pairing, 0);
    }

    public void Dispose()
    {
        _stop.Cancel();
        _tcp.Dispose();
    }
}
