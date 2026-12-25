using Microsoft.Win32;

namespace Connector.Platform.Os;

/// <summary>Tells when Windows is locked or switches user.</summary>
public sealed class SessionWatcher : IDisposable
{
    public SessionWatcher() => SystemEvents.SessionSwitch += OnSwitch;
    public event Action? Locked;
    void OnSwitch(object s, SessionSwitchEventArgs e)
    {
        if (e.Reason is SessionSwitchReason.SessionLock or SessionSwitchReason.ConsoleDisconnect) Locked?.Invoke();
    }
    public void Dispose() => SystemEvents.SessionSwitch -= OnSwitch;
}
