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
    static readonly TimeSpan GiveUpHint = TimeSpan.FromSeconds(15), DirectLimit = TimeSpan.FromSeconds(2), SearchLimit = TimeSpan.FromSeconds(3), FirstLook = TimeSpan.FromSeconds(3);

    readonly PcConnector _connector = new(cert, machineName);
    CancellationTokenSource? _run;
    volatile bool _upgrading;

    /// <summary>How often to look for a network cable while connected without one.</summary>
    internal TimeSpan WireEvery { get; set; } = TimeSpan.FromSeconds(15);
    /// <summary>The laptop is reached through its network cable.</summary>
    public bool IsWired { get; private set; }

    /// <summary>Null until the laptop has sent it.</summary>
    public ScreenLayout? LaptopLayout { get; private set; }

    /// <summary>The laptop's user can turn control off there.</summary>
    public bool LaptopAllowsControl { get; private set; } = true;

    /// <summary>The laptop's user lets this PC see its screen and control it from a window.</summary>
    public bool RemoteAllowed { get; private set; }

    /// <summary>Starts, or restarts, connecting to the paired laptop. Does nothing without one.</summary>
    public override void Start()
    {
        _run?.Cancel();
        CloseChannel();
        if (Peer is null) { State = LinkState.Disconnected; return; }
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
        ControlChannel? next = null;
        SetState(LinkState.Searching, ct);
        try
        {
            while (Peer is { } peer)
            {
                bool wrongVersion = false;
                try
                {
                    var channel = next;
                    bool wired = next is not null;
                    next = null;
                    if (channel is null) (channel, wrongVersion) = await TryConnect(peer, ct).ConfigureAwait(false);
                    if (channel is not null)
                    {
                        try
                        {
                            var address = channel.PeerAddress.ToString();
                            var name = channel.PeerName;
                            Settings.Update(s => (Second ? s.Peer2 : s.Peer) is { } p && p.CertSha256Hex == peer.CertSha256Hex ? WithPeer(s, p with { Name = name, LastAddress = address }) : s);
                            next = await Live(channel, peer, wired, ct).ConfigureAwait(false);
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
        finally { if (next is not null) await next.DisposeAsync().ConfigureAwait(false); }
    }

    /// <summary>Runs a connection until it closes. If the laptop gets a network cable meanwhile, returns a new connection through that.</summary>
    async Task<ControlChannel?> Live(ControlChannel channel, PairedMachine peer, bool wired, CancellationToken ct)
    {
        IsWired = wired;
        var closed = Adopt(channel, ct);
        using var scan = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var cable = SeekCable(channel, closed, peer, scan.Token);
        try
        {
            await Task.WhenAny(closed, cable).WaitAsync(ct).ConfigureAwait(false);
            // The laptop closes this connection as soon as the new one is there, which can be just before we hear of it.
            if (!_upgrading) scan.Cancel();
            return await cable.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            scan.Cancel();
            if (await cable.ConfigureAwait(false) is { } late) await late.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <returns>Null when cancelled, or when the connection closed and the cable did not work either.</returns>
    async Task<ControlChannel?> SeekCable(ControlChannel channel, Task closed, PairedMachine peer, CancellationToken ct)
    {
        var tried = new Dictionary<IPAddress, long>();
        var wait = WireEvery < FirstLook ? WireEvery : FirstLook;
        while (!closed.IsCompleted)
        {
            try
            {
                await Task.Delay(IsWired ? Timeout.InfiniteTimeSpan : wait, ct).ConfigureAwait(false);
                wait = WireEvery;
                var cables = await Discovery.AskWiredAsync(Ports.Discovery, TimeSpan.FromSeconds(1), ct).ConfigureAwait(false);
                if (cables.Contains(channel.PeerAddress)) { IsWired = true; RaiseChanged(); continue; }
                foreach (var address in cables)
                {
                    if (closed.IsCompleted) return null;
                    if (tried.TryGetValue(address, out long at) && Environment.TickCount64 - at < 60_000) continue;
                    tried[address] = Environment.TickCount64;
                    _upgrading = true;
                    try { if ((await TryAddress(address, peer, DirectLimit, ct).ConfigureAwait(false)).Channel is { } better) return better; }
                    finally { _upgrading = false; }
                }
            }
            catch (OperationCanceledException) { return null; }
            catch (Exception e) { Trace.TraceError("Looking for a cable: " + e); }
        }
        return null;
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

    protected override void OnPeerDevices(DeviceSnapshot d)
    {
        if (Peer is { } p && p.IsSpeakerOnly != d.IsSpeakerOnly) Settings.Update(s => (Second ? s.Peer2 : s.Peer) is { } now ? WithPeer(s, now with { IsSpeakerOnly = d.IsSpeakerOnly }) : s);
    }

    protected override void OnLinkUp() => RemoteAllowed = false; // until it says so

    public override Task<FileLink> OpenFilesAsync(long offer, CancellationToken ct) => DialFilesAsync(new(offer, 0), ct);

    internal async Task<FileLink> DialFilesAsync(FilesHello hello, CancellationToken ct)
    {
        if (Peer is not { } peer || PeerAddress is not { } there) throw new IOException("The laptop is not connected.");
        return Track(await _connector.OpenFilesAsync(new(there, Ports.Control), peer.CertSha256Hex, hello, ct).ConfigureAwait(false));
    }

    /// <summary>The laptop cannot open a connection to here, so it asks for one.</summary>
    async Task AnswerWanted(FilesWanted w)
    {
        try { RequestFiles(w.Offer, await DialFilesAsync(new(w.Offer, w.Token), Stop.Token).ConfigureAwait(false)); }
        catch (Exception e) when (e is IOException or OperationCanceledException) { Trace.TraceWarning("Files for the laptop: " + e.Message); }
    }

    protected override bool Handle(ControlMessage m)
    {
        switch (m)
        {
            case FilesWanted w: _ = Task.Run(() => AnswerWanted(w)); return true;
            case LayoutMsg l: LaptopLayout = new(l.Monitors); break;
            case ControlAllowed c: LaptopAllowsControl = c.Allowed; break;
            case RemoteInfo r:
                RemoteAllowed = r.Allowed;
                // No link while it is allowed only means that there is none yet, and with ngrok it will be the one we have.
                string? link = RemoteAddress.Parse(r.Link)?.ToString() ?? (r.Allowed ? Peer?.RemoteLink : null);
                if (Peer?.RemoteLink != link) Settings.Update(s => (Second ? s.Peer2 : s.Peer) is { } p ? WithPeer(s, p with { RemoteLink = link }) : s);
                break;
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

    /// <summary>For seeing and controlling the laptop from a window: straight if it is on this network, otherwise through its link.</summary>
    /// <exception cref="VersionMismatchException"/>
    /// <exception cref="IOException">It is not to be reached, or not paired any more.</exception>
    public async Task<RemoteLink> OpenRemoteAsync(CancellationToken ct)
    {
        var peer = Peer ?? throw new IOException("There is no paired machine.");
        IPAddress? there = PeerAddress;
        if (there is not null || IPAddress.TryParse(peer.LastAddress, out there))
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            if (PeerAddress is null) limit.CancelAfter(DirectLimit);
            try { return await _connector.OpenRemoteAsync(new IPEndPoint(there, Ports.Control), peer.CertSha256Hex, limit.Token).ConfigureAwait(false); }
            catch (Exception e) when (e is IOException and not VersionMismatchException or OperationCanceledException && !ct.IsCancellationRequested) { }
        }
        if (!Uri.TryCreate(peer.RemoteLink, UriKind.Absolute, out var link)) throw new IOException("It is not on this network, and there is no link to it.");
        return await _connector.OpenRemoteAsync(link, peer.CertSha256Hex, ct).ConfigureAwait(false);
    }

    /// <summary>Keeps a link the user pasted. Null forgets it.</summary>
    public void SetRemoteLink(Uri? link) => Settings.Update(s => (Second ? s.Peer2 : s.Peer) is { } p ? WithPeer(s, p with { RemoteLink = link?.ToString() }) : s);

    public override void ForgetPeer()
    {
        _run?.Cancel();
        base.ForgetPeer();
    }
}
