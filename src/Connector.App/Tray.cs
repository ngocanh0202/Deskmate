using CommunityToolkit.Mvvm.Input;
using Connector.Core;
using Connector.Platform.Sessions;
using H.NotifyIcon;
using H.NotifyIcon.Core;
using Microsoft.UI.Xaml.Controls;

namespace Connector.App;

/// <summary>The icon by the clock. The app keeps running there while its window is closed.</summary>
public sealed class Tray : IDisposable
{
    readonly TaskbarIcon _icon;
    readonly MenuFlyoutItem _status = new() { IsEnabled = false };
    readonly ToggleMenuFlyoutItem _lock = new() { Text = "Khóa chuyển máy" };

    public Tray()
    {
        _lock.Command = new RelayCommand(() => { App.Host.Input?.ToggleLock(); Refresh(); });
        var menu = new MenuFlyout();
        menu.Items.Add(new MenuFlyoutItem { Text = "Mở Deskmate", Command = new RelayCommand(App.ShowMainWindow) });
        menu.Items.Add(_status);
        menu.Items.Add(_lock);
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(new MenuFlyoutItem { Text = "Thoát", Command = new RelayCommand(App.Quit) });
        _icon = new TaskbarIcon
        {
            Icon = new System.Drawing.Icon(Path.Combine(AppContext.BaseDirectory, "Assets", "Deskmate.ico")),
            ContextFlyout = menu,
            ContextMenuMode = ContextMenuMode.PopupMenu,
            LeftClickCommand = new RelayCommand(App.ShowMainWindow),
            NoLeftClickDelay = true,
        };
        _icon.ForceCreate(enablesEfficiencyMode: false);
        Refresh();
    }

    /// <summary>UI thread only.</summary>
    public void Refresh()
    {
        var host = App.Host;
        _status.Text = host.Session is not { } s || host.Settings.Current.Peer is null ? "Chưa ghép đôi"
            : s.State == LinkState.Connected ? $"Đã kết nối với {s.PeerName}" : "Chưa kết nối";
        _lock.IsEnabled = host.Input is not null;
        _lock.IsChecked = host.Input?.Locked == true;
        _icon.ToolTipText = "Deskmate: " + _status.Text;
    }

    public void Dispose() => _icon.Dispose();
}
