using System.Runtime.InteropServices;
using Connector.Platform.Screen;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace Connector.App;

/// <summary>The PC's extra monitor, over the whole main screen of this machine.</summary>
public sealed partial class ScreenWindow : Window
{
    readonly DispatcherTimer _hide = new() { Interval = TimeSpan.FromSeconds(3) };
    SwapChainTarget? _target;
    Windows.Foundation.Point? _pointer;
    bool _done;

    public ScreenWindow()
    {
        InitializeComponent();
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "Deskmate.ico"));
        var area = DisplayArea.Primary.OuterBounds; // the size the PC was told
        AppWindow.Move(new(area.X, area.Y));
        AppWindow.SetPresenter(AppWindowPresenterKind.FullScreen);
        _hide.Tick += (_, _) => { _hide.Stop(); Leave.Visibility = Visibility.Collapsed; };
        Closed += (_, _) => { _hide.Stop(); if (!_done) App.Host.ScreenIn?.Leave(); };
    }

    /// <summary>Shows the pictures that arrive there from now on.</summary>
    public void Show(SwapChainTarget target)
    {
        if (!target.Use(SetSwapChain)) return; // over already; what follows is on its way
        _target = target;
        Fit();
        Activate();
        // Nobody clicked on this machine, so Windows may not let it come to the front by itself.
        SetWindowPos(WinRT.Interop.WindowNative.GetWindowHandle(this), -1, 0, 0, 0, 0, 0x53); // topmost; no size, move or activation; show
        Root.Focus(FocusState.Programmatic);
    }

    /// <summary>The PC ended it, or is not there any more.</summary>
    public void Finish()
    {
        _done = true;
        SetSwapChain(0);
        Close();
    }

    /// <summary>As large as fits, the rest stays black. The same size as the screen is shown pixel for pixel.</summary>
    void Fit()
    {
        if (_target is not { } t || Root.ActualWidth == 0) return;
        double scale = Math.Min(Root.ActualWidth / t.Width, Root.ActualHeight / t.Height), pixel = 1 / Root.XamlRoot.RasterizationScale;
        if (Math.Abs(scale / pixel - 1) < 0.002) scale = pixel;
        (Panel.Width, Panel.Height) = (t.Width * scale, t.Height * scale);
        t.SetScale((float)scale);
    }
    void OnSize(object s, SizeChangedEventArgs e) => Fit();
    void OnScale(SwapChainPanel s, object e) => Fit();

    /// <summary>This machine's own pointer moved, so its user may want it back. Windows also reports one that lies still.</summary>
    void OnPointer(object s, PointerRoutedEventArgs e)
    {
        var p = e.GetCurrentPoint(Root).Position;
        bool moved = _pointer is { } was && Math.Abs(was.X - p.X) + Math.Abs(was.Y - p.Y) > 2;
        _pointer = p;
        if (!moved) return;
        Leave.Visibility = Visibility.Visible;
        _hide.Stop(); _hide.Start();
    }

    void OnEscape(KeyboardAccelerator s, KeyboardAcceleratorInvokedEventArgs e) { e.Handled = true; Close(); }
    void OnLeave(object s, RoutedEventArgs e) => Close();

    unsafe void SetSwapChain(nint chain)
    {
        var id = new Guid("63aad0b8-7c24-40ff-85a8-640d944cc325"); // ISwapChainPanelNative
        Marshal.ThrowExceptionForHR(Marshal.QueryInterface(((WinRT.IWinRTObject)Panel).NativeObject.ThisPtr, in id, out var native));
        try { ((delegate* unmanaged[Stdcall]<nint, nint, int>)(*(nint**)native)[3])(native, chain); }
        finally { Marshal.Release(native); }
    }

    [LibraryImport("user32.dll")] private static partial int SetWindowPos(nint window, nint after, int x, int y, int w, int h, uint flags);
}
