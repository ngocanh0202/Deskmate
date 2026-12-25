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
        try { Session?.Start(); }
        catch (SocketException) { StartError = "Cổng mạng của Deskmate đang bị phần mềm khác dùng. Hãy tắt phần mềm đó rồi mở lại Deskmate."; }
        RaiseRouteChanged();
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
