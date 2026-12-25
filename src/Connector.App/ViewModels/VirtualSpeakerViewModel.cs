using CommunityToolkit.Mvvm.ComponentModel;
using Connector.Core;
using Connector.Platform.Os;
using Connector.Platform.Sessions;

namespace Connector.App.ViewModels;

/// <summary>Installing and removing the virtual speaker. One instance for the whole app; UI thread only.</summary>
public sealed partial class VirtualSpeakerViewModel : ObservableObject
{
    readonly SettingsService _settings;
    readonly VirtualSpeaker _speaker;
    readonly Timer _timer;

    public VirtualSpeakerViewModel(SettingsService settings, string directory)
    {
        _settings = settings;
        _speaker = new(new HttpClientHandler(), Path.Combine(directory, "virtual-speaker"));
        (Installed, HasOutput) = (VirtualSpeaker.IsInstalled, VirtualSpeaker.AnyOutput());
        _timer = new(_ =>
        {
            var (installed, output) = (VirtualSpeaker.IsInstalled, VirtualSpeaker.AnyOutput());
            App.OnUi(() => (Installed, HasOutput) = (installed, output));
        }, null, 3000, 3000);
    }

    [ObservableProperty, NotifyPropertyChangedFor(nameof(ButtonText))] public partial bool Installed { get; private set; }
    /// <summary>Windows has something to play on, real or virtual.</summary>
    [ObservableProperty] public partial bool HasOutput { get; private set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanStart))] public partial bool IsBusy { get; private set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasMessage))] public partial string Message { get; private set; } = "";
    public bool HasMessage => Message.Length > 0;
    public bool CanStart => !IsBusy;
    public string ButtonText => Installed ? "Gỡ loa ảo" : "Cài loa ảo";

    /// <summary>The maker's setup window does both.</summary>
    public async void OpenSetup()
    {
        if (IsBusy) return;
        bool was = Installed;
        IsBusy = true;
        Message = "Đang tải bộ cài của VB-Audio…";
        try
        {
            bool allowed = await _speaker.OpenSetupAsync(p => { if (p >= 1) App.OnUi(() => Message = was ? "Trong cửa sổ VB-CABLE, bấm Remove Driver." : "Trong cửa sổ VB-CABLE, bấm Install Driver."); }, CancellationToken.None);
            Installed = VirtualSpeaker.IsInstalled;
            Message = !allowed ? "Windows chưa được cho phép mở bộ cài. Bạn có thể thử lại."
                : Installed == was ? (was ? "Loa ảo vẫn còn trên máy." : "Loa ảo chưa được cài.")
                : Installed ? "Đã cài loa ảo. Hãy khởi động lại máy này để dùng." : "Đã gỡ loa ảo. Hãy khởi động lại máy này để hoàn tất.";
            // It can only be meant for the other machine when this one has no real speaker.
            if (Installed && !was && App.Host.Devices.Current.Speakers.Count == 0) _settings.Update(s => s with { SoundTarget = SoundTarget.Other });
        }
        catch (DownloadException) { Message = "Không tải được bộ cài. Hãy xem lại kết nối Internet, hoặc tự tải ở trang của VB-Audio."; }
        finally { IsBusy = false; }
    }
}
