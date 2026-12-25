using System.Runtime.InteropServices;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Windows.Graphics;

namespace Connector.App;

/// <summary>Asks to run as admin, in the corner and above the admin window that caused it.</summary>
public sealed partial class ElevationWindow : Window
{
    public ElevationWindow()
    {
        InitializeComponent();
        var presenter = OverlappedPresenter.CreateForDialog();
        presenter.IsAlwaysOnTop = true;
        AppWindow.SetPresenter(presenter);
        AppWindow.TitleBar.PreferredTheme = TitleBarTheme.UseDefaultAppMode;
        double scale = GetDpiForWindow(WinRT.Interop.WindowNative.GetWindowHandle(this)) / 96.0;
        var size = new SizeInt32((int)(420 * scale), (int)(220 * scale));
        var area = DisplayArea.Primary.WorkArea;
        int gap = (int)(16 * scale);
        AppWindow.MoveAndResize(new(area.X + area.Width - size.Width - gap, area.Y + area.Height - size.Height - gap, size.Width, size.Height));
        Closed += (_, _) => App.Host.Prompt.Later(); // closing it means "not now"
    }

    void OnAllow(object s, RoutedEventArgs e)
    {
        if (!App.RestartElevated()) Close();
    }
    void OnLater(object s, RoutedEventArgs e) => Close();
    void OnNever(object s, RoutedEventArgs e) { App.Host.Prompt.Never(); Close(); }

    [LibraryImport("user32.dll")] private static partial uint GetDpiForWindow(nint window);
}
