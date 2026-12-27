using System.Security.Cryptography.X509Certificates;
using Connector.Core;
using Connector.Platform.Net;
using Connector.Platform.Os;

namespace Connector.Platform.Sessions;

/// <summary>Disconnected: not paired or stopped. Unreachable: still trying, but it has taken a while.</summary>
public enum LinkState { Disconnected, Searching, Connected, VersionMismatch, Unreachable }

/// <summary>Control and Screen are TCP; the others are UDP. The laptop listens on the first two and on Screen; whoever plays the sound or the microphone listens on those.</summary>
public sealed record Ports(int Control, int Discovery, int Audio, int Microphone, int Screen)
{
    public static readonly Ports Default = new(47800, 47801, 47802, 47803, 47804);
}

/// <summary>What both roles share: one live channel at a time and what the peer said about itself.
/// Events are raised on background threads.</summary>
public abstract class Session : IAsyncDisposable
{
    readonly IDeviceSource _devices;
    readonly Lock _gate = new(), _adopting = new();
    Task _lastClosed = Task.CompletedTask;
    ControlChannel? _channel;
    LinkState _state;

    protected Session(SettingsService settings, X509Certificate2 cert, string machineName, IDeviceSource devices, Ports ports)
    {
        Settings = settings; Cert = cert; MachineName = machineName; Ports = ports; _devices = devices;
        _devices.Changed += SendDevices;
    }

    protected X509Certificate2 Cert { get; }
    protected string MachineName { get; }
    protected CancellationTokenSource Stop { get; } = new();
    public Ports Ports { get; }
    /// <summary>This is the PC's link to the second machine beside it.</summary>
    public bool Second { get; init; }
    public SettingsService Settings { get; }

    public LinkState State
    {
        get => _state;
        protected set => SetState(value, default);
    }

    /// <summary>Does nothing once <paramref name="ct"/> is cancelled, so work that was stopped cannot overwrite a newer state.</summary>
    protected void SetState(LinkState value, CancellationToken ct)
    {
        lock (_gate)
        {
            if (ct.IsCancellationRequested || _state == value) return;
            _state = value;
        }
        RaiseChanged();
    }
    protected PairedMachine? Peer => PeerIn(Settings.Current);
    PairedMachine? PeerIn(AppSettings s) => Second ? s.Peer2 : s.Peer;
    protected AppSettings WithPeer(AppSettings s, PairedMachine? peer) => Second ? s with { Peer2 = peer } : s with { Peer = peer };
    public string? PeerName => Peer?.Name;
    public DeviceSnapshot? PeerDevices { get; private set; }
    public System.Net.IPAddress? PeerAddress { get { lock (_gate) return _channel?.PeerAddress; } }

    /// <summary>State, peer name or peer devices changed.</summary>
    public event Action? Changed;
    public event Action? LinkUp, LinkDown;
    /// <summary>Messages the session does not handle itself, in order.</summary>
    public event Action<ControlMessage>? Message;

    public abstract void Start();

    /// <summary>Does nothing while disconnected.</summary>
    public void Send(ControlMessage m) { lock (_gate) _channel?.Send(m); }

    /// <summary>For something large: see <see cref="ControlChannel.SendBulk"/>.</summary>
    public void SendBulk(IEnumerable<ControlMessage> messages) { lock (_gate) _channel?.SendBulk(messages); }

    readonly HashSet<FileLink> _files = [];

    /// <summary>Opens a connection for reading the files that the other machine offered under this number.</summary>
    /// <exception cref="IOException">It is not connected, or does not answer.</exception>
    public abstract Task<FileLink> OpenFilesAsync(long offer, CancellationToken ct);
    /// <summary>The other machine wants to read the files offered under this number. The handler must return at once; the link is then its own to serve and close.</summary>
    public event Action<long, FileLink>? FilesRequested;
    protected void RequestFiles(long offer, FileLink link)
    {
        if (FilesRequested is { } h) h(offer, Track(link)); else link.Dispose();
    }

    /// <summary>Ends with the pairing, or with the session. A new control connection to the same machine does not disturb it.</summary>
    protected FileLink Track(FileLink link)
    {
        lock (_files) _files.Add(link);
        link.Closed += () => { lock (_files) _files.Remove(link); };
        if (link.IsClosed) lock (_files) _files.Remove(link); // before it could be heard
        // The machine may have been forgotten while this was being opened, after the others were closed.
        if (Stop.IsCancellationRequested || Peer?.CertSha256Hex != link.PeerCertSha256Hex) link.Dispose();
        return link;
    }
    protected void CloseFiles()
    {
        FileLink[] all;
        lock (_files) all = [.. _files];
        foreach (var l in all) l.Dispose();
    }

    protected void RaiseChanged() => Changed?.Invoke();
    protected virtual void OnLinkUp() { }
    protected virtual void OnPeerDevices(DeviceSnapshot d) { }
    protected virtual bool Handle(ControlMessage m) => false;

    /// <summary>Makes this the live channel, closing any earlier one. Completes when it closes. Closes it at once if already cancelled.</summary>
    protected Task Adopt(ControlChannel channel, CancellationToken ct = default) { lock (_adopting) return AdoptNext(channel, ct); }

    Task AdoptNext(ControlChannel channel, CancellationToken ct)
    {
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        CloseChannel();
        _lastClosed.Wait(2000); // it may have been closing already; its LinkDown must come before our LinkUp

        channel.Received += m =>
        {
            if (m is DevicesMsg d) { PeerDevices = d.Devices; OnPeerDevices(d.Devices); RaiseChanged(); }
            else if (!Handle(m)) Message?.Invoke(m);
        };
        channel.Closed += _ =>
        {
            try
            {
                bool changed = false;
                lock (_gate)
                {
                    if (_channel != channel) return;
                    _channel = null;
                    PeerDevices = null;
                    var next = Peer is null ? LinkState.Disconnected : LinkState.Searching;
                    if (!Stop.IsCancellationRequested && !ct.IsCancellationRequested) { changed = _state != next; _state = next; }
                }
                if (changed) RaiseChanged();
                LinkDown?.Invoke();
            }
            finally { closed.TrySetResult(); }
        };
        bool refused;
        lock (_gate)
        {
            refused = ct.IsCancellationRequested || Stop.IsCancellationRequested;
            if (!refused) (_channel, _state, _lastClosed) = (channel, LinkState.Connected, closed.Task);
        }
        if (refused) { channel.DisposeAsync().AsTask().Wait(); return closed.Task; }
        RaiseChanged();
        SendDevices();
        OnLinkUp();
        LinkUp?.Invoke();
        channel.Start();
        return closed.Task;
    }

    protected async Task<bool> ConfirmAsync(PairingSession pairing, bool accept, string? address, CancellationToken ct)
    {
        if (!await pairing.ConfirmAsync(accept, ct).ConfigureAwait(false)) return false;
        // A machine that is known in the other place stays there; its own link connects again by itself.
        Settings.Update(s => (Second ? s.Peer : s.Peer2)?.CertSha256Hex == pairing.PeerCertSha256Hex ? s
            : WithPeer(s, new(pairing.PeerName, pairing.PeerCertSha256Hex, address)));
        return true;
    }

    public virtual void ForgetPeer()
    {
        Settings.Update(s => WithPeer(s, null) with { ShareMicrophone = false, SecondScreen = false });
        CloseChannel();
        CloseFiles();
        State = LinkState.Disconnected;
    }

    protected void CloseChannel()
    {
        ControlChannel? c;
        lock (_gate) c = _channel;
        c?.DisposeAsync().AsTask().Wait();
    }

    void SendDevices() => Send(new DevicesMsg(_devices.Current));

    public virtual ValueTask DisposeAsync()
    {
        _devices.Changed -= SendDevices;
        Stop.Cancel();
        CloseChannel();
        CloseFiles();
        return ValueTask.CompletedTask;
    }
}
