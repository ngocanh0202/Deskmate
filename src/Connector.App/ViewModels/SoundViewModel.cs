using System.ComponentModel;
using Connector.Core;
using Connector.Platform.Audio;
using Connector.Platform.Sessions;

namespace Connector.App.ViewModels;

/// <summary>The sound card, the same on both machines: "here" is this machine, "other" the one it is paired with.</summary>
public sealed class SoundViewModel : INotifyPropertyChanged, IDisposable
{
    readonly Session?[] _sessions = [App.Host.Session, App.Host.Pc2];
    /// <summary>The machine this one's sound goes to.</summary>
    Session? Other => _sender?.Target ?? _sessions[0];
    readonly SoundSender? _sender = App.Host.Sender;
    readonly SoundPlayer? _player = App.Host.Player;
    readonly Timer _timer; // for the delay and the sound level, which change without an event
    bool _disposed;

    public SoundViewModel()
    {
        foreach (var s in _sessions) if (s is not null) s.Changed += Refresh;
        if (_sender is not null) _sender.Changed += Refresh;
        if (_player is not null) _player.Changed += Refresh;
        App.Host.Settings.Changed += Refresh;
        App.Host.Devices.Changed += Refresh;
        Virtual.PropertyChanged += OnVirtual;
        _timer = new(_ => { if (_player?.IsReceiving == true || _sender?.IsSending == true) Refresh(); }, null, 2000, 2000);
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    void Refresh() => App.OnUi(() => { if (!_disposed) PropertyChanged?.Invoke(this, new(string.Empty)); });
    void OnVirtual(object? s, PropertyChangedEventArgs e) => Refresh();

    static AppSettings S => App.Host.Settings.Current;
    public VirtualSpeakerViewModel Virtual => App.Host.VirtualSpeaker;

    /// <summary>The other machine by name, because "this" and "that" machine are easily mixed up with a screen on each.</summary>
    public string OtherName => Other?.PeerName is { Length: > 0 } name ? name : "máy kia";
    string Others => CanPick ? "các máy phụ" : OtherName;
    public string VolumeHeader => $"Âm lượng trên {OtherName}";
    public string DelayHeader => $"Khi máy này phát tiếng của {Others}";
    public string BackHint => $"Muốn nghe tiếng của {Others} ở máy này: mở Deskmate trên {(CanPick ? "từng máy đó" : OtherName)}, vào Âm thanh và chọn {Environment.MachineName}. Hai chiều không chạy cùng lúc: chọn sau thì được dùng.";

    public bool HasSpeaker => App.Host.Devices.Current.Speakers.Count > 0;
    /// <summary>Unknown while disconnected, so the choice stays open then.</summary>
    public bool OtherHasSpeaker => Other?.PeerDevices is not { Speakers.Count: 0 };
    public bool CanUseBoth => HasSpeaker && OtherHasSpeaker;
    public bool CanSetVolume => OtherHasSpeaker && S.SoundTarget != SoundTarget.Here;

    // RadioButtons reports -1 while it loads.
    public int TargetIndex { get => (int)S.SoundTarget; set { if (value >= 0) App.Host.Settings.Update(s => s with { SoundTarget = (SoundTarget)value }); } }
    /// <summary>With two machines beside this one, the user picks which of them plays its sound.</summary>
    public bool CanPick => App.Host.Pc2 is not null && S.Peer2 is not null;
    public string FirstName => S.Peer?.Name ?? "";
    public string SecondName => S.Peer2?.Name ?? "";
    public int PickIndex { get => S.SoundToSecond ? 1 : 0; set { if (value >= 0 && CanPick) App.Host.Settings.Update(s => s with { SoundToSecond = value == 1 }); } }
    public int DelayIndex { get => S.LowDelay ? 1 : 0; set { if (value >= 0) App.Host.Settings.Update(s => s with { LowDelay = value == 1 }); } }
    public double Volume { get => S.OtherVolume; set => App.Host.Settings.Update(s => s with { OtherVolume = (int)value }); }

    /// <summary>No speaker at all, so Windows plays nothing that could be sent.</summary>
    public bool NeedsVirtual => !Virtual.HasOutput && !Virtual.Installed;
    /// <summary>Sound can still be sent from here, but nothing can be heard here.</summary>
    public bool NoSpeakerHere => !HasSpeaker && !NeedsVirtual;
    public string NoSpeakerText => $"{(CanPick ? "Các máy phụ" : OtherName)} chưa gửi tiếng sang đây được. Hãy cắm loa hoặc tai nghe. Nếu là tai nghe Bluetooth, mở Cài đặt Windows > Bluetooth và thiết bị, rồi bấm Kết nối.";
    public bool NoSpeakerThere => !OtherHasSpeaker;
    public string NoSpeakerThereTitle => $"{OtherName} chưa có loa hoặc tai nghe";
    public string NoSpeakerThereText => $"Nên chưa nghe tiếng của máy này ở đó được. Hãy cắm loa hoặc tai nghe vào {OtherName}. Nếu là tai nghe Bluetooth, trên {OtherName} hãy mở Cài đặt Windows > Bluetooth và thiết bị, rồi bấm Kết nối.";
    public string Note =>
        !Virtual.HasOutput && Virtual.Installed ? "Loa ảo đã cài nhưng chưa chạy. Hãy khởi động lại máy này."
        : _sender?.Muted == true && S.SoundTarget != SoundTarget.Here ? $"Tiếng trên {OtherName} đang tắt. Bấm phím tắt tiếng hoặc tăng âm lượng để bật lại."
        : "";
    /// <summary>Where the sound is, or why it is not on its way.</summary>
    public string SendingText =>
        S.SoundTarget == SoundTarget.Here || NeedsVirtual ? ""
        : Other?.State != LinkState.Connected ? $"Chưa kết nối với {OtherName}, nên chưa gửi được tiếng. Hãy mở Deskmate trên máy đó."
        : _sender?.IsSending != true ? ""
        : _sender.HearsSound ? $"Đang gửi tiếng của máy này sang {OtherName}."
        : $"Đã sẵn sàng gửi sang {OtherName}, nhưng máy này chưa phát tiếng nào ra loa mặc định. Hãy mở nhạc, hoặc xem lại loa đang chọn trong cài đặt âm thanh của Windows.";
    public bool HasSendingText => SendingText.Length > 0;
    public bool HasNote => Note.Length > 0;

    public bool IsReceiving => _player?.IsReceiving == true;
    public string ReceivingText => _player?.LatencyMs is { } ms ? $"Đang phát ở máy này: tiếng của {string.Join(" và ", _player.Playing.Select(s => s.PeerName))}, trễ khoảng {ms:F0} ms." : "";

    public bool ShowVirtual => Virtual.Installed || NeedsVirtual || Virtual.HasMessage;
    public string VirtualText => Virtual.Installed ? "Máy này có loa ảo VB-CABLE của VB-Audio." : "Loa ảo là VB-CABLE của VB-Audio, miễn phí cho cá nhân.";

    public void Dispose()
    {
        _disposed = true;
        _timer.Dispose();
        foreach (var s in _sessions) if (s is not null) s.Changed -= Refresh;
        if (_sender is not null) _sender.Changed -= Refresh;
        if (_player is not null) _player.Changed -= Refresh;
        App.Host.Settings.Changed -= Refresh;
        App.Host.Devices.Changed -= Refresh;
        Virtual.PropertyChanged -= OnVirtual;
    }
}
