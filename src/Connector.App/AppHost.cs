using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;
using Connector.Core;
using Connector.Platform.Input;
using Connector.Platform.Net;
using Connector.Platform.Os;
using Connector.Platform.Sessions;

namespace Connector.App;

/// <summary>Owns everything that outlives a page, and the session for the current role.</summary>
public sealed class AppHost(string directory)
{
    readonly X509Certificate2 _cert = MachineCertificate.LoadOrCreate(directory);

    public SettingsService Settings { get; } = new(new SettingsStore(directory));
    public DeviceWatcher Devices { get; } = new();
    public MonitorReader Monitors { get; } = new();
    public PcSession? Pc { get; private set; }
    public LaptopSession? Laptop { get; private set; }
    public Session? Session => (Session?)Pc ?? Laptop;
    /// <summary>Why the session could not start, for the user. Null when all is well.</summary>
    public string? StartError { get; private set; }

    /// <summary>The page to show may have changed: role chosen, paired, or forgotten.</summary>
    public event Action? RouteChanged;

    public void SetRole(Role role)
    {
        Session?.ForgetPeer();
        Settings.Update(s => s with { Role = role, Peer = null });
        ApplyRole();
    }

    /// <summary>Replaces the running session with one for the saved role.</summary>
    public void ApplyRole()
    {
        Session?.DisposeAsync().AsTask().Wait();
        Pc = null; Laptop = null; StartError = null;
        var name = Environment.MachineName;
        switch (Settings.Current.Role)
        {
            case Role.Pc: Pc = new(Settings, _cert, name, Devices, Ports.Default); break;
            case Role.Laptop: Laptop = new(Settings, _cert, name, Devices, Monitors, Ports.Default); break;
        }
        try { Session?.Start(); }
        catch (SocketException) { StartError = "Cổng mạng của Deskmate đang bị phần mềm khác dùng. Hãy tắt phần mềm đó rồi mở lại Deskmate."; }
        RaiseRouteChanged();
    }

    public void RaiseRouteChanged() => RouteChanged?.Invoke();
}
