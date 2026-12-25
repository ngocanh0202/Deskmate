using CommunityToolkit.Mvvm.ComponentModel;
using Connector.Core;
using Connector.Platform.Audio;
using Connector.Platform.Os;
using Connector.Platform.Sessions;

namespace Connector.App.ViewModels;

/// <summary>Installing and removing one virtual cable. One instance of each for the whole app; UI thread only.</summary>
public sealed partial class VirtualSpeakerViewModel : ObservableObject
{
    readonly SettingsService _settings;
    readonly VirtualSpeaker _speaker;
    readonly CableDriver _driver;
    bool First => _driver == CableDriver.VbCable;
    string Name => First ? "loa ảo" : "cáp ảo thứ hai";
    readonly Timer _timer;
    /// <summary>What to do if the setup turns out to have worked after all: it can hand over to another program and close first.</summary>
    Action? _late;
    bool _before;

    public VirtualSpeakerViewModel(SettingsService settings, string directory, CableDriver? driver = null)
    {
        (_settings, _driver) = (settings, driver ?? CableDriver.VbCable);
        _speaker = new(new HttpClientHandler(), Path.Combine(directory, "virtual-speaker"), _driver);
        (Installed, HasOutput) = (_driver.IsInstalled, VirtualSpeaker.AnyOutput());
        _timer = new(_ =>
        {
            var (installed, output) = (_driver.IsInstalled, VirtualSpeaker.AnyOutput());
            App.OnUi(() =>
            {
                (Installed, HasOutput) = (installed, output);
                if (_late is { } finish && !IsBusy && Installed != _before) { _late = null; finish(); }
            });
        }, null, 3000, 3000);
    }

    [ObservableProperty, NotifyPropertyChangedFor(nameof(ButtonText))] public partial bool Installed { get; private set; }
    /// <summary>Windows has something to play on, real or virtual.</summary>
    [ObservableProperty] public partial bool HasOutput { get; private set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanStart))] public partial bool IsBusy { get; private set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasMessage))] public partial string Message { get; private set; } = "";
    public bool HasMessage => Message.Length > 0;
    public bool CanStart => !IsBusy;
    public string ButtonText => (Installed ? "Gỡ " : "Cài ") + Name;

    /// <summary>What to press in the maker's window.</summary>
    string Steps(bool removing) => First
        ? removing ? "Trong cửa sổ VB-CABLE, bấm Remove Driver." : "Trong cửa sổ VB-CABLE, bấm Install Driver."
        : removing ? "Trong cửa sổ Virtual Audio Cable, bấm Yes để gỡ." : "Trong cửa sổ Virtual Audio Cable, bấm Yes, I accept, Install. Khi nó hỏi về thiết bị mặc định, bấm No.";

    /// <summary>The setup, or Windows a little later, may make the new cable the default speaker. Then this machine's sound would go into it.</summary>
    static async Task PutBackDefaults(DefaultsBefore before)
    {
        foreach (int wait in (int[])[0, 2000, 4000, 6000])
        {
            await Task.Delay(wait);
            await Task.Run(before.PutBack);
        }
    }

    /// <summary>Installs, or removes if it is there, in the maker's window.</summary>
    public async void OpenSetup()
    {
        if (IsBusy) return;
        bool was = Installed;
        IsBusy = true;
        _late = null;
        var before = new DefaultsBefore(new WindowsDefaultDevices());
        Message = was && !First ? Steps(true) : "Đang tải bộ cài…";
        try
        {
            bool allowed = was && !First ? await _speaker.RemoveAsync(CancellationToken.None)
                : await _speaker.OpenSetupAsync(p => { if (p >= 1) App.OnUi(() => Message = Steps(was)); }, CancellationToken.None);
            if (!allowed) { Message = "Windows chưa được cho phép mở bộ cài. Bạn có thể thử lại."; return; }
            for (int i = 0; i < 10 && _driver.IsInstalled == was; i++) await Task.Delay(500);
            Installed = _driver.IsInstalled;
            void Finish()
            {
                if (Installed) _ = PutBackDefaults(before);
                Message = !First ? (Installed ? "Đã cài cáp ảo thứ hai." : "Đã gỡ cáp ảo thứ hai.")
                    : Installed ? "Đã cài loa ảo. Hãy khởi động lại máy này để dùng." : "Đã gỡ loa ảo. Hãy khởi động lại máy này để hoàn tất.";
                // It can only be meant for the other machine when this one has no real speaker.
                if (First && Installed && App.Host.Devices.Current.Speakers.Count == 0) _settings.Update(s => s with { SoundTarget = SoundTarget.Other });
            }
            if (Installed != was) { Finish(); return; }
            Message = $"{char.ToUpper(Name[0])}{Name[1..]} {(was ? "vẫn còn trên máy" : "chưa được cài")}.";
            (_before, _late) = (was, Finish);
        }
        catch (DownloadException) { Message = "Không tải được bộ cài. Hãy xem lại kết nối Internet, hoặc tự tải ở trang của hãng."; }
        finally { IsBusy = false; }
    }
}
