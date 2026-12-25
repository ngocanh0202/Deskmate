using System.Runtime.InteropServices;
using Connector.App.Views;
using Connector.Core;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Windows.Graphics;

namespace Connector.App;

public sealed partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(Bar);
        double scale = GetDpiForWindow(WinRT.Interop.WindowNative.GetWindowHandle(this)) / 96.0;
        int workHeight = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Nearest).WorkArea.Height;
        AppWindow.Resize(new SizeInt32((int)(520 * scale), Math.Min((int)(860 * scale), workHeight - 40)));
#if DEBUG
        if (Environment.GetCommandLineArgs().Contains("--light")) ((FrameworkElement)Content).RequestedTheme = ElementTheme.Light;
#endif
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "Deskmate.ico"));
        AppWindow.Closing += (window, e) => { e.Cancel = true; window.Hide(); }; // it stays in the tray
        App.Host.RouteChanged += () => App.OnUi(Navigate);
    }

    void Navigate()
    {
        var s = App.Host.Settings.Current;
        var page = s.Role == Role.Unset ? typeof(SetupPage)
            : s.Peer is null ? typeof(PairingPage)
            : s.Role == Role.Pc ? typeof(PcPage) : typeof(LaptopPage);
        Root.Navigate(page);
        Root.BackStack.Clear();
    }

    public void BringToFront()
    {
        AppWindow.Show();
        if (AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized } p) p.Restore();
        Activate();
    }

    [LibraryImport("user32.dll")] private static partial uint GetDpiForWindow(nint window);
}
