using System.Security.Cryptography;
using System.Text;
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
    bool _disposed;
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
        menu.Items.Add(new MenuFlyoutItem { Text = "Thoát", Command = new RelayCommand(App.AskQuit) });
        _icon = new TaskbarIcon
        {
            Icon = new System.Drawing.Icon(Path.Combine(AppContext.BaseDirectory, "Assets", "Deskmate.ico")),
            ContextFlyout = menu,
            ContextMenuMode = ContextMenuMode.PopupMenu,
            LeftClickCommand = new RelayCommand(App.ShowMainWindow),
            NoLeftClickDelay = true,
        };
        Refresh();
        _ = Show();
    }

    /// <summary>Windows refuses the icon while the taskbar is still starting, or while a crashed copy's icon lingers.</summary>
    async Task Show()
    {
        // A steady id lets Windows remember where the user put the icon.
        var id = new Guid(MD5.HashData(Encoding.UTF8.GetBytes(Environment.ProcessPath + "|" + Program.DataDirectory)));
        while (!_disposed)
        {
            try
            {
                _icon.Id = id;
                _icon.ForceCreate(enablesEfficiencyMode: false);
                return;
            }
            catch (InvalidOperationException) { }
            id = Guid.NewGuid();
            await Task.Delay(2000);
        }
    }

    /// <summary>A message from Windows by the clock. UI thread only.</summary>
    /// <returns>False while the icon is not there yet.</returns>
    public bool Tell(string text, NotificationIcon kind = NotificationIcon.Warning)
    {
        try { _icon.ShowNotification("Deskmate", text, kind); return true; }
        catch (InvalidOperationException) { return false; }
    }

    /// <summary>UI thread only.</summary>
    public void Refresh()
    {
        var host = App.Host;
        _status.Text = host.Session is not { } s || host.Settings.Current.Peer is null ? "Chưa ghép đôi"
            : string.Join(" và ", ((Session?[])[s, host.Pc2]).Where(x => x?.State == LinkState.Connected).Select(x => x!.PeerName)) is { Length: > 0 } names
                ? $"Đã kết nối với {names}" : "Chưa kết nối";
        _lock.IsEnabled = host.Input is not null;
        _lock.IsChecked = host.Input?.Locked == true;
        _icon.ToolTipText = "Deskmate: " + _status.Text;
    }

    public void Dispose() { _disposed = true; _icon.Dispose(); }
}
