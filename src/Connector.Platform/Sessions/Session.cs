using System.Security.Cryptography.X509Certificates;
using Connector.Core;
using Connector.Platform.Net;
using Connector.Platform.Os;

namespace Connector.Platform.Sessions;

/// <summary>Disconnected: not paired or stopped. Unreachable: still trying, but it has taken a while.</summary>
public enum LinkState { Disconnected, Searching, Connected, VersionMismatch, Unreachable }

/// <summary>Control is TCP; the other two are UDP. The laptop listens on all three.</summary>
public sealed record Ports(int Control, int Discovery, int Audio)
{
    public static readonly Ports Default = new(47800, 47801, 47802);
}

/// <summary>What both roles share: one live channel at a time and what the peer said about itself.
/// Events are raised on background threads.</summary>
public abstract class Session : IAsyncDisposable
{
    readonly IDeviceSource _devices;
    readonly Lock _gate = new();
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
    public SettingsService Settings { get; }

    public LinkState State
    {
        get => _state;
        protected set { if (_state == value) return; _state = value; RaiseChanged(); }
    }
    public string? PeerName => Settings.Current.Peer?.Name;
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

    protected void RaiseChanged() => Changed?.Invoke();
    protected virtual void OnLinkUp() { }
    protected virtual bool Handle(ControlMessage m) => false;

    /// <summary>Makes this the live channel, closing any earlier one. Completes when it closes.</summary>
    protected Task Adopt(ControlChannel channel)
    {
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        ControlChannel? old;
        lock (_gate) old = _channel;
        old?.DisposeAsync().AsTask().Wait();

        channel.Received += m =>
        {
            if (m is DevicesMsg d) { PeerDevices = d.Devices; RaiseChanged(); }
            else if (!Handle(m)) Message?.Invoke(m);
        };
        channel.Closed += _ =>
        {
            lock (_gate) { if (_channel == channel) _channel = null; }
            PeerDevices = null;
            if (!Stop.IsCancellationRequested) State = Settings.Current.Peer is null ? LinkState.Disconnected : LinkState.Searching;
            LinkDown?.Invoke();
            closed.TrySetResult();
        };
        lock (_gate) _channel = channel;
        State = LinkState.Connected;
        SendDevices();
        OnLinkUp();
        LinkUp?.Invoke();
        channel.Start();
        return closed.Task;
    }

    protected async Task<bool> ConfirmAsync(PairingSession pairing, bool accept, string? address, CancellationToken ct)
    {
        if (!await pairing.ConfirmAsync(accept, ct).ConfigureAwait(false)) return false;
        Settings.Update(s => s with { Peer = new(pairing.PeerName, pairing.PeerCertSha256Hex, address) });
        return true;
    }

    public virtual void ForgetPeer()
    {
        Settings.Update(s => s with { Peer = null });
        CloseChannel();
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
        return ValueTask.CompletedTask;
    }
}
