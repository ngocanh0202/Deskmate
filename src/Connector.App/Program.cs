using System.Security.Cryptography;
using System.Text;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

namespace Connector.App;

public static class Program
{
    /// <summary>Where settings and the certificate live.</summary>
    public static string DataDirectory { get; private set; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Deskmate");

    [STAThread]
    static int Main(string[] args)
    {
#if DEBUG
        // Lets both roles run on one machine during development.
        if (Array.IndexOf(args, "--profile") is >= 0 and var i && i + 1 < args.Length) DataDirectory = Path.GetFullPath(args[i + 1]);
#endif
        var id = "Deskmate-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(DataDirectory.ToLowerInvariant())))[..16];
        using var showWindow = new EventWaitHandle(false, EventResetMode.AutoReset, id + "-show");
        using var single = new Mutex(false, id);
        bool first;
        try { first = single.WaitOne(0); }
        catch (AbandonedMutexException) { first = true; } // the last run crashed
        if (!first) { showWindow.Set(); return 0; }

        ThreadPool.RegisterWaitForSingleObject(showWindow, (_, _) => App.ShowMainWindow(), null, -1, executeOnlyOnce: false);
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
