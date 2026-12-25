using System.ComponentModel;
using System.Diagnostics;
using Connector.Core;
using Connector.Platform.Sessions;

namespace Connector.Platform.Os;

/// <summary>Running as admin: whether we do, whether we could, and which programs do.</summary>
public static unsafe class Elevation
{
    const int TokenElevationType = 18, TokenElevation = 20, SplitAdminToken = 3;

    public static bool IsElevated { get; } = Environment.IsPrivilegedProcess;

    /// <summary>True only when elevating keeps the same Windows account, so the same settings and pairing.</summary>
    public static bool UserCanElevate { get; } = Query((uint)Environment.ProcessId, TokenElevationType) == SplitAdminToken;

    /// <summary>A process we may not look into has higher rights than we do.</summary>
    public static bool IsAdminProcess(uint pid) => Query(pid, TokenElevation) != 0;

    static int? Query(uint pid, int what)
    {
        using var process = Native.OpenProcess(0x1000, false, pid); // query limited information
        if (process.IsInvalid || !Native.OpenProcessToken(process, 8, out var token)) return null;
        using (token)
        {
            int value = 0;
            return Native.GetTokenInformation(token, what, &value, sizeof(int), out _) ? value : null;
        }
    }

    /// <summary>Starts an admin copy that waits for this one to exit. The caller must then exit.</summary>
    /// <returns>False if the user said no in the Windows prompt.</returns>
    public static bool RestartElevated(IEnumerable<string> args)
    {
        var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = true, Verb = "runas" };
        foreach (var a in (string[])["--wait-pid", Environment.ProcessId.ToString(), .. args]) start.ArgumentList.Add(a);
        try { using var p = Process.Start(start); return p is not null; }
        catch (Win32Exception) { return false; }
    }
}

/// <summary>Watches whether the active window belongs to an admin program that this process cannot control.</summary>
public sealed class AdminWindowWatcher : IDisposable
{
    readonly Timer? _timer;

    public AdminWindowWatcher() { if (!Elevation.IsElevated) _timer = new(_ => Check(), null, 500, Timeout.Infinite); }

    public bool Active { get; private set; }
    public event Action<bool>? Changed;

    void Check()
    {
        try
        {
            nint window = Native.GetForegroundWindow();
            uint pid = 0;
            if (window != 0) _ = Native.GetWindowThreadProcessId(window, out pid);
            bool active = pid != 0 && Elevation.IsAdminProcess(pid);
            if (active == Active) return;
            Active = active;
            Changed?.Invoke(active);
        }
        finally { try { _timer!.Change(500, Timeout.Infinite); } catch (ObjectDisposedException) { } }
    }

    public void Dispose() => _timer?.Dispose();
}

/// <summary>Decides when to ask the user to let the app run as admin.</summary>
public sealed class ElevationPrompt(SettingsService settings)
{
    bool _later;
    public bool ShouldAsk(bool adminActive, bool elevated, bool canElevate) =>
        adminActive && !elevated && canElevate && !_later && settings.Current.AskElevation;
    /// <summary>Quiet until the app starts again.</summary>
    public void Later() => _later = true;
    public void Never() => settings.Update(s => s with { AskElevation = false });
}
