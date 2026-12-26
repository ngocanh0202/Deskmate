using System.Runtime.InteropServices;
using Connector.Core;
using Connector.Platform.Input;
using Connector.Platform.Remote;
using Connector.Platform.Screen;
using Connector.Platform.Sessions;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace Connector.App;

/// <summary>Another machine's screen. While this window is used, the keyboard belongs to that machine; the mouse does over the picture.</summary>
public sealed partial class RemoteWindow : Window
{
    readonly RemoteViewer _viewer;
    readonly PcInput? _input = App.Host.Input;
    readonly RemoteKeys _keys;
    readonly string _name;
    readonly HashSet<MouseButton> _down = [];
    SwapChainTarget? _target;
    bool _closed, _used;

    public RemoteWindow(PcSession session)
    {
        InitializeComponent();
        _name = session.PeerName ?? "máy phụ";
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "Deskmate.ico"));
        var area = DisplayArea.Primary.WorkArea;
        AppWindow.MoveAndResize(new(area.X + area.Width / 10, area.Y + area.Height / 10, area.Width * 8 / 10, area.Height * 8 / 10));
        _viewer = new(session, (w, h) => new SwapChainTarget(w, h));
        _keys = new(_viewer.Send);
        _viewer.Changed += () => App.OnUi(Refresh);
        Activated += (_, e) => { _used = e.WindowActivationState != WindowActivationState.Deactivated; UseKeys(); };
        Closed += OnClosed;
        Refresh();
    }

    /// <summary>Without a picture the keyboard stays with this machine, or its user could not even leave the window with it.</summary>
    void UseKeys()
    {
        bool use = _used && _viewer.State == RemoteState.Showing;
        if (!_closed && use != _keys.Active) _input?.UseRemote(_keys, use);
    }

    void Refresh()
    {
        if (_closed) return;
        if (_viewer.Target is SwapChainTarget t && t != _target && t.Use(Panel.SetSwapChain)) { _target = t; Fit(); }
        Title = $"{_name} ({(_viewer.State is RemoteState.Showing or RemoteState.Hidden ? _viewer.IsDirect ? "cùng mạng" : "qua Internet" : "chưa kết nối")}) - Deskmate";
        Text.Text = _viewer.State switch
        {
            RemoteState.Connecting => $"Đang kết nối tới {_name}…",
            RemoteState.Hidden => $"{_name} chưa cho xem được màn hình. Có thể nó đang ở màn hình khóa, đang hỏi quyền admin, hoặc màn hình đang để dọc. Hình tự hiện lại khi xem được.",
            RemoteState.Refused => $"{_name} chưa bật \"Cho phép điều khiển từ xa\". Hãy bật mục này trong Deskmate trên máy đó.",
            RemoteState.VersionMismatch => "Hai máy đang dùng hai phiên bản Deskmate khác nhau. Hãy cài cùng một phiên bản trên cả hai máy.",
            RemoteState.Unreachable => $"Không tìm thấy {_name}. Hãy kiểm tra máy đó đang bật và đang mở Deskmate. Nếu nó ở mạng khác, hãy dán link mới nhất của nó vào mục Điều khiển từ xa.",
            _ => "",
        };
        Note.Visibility = _viewer.State == RemoteState.Showing ? Visibility.Collapsed : Visibility.Visible;
        Busy.IsActive = _viewer.State is RemoteState.Connecting or RemoteState.Unreachable;
        Busy.Visibility = Busy.IsActive ? Visibility.Visible : Visibility.Collapsed;
        AdminNote.Visibility = _viewer is { State: RemoteState.Showing, AdminWindowActive: true } ? Visibility.Visible : Visibility.Collapsed;
        if (_viewer.State != RemoteState.Showing) LetGo();
        UseKeys();
    }

    void Fit() { if (_target is { } t) Panel.Fit(Root, t); }
    void OnSize(object s, SizeChangedEventArgs e) => Fit();
    void OnScale(SwapChainPanel s, object e) => Fit();

    bool IsOver(Windows.Foundation.Point p) => p.X >= 0 && p.Y >= 0 && p.X < Panel.ActualWidth && p.Y < Panel.ActualHeight;

    /// <summary>One event can mean a move and several buttons: Windows reports a second button as a move.</summary>
    void OnPointer(object s, PointerRoutedEventArgs e)
    {
        if (_target is not { } t || Panel.ActualWidth == 0) return;
        var point = e.GetCurrentPoint(Panel);
        var p = point.Position;
        if (_viewer.State != RemoteState.Showing || (_down.Count == 0 && !IsOver(p))) return;
        _viewer.Send(new MouseMoveTo((int)Math.Floor(p.X * t.Width / Panel.ActualWidth), (int)Math.Floor(p.Y * t.Height / Panel.ActualHeight)));
        var b = point.Properties;
        Set(MouseButton.Left, b.IsLeftButtonPressed || (point.PointerDeviceType != PointerDeviceType.Mouse && point.IsInContact && !b.IsRightButtonPressed));
        Set(MouseButton.Right, b.IsRightButtonPressed);
        Set(MouseButton.Middle, b.IsMiddleButtonPressed);
        Set(MouseButton.X1, b.IsXButton1Pressed);
        Set(MouseButton.X2, b.IsXButton2Pressed);
        if (_down.Count > 0) Root.CapturePointer(e.Pointer); else Root.ReleasePointerCaptures();
        e.Handled = true;
    }

    void Set(MouseButton button, bool down)
    {
        if (down ? _down.Add(button) : _down.Remove(button)) _viewer.Send(new MouseButtonMsg(button, down));
    }

    void OnLost(object s, PointerRoutedEventArgs e) => LetGo();
    void LetGo() { foreach (var b in _down.ToArray()) Set(b, false); }

    void OnWheel(object s, PointerRoutedEventArgs e)
    {
        var point = e.GetCurrentPoint(Panel);
        if (IsOver(point.Position)) _viewer.Send(new MouseWheel(point.Properties.MouseWheelDelta, point.Properties.IsHorizontalMouseWheel));
        e.Handled = true;
    }

    void OnClosed(object s, WindowEventArgs e)
    {
        _closed = true;
        _input?.UseRemote(_keys, false);
        Panel.SetSwapChain(0);
        Task.Run(_viewer.Dispose); // it waits for its connection
    }
}
