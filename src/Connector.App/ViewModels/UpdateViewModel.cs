using CommunityToolkit.Mvvm.ComponentModel;
using Connector.Platform.Os;
using Connector.Platform.Sessions;

namespace Connector.App.ViewModels;

/// <summary>Checking for and installing new versions. One instance for the whole app; UI thread only.</summary>
public sealed partial class UpdateViewModel : ObservableObject
{
    readonly SettingsService _settings;
    readonly Updater _updater;
    UpdateInfo? _found;

    public UpdateViewModel(SettingsService settings, string directory)
    {
        _settings = settings;
        var v = typeof(UpdateViewModel).Assembly.GetName().Version!;
        _updater = new(new HttpClientHandler(), new(v.Major, v.Minor, v.Build), Path.Combine(directory, "update"));
        _ = CheckDaily();
    }

    public string VersionText => $"Phiên bản {_updater.Current}";
    [ObservableProperty] public partial string Message { get; set; } = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanCheck), nameof(CanInstall))] public partial bool IsBusy { get; set; }
    [ObservableProperty] public partial double Progress { get; set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanInstall))] public partial bool HasUpdate { get; set; }
    public bool CanCheck => !IsBusy;
    public bool CanInstall => HasUpdate && !IsBusy;

    public bool Automatic { get => _settings.Current.AutoCheckUpdates; set => _settings.Update(s => s with { AutoCheckUpdates = value }); }

    async Task CheckDaily()
    {
        while (true)
        {
            if (Automatic) await Check(quiet: true);
            await Task.Delay(TimeSpan.FromHours(24));
        }
    }

    public async void CheckNow() => await Check(quiet: false);

    async Task Check(bool quiet)
    {
        if (IsBusy) return;
        IsBusy = true;
        if (!quiet) Message = "Đang kiểm tra…";
        try
        {
            _found = await _updater.CheckAsync(CancellationToken.None);
            HasUpdate = _found is not null;
            if (_found is not null) Message = $"Có bản mới {_found.Version}. Hãy cập nhật trên cả hai máy.";
            else if (!quiet) Message = "Bạn đang dùng bản mới nhất.";
        }
        catch (DownloadException e)
        {
            if (!quiet) Message = e.RetryAt is { } at
                ? $"GitHub đang giới hạn số lần kiểm tra từ mạng này. Hãy thử lại sau {at.ToLocalTime():HH:mm}, hoặc tải ở trang tải về."
                : $"Chưa hỏi được GitHub (lỗi: {e.Reason}). Hãy thử lại, hoặc tải ở trang tải về.";
        }
        finally { IsBusy = false; }
    }

    public async void Install()
    {
        if (_found is not { } info || IsBusy) return;
        IsBusy = true;
        Progress = 0;
        Message = $"Đang tải bản {info.Version}…";
        try
        {
            var file = await _updater.DownloadAsync(info, p => App.OnUi(() => Progress = p * 100), CancellationToken.None);
            Message = "Đang cài. Deskmate sẽ tự mở lại.";
            await Task.Run(() => Updater.Install(file, info));
            Message = "Chưa cập nhật vì Windows chưa được cho phép cài. Bạn có thể thử lại.";
        }
        catch (DownloadException e) { Message = $"Tải bản mới không thành công (lỗi: {e.Reason}). Hãy thử lại, hoặc tải ở trang tải về."; }
        finally { IsBusy = false; }
    }
}
