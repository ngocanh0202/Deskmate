using Microsoft.Win32;

namespace Connector.Platform.Os;

/// <summary>Tells when Windows is locked, switches user, or shows a secure screen (Ctrl+Alt+Del, an admin prompt).</summary>
public sealed class SessionWatcher : IDisposable
{
    readonly Func<bool> _isSecure;
    readonly TimeSpan _every;
    readonly Timer _timer;
    bool _secure;

    public SessionWatcher() : this(IsSecureDesktop, TimeSpan.FromMilliseconds(250)) { }
    internal SessionWatcher(Func<bool> isSecure, TimeSpan every)
    {
        (_isSecure, _every) = (isSecure, every);
        SystemEvents.SessionSwitch += OnSwitch;
        _timer = new(_ => Check());
        _timer.Change(every, Timeout.InfiniteTimeSpan);
    }

    void Check()
    {
        try
        {
            bool secure = _isSecure();
            if (secure == _secure) return;
            _secure = secure;
            if (secure) Locked?.Invoke();
        }
        finally { try { _timer.Change(_every, Timeout.InfiniteTimeSpan); } catch (ObjectDisposedException) { } }
    }

    /// <summary>No program of the user's, admin or not, may open or see input on such a screen.</summary>
    internal static unsafe bool IsSecureDesktop()
    {
        nint desktop = Native.OpenInputDesktop(0, false, 1);
        if (desktop == 0) return true;
        try
        {
            const int length = 64;
            char* name = stackalloc char[length];
            return Native.GetUserObjectInformation(desktop, 2, name, length * sizeof(char), out _) && new string(name) != "Default";
        }
        finally { Native.CloseDesktop(desktop); }
    }

    public event Action? Locked;
    void OnSwitch(object s, SessionSwitchEventArgs e)
    {
        if (e.Reason is SessionSwitchReason.SessionLock or SessionSwitchReason.ConsoleDisconnect) Locked?.Invoke();
    }
    public void Dispose() { _timer.Dispose(); SystemEvents.SessionSwitch -= OnSwitch; }
}
