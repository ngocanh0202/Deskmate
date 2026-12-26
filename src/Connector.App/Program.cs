using System.Diagnostics;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using Connector.Core;
using Connector.Platform.Audio;
using Connector.Platform.Os;
using Connector.Platform.Screen;
using Connector.Platform.Sessions;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

namespace Connector.App;

public static class Program
{
    /// <summary>Where settings and the certificate live.</summary>
    public static string DataDirectory { get; private set; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Deskmate");

    /// <summary>Arguments a restarted copy needs to use the same data.</summary>
    public static string[] ProfileArgs { get; private set; } = [];

    /// <summary>Started by Windows: stay in the tray.</summary>
    public static bool StartHidden { get; private set; }

    /// <summary>Starts this app only to put things back, and nothing else.</summary>
    public const string RestoreArgument = "--restore";
    /// <summary>Set while the extra monitor is there. Windows would bring it back at the next start, when nobody may be showing it.</summary>
    public static NextLogon AfterPowerCut { get; } = new("Deskmate");

    /// <summary>Gives this machine back what a copy of the app that is gone may have changed.</summary>
    /// <param name="patience">Windows refuses to take the monitor away while it is locked, for example.</param>
    static void Restore(TimeSpan patience)
    {
        var monitor = new VirtualDisplay();
        for (var end = DateTime.UtcNow + patience; monitor.IsAttached; Thread.Sleep(1000))
        {
            monitor.Detach();
            if (!monitor.IsAttached || DateTime.UtcNow > end) break;
        }
        if (!monitor.IsAttached) AfterPowerCut.Cancel();
        var settings = new SettingsService(new SettingsStore(DataDirectory));
        new PcMuteGuard(new WindowsEndpointMute(), settings).RestorePending();
        new MicrophoneDefaults(new WindowsDefaultDevices(), settings).Release();
    }

    /// <summary>The installer cannot replace files while the sound watchdog or the closing app still uses them.</summary>
    static void WaitForOthers()
    {
        var end = DateTime.UtcNow.AddSeconds(5);
        foreach (var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(Environment.ProcessPath!)))
            using (p)
            {
                try
                {
                    if (p.Id == Environment.ProcessId || p.MainModule?.FileName != Environment.ProcessPath) continue;
                    p.WaitForExit(Math.Max(0, (int)(end - DateTime.UtcNow).TotalMilliseconds));
                }
                catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { } // gone, or not ours to look at
            }
    }

    [STAThread]
    static int Main(string[] args)
    {
#if DEBUG
        // Lets both roles run on one machine during development.
        if (Array.IndexOf(args, "--profile") is >= 0 and var i && i + 1 < args.Length) { DataDirectory = Path.GetFullPath(args[i + 1]); ProfileArgs = ["--profile", DataDirectory]; }
#endif
        // An admin copy starts before the normal one has let go of the ports and the mutex.
        if (Array.IndexOf(args, "--wait-pid") is >= 0 and var w && w + 1 < args.Length && int.TryParse(args[w + 1], out int pid))
        {
            try { using var old = Process.GetProcessById(pid); old.WaitForExit(10_000); } catch (ArgumentException) { } // already gone
        }

        if (Array.IndexOf(args, "--watchdog") is >= 0 and var d && d + 1 < args.Length && int.TryParse(args[d + 1], out int watched))
        {
            // Started again by a copy that ends at once, so it is no child of the app and ending the app's whole tree misses it.
            if (!args.Contains("--detached"))
            {
                using var p = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, (string[])[.. args, "--detached"]) { UseShellExecute = false });
                return 0;
            }
            try { using var app = Process.GetProcessById(watched); app.WaitForExit(); } catch (ArgumentException) { }
            Restore(TimeSpan.FromMinutes(10));
            return 0;
        }

        if (args.Contains(RestoreArgument)) { Restore(TimeSpan.FromMinutes(1)); return 0; }

        if (Array.IndexOf(args, VirtualSpeaker.Argument) is >= 0 and var c && c + 2 < args.Length) return VirtualSpeaker.RunSetup(args[c + 1], args[c + 2]);

        if (Array.IndexOf(args, DisplayDriver.Argument) is >= 0 and var v) return DisplayDriver.RunSetup(args[(v + 1)..]);

        var id = "Deskmate-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(DataDirectory.ToLowerInvariant())))[..16];
        // Open to this user by name: an admin copy's objects would otherwise be closed to a normal second launch.
        var me = WindowsIdentity.GetCurrent().User!;
        var eventAccess = new EventWaitHandleSecurity();
        eventAccess.AddAccessRule(new(me, EventWaitHandleRights.FullControl, AccessControlType.Allow));
        using var showWindow = EventWaitHandleAcl.Create(false, EventResetMode.AutoReset, id + "-show", out _, eventAccess);
        var mutexAccess = new MutexSecurity();
        mutexAccess.AddAccessRule(new(me, MutexRights.FullControl, AccessControlType.Allow));
        using var quit = EventWaitHandleAcl.Create(false, EventResetMode.AutoReset, id + "-quit", out _, eventAccess);
        using var single = MutexAcl.Create(false, id, out _, mutexAccess);
        bool cleanup = args.Contains("--uninstall-cleanup");
        if (cleanup || args.Contains("--quit"))
        {
            // Used by the installer: ends the running copy, waits for it, and optionally removes what we registered.
            bool Free() { try { return single.WaitOne(0); } catch (AbandonedMutexException) { return true; } }
            if (!Free()) { quit.Set(); try { if (!single.WaitOne(10_000)) return 1; } catch (AbandonedMutexException) { } }
            single.ReleaseMutex();
            quit.Reset();
            WaitForOthers();
            if (cleanup)
            {
                Restore(TimeSpan.FromSeconds(5));
                if (DisplayDriver.IsInstalled) DisplayDriver.RunSetup(["remove"]); // the uninstaller is an admin
                AutoStart.ForThisApp().Apply(enabled: false, elevated: false);
                new SettingsService(new SettingsStore(DataDirectory)).Update(s => s with { LogonTaskMade = false });
            }
            return 0;
        }

        StartHidden = args.Contains("--tray");
        // An admin logon task that a normal copy could not remove when the user turned this off.
        if (StartHidden && new SettingsStore(DataDirectory).Load() is { LogonTaskMade: true, StartWithWindows: false }) return 0;
        bool first;
        try { first = single.WaitOne(0); }
        catch (AbandonedMutexException) { first = true; } // the last run crashed
        if (!first) { showWindow.Set(); return 0; }

        if (Elevation.UserCanElevate && new SettingsStore(DataDirectory).Load().RunElevated && Elevation.RestartElevated(args))
        {
            single.ReleaseMutex();
            return 0;
        }

        ThreadPool.RegisterWaitForSingleObject(showWindow, (_, _) => App.ShowMainWindow(), null, -1, executeOnlyOnce: false);
        ThreadPool.RegisterWaitForSingleObject(quit, (_, _) => App.QuitFromAnyThread(), null, -1, executeOnlyOnce: false);
        WinRT.ComWrappersSupport.InitializeComWrappers();
        Application.Start(startup =>
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread()));
            _ = new App();
        });
        single.ReleaseMutex();
        return 0;
    }
}
