using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;
using Connector.Core;

namespace Connector.Platform.Net;

/// <summary>The laptop's end: accepts the paired PC, and pairing requests while <see cref="PairingOpen"/>.</summary>
public sealed class LaptopListener(X509Certificate2 cert, string machineName, int port) : IDisposable
{
    const int MaxUnauthenticated = 32, MaxPerAddress = 4, MaxTunnel = 64;
    static readonly TimeSpan PairingLimit = TimeSpan.FromMinutes(2);

    readonly TcpListener _tcp = new(IPAddress.Any, port);
    /// <summary>Connections that have not proved who they are, by address, so one machine cannot use up the room of the others.</summary>
    readonly Dictionary<IPAddress, int> _waiting = [];
    readonly CancellationTokenSource _stop = new();
    /// <summary>The same for those that came through a tunnel, oldest first.</summary>
    readonly List<Stream> _tunnel = [];
    int _pairing;

    public string? PairedCert { get; set; }
    public bool PairingOpen { get; set; }
    public int LocalPort => ((IPEndPoint)_tcp.LocalEndpoint).Port;
    internal int Version { get; set; } = MessageCodec.ProtocolVersion;

    /// <summary>Whether the paired PC may control this machine from afar.</summary>
    public bool RemoteAllowed { get; set; }

    /// <summary>The paired PC wants to see this machine's screen. Only while <see cref="RemoteAllowed"/>.</summary>
    public event Action<RemoteLink>? RemoteConnected;
    /// <summary>The paired PC opened a connection for copied files. Without a listener it is closed.</summary>
    public event Action<FilesHello, FileLink>? FilesConnected;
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
                if (tcp.Client.RemoteEndPoint is IPEndPoint { Address: var from } && Enter(from)) _ = Task.Run(() => Handle(tcp, from));
                else tcp.Dispose();
            }
            catch (SocketException) { } // that one connection died before it was accepted
            catch (Exception e) when (e is OperationCanceledException or ObjectDisposedException or InvalidOperationException) { return; }
        }
    }

    /// <summary>For a connection that came through a tunnel. It can only be for remote control.</summary>
    public void AcceptRemote(Stream stream)
    {
        Stream? oldest = null;
        lock (_tunnel)
        {
            // Everyone comes from the same address here. Whoever has been silent the longest makes room, not the newcomer, who may be the PC.
            if (_tunnel.Count >= MaxTunnel) { oldest = _tunnel[0]; _tunnel.RemoveAt(0); }
            _tunnel.Add(stream);
        }
        oldest?.Dispose();
        _ = Task.Run(() => Handle(stream, null, direct: false));
    }

    bool Enter(IPAddress from)
    {
        lock (_waiting)
        {
            int n = _waiting.GetValueOrDefault(from);
            if (n >= MaxPerAddress || _waiting.Values.Sum() >= MaxUnauthenticated) return false;
            _waiting[from] = n + 1;
            return true;
        }
    }

    void Leave(IPAddress from) { lock (_waiting) if (--_waiting[from] == 0) _waiting.Remove(from); }

    Task Handle(TcpClient tcp, IPAddress from)
    {
        Stream stream;
        try { tcp.NoDelay = true; FileLink.KeepAlive(tcp.Client); stream = tcp.GetStream(); }
        catch (Exception e) when (e is SocketException or InvalidOperationException) { Leave(from); tcp.Dispose(); return Task.CompletedTask; } // gone already
        return Handle(stream, from, direct: true);
    }

    async Task Handle(Stream stream, IPAddress? from, bool direct)
    {
        PairingSession? pairing = null;
        bool handedOver = false, known = false;
        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
            limit.CancelAfter(PairingOpen && direct ? Handshake.PairTimeout : Handshake.Timeout);
            var ssl = await Handshake.ServerAsync(stream, cert, limit.Token).ConfigureAwait(false);

            if (ssl.NegotiatedApplicationProtocol == Handshake.Remote)
            {
                known = PairedCert is { } p && p == Handshake.PeerHash(ssl);
                if (!known) return;
                var link = await Handshake.HelloAsync(ssl, from ?? IPAddress.None, Version, machineName, limit.Token).ConfigureAwait(false);
                if (!RemoteAllowed || RemoteConnected is not { } h) return; // which tells it that this is switched off
                handedOver = true;
                h(new RemoteLink(link, direct));
            }
            else if (!direct) return;
            else if (ssl.NegotiatedApplicationProtocol == Handshake.Control)
            {
                known = PairedCert is { } p && p == Handshake.PeerHash(ssl);
                if (!known) return;
                var link = await Handshake.HelloAsync(ssl, from!, Version, machineName, limit.Token).ConfigureAwait(false);
                handedOver = true;
                Connected?.Invoke(new ControlChannel(link));
            }
            else if (ssl.NegotiatedApplicationProtocol == Handshake.Files)
            {
                known = PairedCert is { } p && p == Handshake.PeerHash(ssl);
                if (!known) return;
                var link = await Handshake.HelloAsync(ssl, from!, Version, machineName, limit.Token).ConfigureAwait(false);
                var hello = await Handshake.ExpectAsync<FilesHello>(ssl, limit.Token).ConfigureAwait(false);
                if (FilesConnected is not { } h) return;
                handedOver = true;
                h(hello, new(link));
            }
            else if (ssl.NegotiatedApplicationProtocol == Handshake.Pair && PairingOpen && Interlocked.CompareExchange(ref _pairing, 1, 0) == 0)
            {
                try
                {
                    var link = await Handshake.HelloAsync(ssl, from!, Version, machineName, limit.Token).ConfigureAwait(false);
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
            if (from is not null) Leave(from); else lock (_tunnel) _tunnel.Remove(stream);
            if (!handedOver) stream.Dispose();
        }

        if (pairing is null) return;
        PairingStarted?.Invoke(pairing);
        await Task.WhenAny(pairing.Ended, pairing.PeerRejected, Task.Delay(PairingLimit)).ConfigureAwait(false); // or a PC that said no would have to wait before trying again
        pairing.Dispose();
        Volatile.Write(ref _pairing, 0);
    }

    public void Dispose()
    {
        _stop.Cancel();
        _tcp.Dispose();
    }
}
