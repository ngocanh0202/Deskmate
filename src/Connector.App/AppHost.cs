using System.ComponentModel;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;
using Connector.Core;
using Connector.Platform.Input;
using Connector.Platform.Net;
using Connector.Platform.Os;
using Connector.Platform.Sessions;

namespace Connector.App;

/// <summary>Owns everything that outlives a page, and the session for the current role.</summary>
public sealed class AppHost
{
    readonly X509Certificate2 _cert;
    readonly AdminWindowWatcher _admin = new();

    public AppHost(string directory)
    {
        _cert = MachineCertificate.LoadOrCreate(directory);
        Settings = new(new SettingsStore(directory));
        Prompt = new(Settings);
        _admin.Changed += OnAdminWindow;
        ApplyAutoStart();
        Settings.Changed += ApplyAutoStart;
    }

    public SettingsService Settings { get; }
    public ElevationPrompt Prompt { get; }
    /// <summary>An admin window is in the way and the user has not been asked yet.</summary>
    public event Action? ElevationWanted;
    public DeviceWatcher Devices { get; } = new();
    public MonitorReader Monitors { get; } = new();
    public PcSession? Pc { get; private set; }
    public LaptopSession? Laptop { get; private set; }
    public PcInput? Input { get; private set; }
    LaptopInput? _laptopInput;
    public Session? Session => (Session?)Pc ?? Laptop;
    /// <summary>Why the session could not start, for the user. Null when all is well.</summary>
    public string? StartError { get; private set; }

    /// <summary>The page to show may have changed: role chosen, paired, or forgotten.</summary>
    public event Action? RouteChanged;
    /// <summary>Connection or switching lock changed. Raised on any thread.</summary>
    public event Action? StatusChanged;

    (bool, bool)? _autoStart;
    void ApplyAutoStart()
    {
        var wanted = (Settings.Current.StartWithWindows, Settings.Current.RunElevated && Elevation.IsElevated);
        if (wanted == _autoStart || (_autoStart is null && !wanted.StartWithWindows)) { _autoStart ??= wanted; return; }
        _autoStart = wanted;
        AutoStart.ForThisApp().Apply(wanted.StartWithWindows, wanted.Item2);
    }

    void OnAdminWindow(bool active)
    {
        if (Input is { } input) input.AdminWindowActive = active;
        if (_laptopInput is not null) Laptop?.Send(new AdminWindowActive(active));
        bool sharing = Session?.State == LinkState.Connected && (Pc is null ? Settings.Current.AllowControl : Settings.Current.InputEnabled);
        if (sharing && Prompt.ShouldAsk(active, Elevation.IsElevated, Elevation.UserCanElevate)) ElevationWanted?.Invoke();
    }

    public void SetRole(Role role)
    {
        Session?.ForgetPeer();
        Settings.Update(s => s with { Role = role, Peer = null });
        ApplyRole();
    }

    /// <summary>Replaces the running session with one for the saved role.</summary>
    public void ApplyRole()
    {
        StopSession();
        StartError = null;
        var name = Environment.MachineName;
        switch (Settings.Current.Role)
        {
            case Role.Pc:
                Pc = new(Settings, _cert, name, Devices, Ports.Default);
                try { Input = new(Pc, Monitors) { AdminWindowActive = _admin.Active }; }
                catch (Win32Exception) { StartError = "Windows không cho Deskmate dùng chung chuột và bàn phím. Hãy mở lại Deskmate."; }
                break;
            case Role.Laptop:
                Laptop = new(Settings, _cert, name, Devices, Monitors, Ports.Default);
                _laptopInput = new(Laptop, new InputInjector(() => Monitors.Current));
                break;
        }
        void Status() => StatusChanged?.Invoke();
        if (Session is { } session) session.Changed += Status;
        if (Input is { } input) input.Changed += Status;
        try { Session?.Start(); }
        catch (SocketException) { StartError = "Cổng mạng của Deskmate đang bị phần mềm khác dùng. Hãy tắt phần mềm đó rồi mở lại Deskmate."; }
        RaiseRouteChanged();
        Status();
    }

    /// <summary>Gives input back to the PC and disconnects. Also call it before the app exits.</summary>
    public void StopSession()
    {
        Input?.Dispose(); Input = null;
        _laptopInput?.Dispose(); _laptopInput = null;
        Session?.DisposeAsync().AsTask().Wait();
        Pc = null; Laptop = null;
    }

    public void RaiseRouteChanged() => RouteChanged?.Invoke();
}
