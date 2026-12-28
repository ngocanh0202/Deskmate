using System.Runtime.InteropServices;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Windows.Graphics;

namespace Connector.App;

/// <summary>Asks before the app ends, because that also cuts the other machine off. In the middle: messages from Windows would cover it in the corner.</summary>
public sealed partial class QuitWindow : Window
{
    public QuitWindow()
    {
        InitializeComponent();
        var presenter = OverlappedPresenter.CreateForDialog();
        presenter.IsAlwaysOnTop = true;
        AppWindow.SetPresenter(presenter);
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "Deskmate.ico"));
        Theme.Follow(this);
        double scale = GetDpiForWindow(WinRT.Interop.WindowNative.GetWindowHandle(this)) / 96.0;
        var size = new SizeInt32((int)(420 * scale), (int)(200 * scale));
        var area = DisplayArea.Primary.WorkArea;
        AppWindow.MoveAndResize(new(area.X + (area.Width - size.Width) / 2, area.Y + (area.Height - size.Height) / 2, size.Width, size.Height));
    }

    void OnStay(object s, RoutedEventArgs e) => Close();
    void OnQuit(object s, RoutedEventArgs e) => App.Quit();

    [LibraryImport("user32.dll")] private static partial uint GetDpiForWindow(nint window);
}
