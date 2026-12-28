using Connector.Platform.Os;
using Connector.Platform.Screen;
using Connector.Platform.Sessions;
using H.NotifyIcon.Core;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

namespace Connector.App;

public partial class App : Application
{
    static MainWindow? _window;
    static DispatcherQueue? _ui;
    static ElevationWindow? _elevation;
    static QuitWindow? _quit;
    static bool _toldHidden;
    static Tray? _tray;
    static ScreenWindow? _screen;
    static RemoteWindow? _remote;
    static PcSession? _remoteTo;
    static ControlledWindow? _controlled;

    public static AppHost Host { get; private set; } = null!;

    public App()
    {
        InitializeComponent();
        UnhandledException += (_, e) => LogCrash(e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => LogCrash(e.ExceptionObject as Exception);
    }

    /// <summary>Keeps the last crash in crash.txt, which never contains input or keys.</summary>
    static void LogCrash(Exception? e)
    {
        try { File.WriteAllText(Path.Combine(Program.DataDirectory, "crash.txt"), $"{DateTime.Now:s} {typeof(App).Assembly.GetName().Version}\n{e}"); }
        catch (IOException) { }
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        _ui = DispatcherQueue.GetForCurrentThread();
        DispatcherShutdownMode = DispatcherShutdownMode.OnExplicitShutdown; // it lives in the tray, also after its only visible window closes
        Host = new AppHost(Program.DataDirectory);
        Host.ElevationWanted += () => OnUi(AskElevation);
        Host.PictureChanged += () => OnUi(ShowPicture);
        Host.ControlledChanged += () => OnUi(ShowControlled);
        Host.Stopping += () => _remote?.Close();
        _window = new MainWindow();
        _tray = new Tray();
        Host.PasteFailed += text => OnUi(() => _tray?.Tell(text));
        Host.StatusChanged += () => OnUi(() => _tray?.Refresh());
        if (!Program.StartHidden) _window.Activate();
        Host.ApplyRole();
    }

    static void ShowPicture()
    {
        if (Host.ScreenIn?.Viewer?.Target is SwapChainTarget target)
        {
            if (_screen is null)
            {
                _screen = new ScreenWindow();
                _screen.Closed += (_, _) => _screen = null;
            }
            _screen.Show(target);
        }
        else _screen?.Finish();
    }

    /// <summary>Shows a machine's screen in a window. There is one such window at a time.</summary>
    public static void OpenRemote(PcSession session)
    {
        if (_remote is not null && _remoteTo != session) _remote.Close();
        if (_remote is null)
        {
            var w = _remote = new RemoteWindow(session);
            _remoteTo = session;
            w.Closed += (_, _) => { if (_remote == w) _remote = null; };
        }
        if (_remote.AppWindow.Presenter is Microsoft.UI.Windowing.OverlappedPresenter { State: Microsoft.UI.Windowing.OverlappedPresenterState.Minimized } p) p.Restore();
        _remote.Activate();
    }

    static void ShowControlled()
    {
        bool now = Host.RemoteIn?.IsControlled == true;
        if (now && _controlled is null)
        {
            _controlled = new ControlledWindow(Host.Laptop?.PeerName ?? "Máy chính");
            _controlled.AppWindow.Show(activateWindow: false);
        }
        else if (!now) { _controlled?.Finish(); _controlled = null; }
    }

    static void AskElevation()
    {
        if (_elevation is not null) return;
        _elevation = new ElevationWindow();
        _elevation.Closed += (_, _) => _elevation = null;
        _elevation.AppWindow.Show(activateWindow: false);
    }

    /// <summary>Hands over to an admin copy and exits. Returns false, changing nothing, if the user said no to Windows.</summary>
    public static bool RestartElevated()
    {
        if (!Elevation.RestartElevated(Program.ProfileArgs)) return false;
        Host.Settings.Update(s => s with { RunElevated = true });
        Quit();
        return true;
    }

    /// <summary>The user closed the window. Says, once each time the app runs, that it has not ended.</summary>
    public static void TellHidden()
    {
        if (_toldHidden || _tray is null) return;
        bool connected = Host.Session?.State == LinkState.Connected || Host.Pc2?.State == LinkState.Connected;
        _toldHidden = _tray.Tell((connected ? "Deskmate vẫn chạy ở khay, cạnh đồng hồ, và vẫn giữ kết nối." : "Deskmate vẫn chạy ở khay, cạnh đồng hồ.")
            + " Muốn tắt hẳn, bấm chuột phải vào biểu tượng rồi chọn Thoát.", NotificationIcon.Info);
    }

    /// <summary>For the user's own wish to quit. Asks first if another machine depends on this one.</summary>
    public static void AskQuit()
    {
        if (Host.Settings.Current.Peer is null) { Quit(); return; }
        if (_quit is null)
        {
            _quit = new QuitWindow();
            _quit.Closed += (_, _) => _quit = null;
        }
        _quit.Activate();
    }

    /// <summary>Gives input back, disconnects and ends the app.</summary>
    public static void Quit()
    {
        Host.StopSession();
        _tray?.Dispose();
        _tray = null;
        Current.Exit();
    }

    /// <summary>Runs on the UI thread. Safe to call from any thread.</summary>
    public static void OnUi(Action a) => _ui?.TryEnqueue(() => a());

    public static void QuitFromAnyThread() => OnUi(Quit);
    public static void ShowMainWindow() => OnUi(() => _window?.BringToFront());
}
