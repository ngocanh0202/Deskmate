using System.Diagnostics;
using System.Net;
using System.Security.Cryptography.X509Certificates;
using Connector.Core;
using Connector.Platform.Net;
using Connector.Platform.Os;

namespace Connector.Platform.Sessions;

/// <summary>The PC's side: finds the paired laptop and keeps the connection alive.</summary>
public sealed class PcSession(SettingsService settings, X509Certificate2 cert, string machineName, IDeviceSource devices, Ports ports)
    : Session(settings, cert, machineName, devices, ports)
{
    static readonly TimeSpan[] RetryDelays = [TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(5)];
    static readonly TimeSpan GiveUpHint = TimeSpan.FromSeconds(15), DirectLimit = TimeSpan.FromSeconds(2), SearchLimit = TimeSpan.FromSeconds(3);

    readonly PcConnector _connector = new(cert, machineName);
    CancellationTokenSource? _run;

    /// <summary>Null until the laptop has sent it.</summary>
    public ScreenLayout? LaptopLayout { get; private set; }

    /// <summary>The laptop's user can turn control off there.</summary>
    public bool LaptopAllowsControl { get; private set; } = true;

    /// <summary>Starts, or restarts, connecting to the paired laptop. Does nothing without one.</summary>
    public override void Start()
    {
        _run?.Cancel();
        CloseChannel();
        if (Settings.Current.Peer is null) { State = LinkState.Disconnected; return; }
        _run = CancellationTokenSource.CreateLinkedTokenSource(Stop.Token);
        var ct = _run.Token;
        _ = Task.Run(() => Run(ct));
    }

    /// <summary>Disconnects until <see cref="Start"/> is called again.</summary>
    public void Pause()
    {
        _run?.Cancel();
        CloseChannel();
        State = LinkState.Disconnected;
    }

    async Task Run(CancellationToken ct)
    {
        int failures = 0;
        long since = Environment.TickCount64;
        SetState(LinkState.Searching, ct);
        try
        {
            while (Settings.Current.Peer is { } peer)
            {
                bool wrongVersion = false;
                try
                {
                    (var channel, wrongVersion) = await TryConnect(peer, ct).ConfigureAwait(false);
                    if (channel is not null)
                    {
                        try
                        {
                            var address = channel.PeerAddress.ToString();
                            var name = channel.PeerName;
                            Settings.Update(s => s.Peer is null ? s : s with { Peer = s.Peer with { Name = name, LastAddress = address } });
                            await Adopt(channel, ct).WaitAsync(ct).ConfigureAwait(false);
                        }
                        finally { await channel.DisposeAsync().ConfigureAwait(false); } // also when cancelled just before adopting
                        failures = 0;
                        since = Environment.TickCount64;
                        continue;
                    }
                }
                // Such as the network changing in the middle of a search. Ending here would never connect again.
                catch (Exception e) when (e is not OperationCanceledException) { Trace.TraceError("Connecting: " + e); }
                if (wrongVersion) SetState(LinkState.VersionMismatch, ct);
                else if (Environment.TickCount64 - since > GiveUpHint.TotalMilliseconds) SetState(LinkState.Unreachable, ct);
                await Task.Delay(RetryDelays[Math.Min(failures++, RetryDelays.Length - 1)], ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) { }
    }

    async Task<(ControlChannel? Channel, bool WrongVersion)> TryConnect(PairedMachine peer, CancellationToken ct)
    {
        IPAddress? last = null;
        if (peer.LastAddress is not null && IPAddress.TryParse(peer.LastAddress, out last))
        {
            var r = await TryAddress(last, peer, DirectLimit, ct).ConfigureAwait(false);
            if (r.Channel is not null || r.WrongVersion) return r;
        }
        using var search = CancellationTokenSource.CreateLinkedTokenSource(ct);
        search.CancelAfter(SearchLimit);
        try
        {
            await foreach (var found in Discovery.SearchAsync(Ports.Discovery, search.Token).ConfigureAwait(false))
            {
                var r = await TryAddress(found.Address, peer, DirectLimit, ct).ConfigureAwait(false);
                if (r.Channel is not null || r.WrongVersion) return r;
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { }
        return (null, false);
    }

    async Task<(ControlChannel? Channel, bool WrongVersion)> TryAddress(IPAddress address, PairedMachine peer, TimeSpan limit, CancellationToken ct)
    {
        using var t = CancellationTokenSource.CreateLinkedTokenSource(ct);
        t.CancelAfter(limit);
        try { return (await _connector.ConnectAsync(new(address, Ports.Control), peer.CertSha256Hex, t.Token).ConfigureAwait(false), false); }
        catch (VersionMismatchException) { return (null, true); }
        catch (IOException) { return (null, false); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return (null, false); }
    }

    protected override bool Handle(ControlMessage m)
    {
        switch (m)
        {
            case LayoutMsg l: LaptopLayout = new(l.Monitors); break;
            case ControlAllowed c: LaptopAllowsControl = c.Allowed; break;
            default: return false;
        }
        RaiseChanged();
        return true;
    }

    public IAsyncEnumerable<FoundLaptop> SearchAsync(CancellationToken ct) => Discovery.SearchAsync(Ports.Discovery, ct);

    /// <exception cref="IOException">The laptop cannot be reached or is not waiting to pair.</exception>
    public Task<PairingSession> BeginPairAsync(IPAddress address, CancellationToken ct) => _connector.PairAsync(new(address, Ports.Control), ct);

    /// <returns>True when both sides accepted. The connection then starts by itself.</returns>
    public async Task<bool> ConfirmPairAsync(PairingSession pairing, bool accept, CancellationToken ct)
    {
        if (!await ConfirmAsync(pairing, accept, pairing.PeerAddress.ToString(), ct).ConfigureAwait(false)) return false;
        Start();
        return true;
    }

    public override void ForgetPeer()
    {
        _run?.Cancel();
        base.ForgetPeer();
    }
}
