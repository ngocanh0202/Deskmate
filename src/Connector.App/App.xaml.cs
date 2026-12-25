using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

namespace Connector.App;

public partial class App : Application
{
    static MainWindow? _window;
    static DispatcherQueue? _ui;

    public static AppHost Host { get; private set; } = null!;

    public App() => InitializeComponent();

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        _ui = DispatcherQueue.GetForCurrentThread();
        Host = new AppHost(Program.DataDirectory);
        _window = new MainWindow();
        _window.Activate();
        Host.ApplyRole();
    }

    /// <summary>Runs on the UI thread. Safe to call from any thread.</summary>
    public static void OnUi(Action a) => _ui?.TryEnqueue(() => a());

    public static void ShowMainWindow() => OnUi(() => _window?.BringToFront());
}
