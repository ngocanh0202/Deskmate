using System.Runtime.InteropServices;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Windows.Graphics;

namespace Connector.App;

/// <summary>Says, above everything else, that somebody sees and controls this machine, and ends it.</summary>
public sealed partial class ControlledWindow : Window
{
    bool _over;

    public ControlledWindow(string who)
    {
        InitializeComponent();
        Who.Text = $"{who} đang điều khiển máy này";
        var presenter = OverlappedPresenter.CreateForToolWindow();
        (presenter.IsAlwaysOnTop, presenter.IsResizable, presenter.IsMinimizable, presenter.IsMaximizable) = (true, false, false, false);
        presenter.SetBorderAndTitleBar(true, false);
        AppWindow.SetPresenter(presenter);
        AppWindow.IsShownInSwitchers = false;
        Theme.Follow(this);
        double scale = GetDpiForWindow(WinRT.Interop.WindowNative.GetWindowHandle(this)) / 96.0;
        var size = new SizeInt32((int)(360 * scale), (int)(48 * scale));
        var area = DisplayArea.Primary.WorkArea;
        int gap = (int)(12 * scale);
        AppWindow.MoveAndResize(new(area.X + area.Width - size.Width - gap, area.Y + area.Height - size.Height - gap, size.Width, size.Height));
        AppWindow.Closing += (_, e) => e.Cancel = !_over; // Alt+F4 must not hide it
    }

    public void Finish() { _over = true; Close(); }

    void OnStop(object s, RoutedEventArgs e) => App.Host.RemoteIn?.Stop();

    [LibraryImport("user32.dll")] private static partial uint GetDpiForWindow(nint window);
}
