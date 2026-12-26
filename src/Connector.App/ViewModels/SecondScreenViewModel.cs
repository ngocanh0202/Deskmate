using System.ComponentModel;
using Connector.Platform.Os;
using Connector.Platform.Screen;

namespace Connector.App.ViewModels;

/// <summary>The second screen card on the PC.</summary>
public sealed class SecondScreenViewModel : INotifyPropertyChanged, IDisposable
{
    readonly SecondScreen? _screen = App.Host.Screen;
    readonly DisplayDriver _driver = new(new HttpClientHandler(), Path.Combine(Program.DataDirectory, "display"));
    readonly Timer _timer; // the delay changes without an event
    string _message = "";
    bool _disposed;

    public SecondScreenViewModel()
    {
        if (_screen is not null) _screen.Changed += Refresh;
        App.Host.Settings.Changed += Refresh;
        _timer = new(_ => { if (_screen?.State == SecondScreenState.Showing) Refresh(); }, null, 2000, 2000);
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    /// <summary>The user wants it, but the driver is not here yet.</summary>
    public event Action? DriverWanted;
    void Refresh() => App.OnUi(() => { if (!_disposed) PropertyChanged?.Invoke(this, new(string.Empty)); });

    static string Name => App.Host.Settings.Current.Peer?.Name ?? "Máy phụ";
    public string Header => $"{Name} đang là";
    public bool IsBusy { get; private set; }
    public bool CanChoose => !IsBusy;
    public bool Installed { get; private set; } = DisplayDriver.IsInstalled;
    public bool CanRemove => Installed && !IsBusy;

    /// <summary>-1 comes from the control while it is being built or taken down.</summary>
    public int ModeIndex
    {
        get => App.Host.Settings.Current.SecondScreen ? 1 : 0;
        set
        {
            if (value < 0 || value == ModeIndex) return;
            _message = "";
            if (value == 1 && !(Installed = DisplayDriver.IsInstalled)) { Refresh(); DriverWanted?.Invoke(); return; }
            App.Host.Settings.Update(s => s with { SecondScreen = value == 1 });
        }
    }

    public string Status => _message.Length > 0 ? _message : _screen?.State switch
    {
        SecondScreenState.NotInstalled => "Trình điều khiển màn hình ảo không còn trên máy này. Hãy chọn Máy riêng, rồi chọn lại Màn hình thứ hai để cài.",
        SecondScreenState.NotConnected => $"Đang chờ kết nối với {Name}.",
        SecondScreenState.Asking => $"Đang mở trên {Name}…",
        SecondScreenState.Refused when App.Host.Pc?.PeerDevices is { IsSpeakerOnly: true } => $"{Name} chỉ làm loa được. Hãy chọn lại Máy riêng.",
        SecondScreenState.Refused => $"{Name} chưa hiện được hình. Hãy xem mục \"Cho phép máy chính điều khiển máy này\" trên máy đó đã bật chưa.",
        SecondScreenState.Failed => "Windows chưa tạo được màn hình thứ hai. Deskmate đang thử lại.",
        SecondScreenState.NoPicture => $"Không gửi được hình sang {Name}, nên màn hình thứ hai tạm đóng. Hãy xem tường lửa trên máy đó có chặn Deskmate không. Deskmate sẽ thử lại sau một phút.",
        SecondScreenState.Showing => _screen.DelayMs >= 1 ? $"Đang hiện trên {Name}, trễ khoảng {_screen.DelayMs:F0} ms." : $"Đang hiện trên {Name}.",
        _ => "",
    };
    public bool HasStatus => Status.Length > 0;

    public async void Install()
    {
        if (IsBusy) return;
        await Run("Đang tải và cài trình điều khiển…", async () =>
        {
            var r = await _driver.InstallAsync(CancellationToken.None);
            if (r == DisplaySetupResult.Done) App.Host.Settings.Update(s => s with { SecondScreen = true });
            return r switch
            {
                DisplaySetupResult.Done => "",
                DisplaySetupResult.NotAllowed => "Windows chưa được cho phép cài. Bạn có thể thử lại.",
                DisplaySetupResult.BelongsToAnother => "Máy này đã có Virtual Display Driver do phần mềm khác cài. Hãy gỡ bản đó trước, rồi thử lại.",
                _ => "Không cài được trình điều khiển. Hãy khởi động lại máy rồi thử lại.",
            };
        });
    }

    public async void Remove()
    {
        if (IsBusy) return;
        await Run("Đang gỡ trình điều khiển…", async () =>
        {
            App.Host.Settings.Update(s => s with { SecondScreen = false });
            for (int i = 0; i < 50 && _screen?.IsAttached == true; i++) await Task.Delay(100);
            return await _driver.RemoveAsync(CancellationToken.None) switch
            {
                DisplaySetupResult.Done => "Đã gỡ trình điều khiển màn hình ảo.",
                DisplaySetupResult.NotAllowed => "Windows chưa được cho phép gỡ. Bạn có thể thử lại.",
                _ => "Chưa gỡ hết được. Hãy khởi động lại máy rồi thử lại.",
            };
        });
    }

    async Task Run(string meanwhile, Func<Task<string>> work)
    {
        (IsBusy, _message) = (true, meanwhile);
        Refresh();
        try { _message = await work(); }
        catch (DownloadException) { _message = "Không tải được trình điều khiển. Hãy xem lại kết nối Internet rồi thử lại."; }
        finally
        {
            Installed = DisplayDriver.IsInstalled;
            IsBusy = false;
            _screen?.Look();
            Refresh();
        }
    }

    public void Dispose()
    {
        _disposed = true;
        _timer.Dispose();
        if (_screen is not null) _screen.Changed -= Refresh;
        App.Host.Settings.Changed -= Refresh;
    }
}
