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
    bool Sends => S.SoundTarget != SoundTarget.Here;
    bool NeedsRestart => !Virtual.HasOutput && Virtual.Installed;
    bool Muted => _sender?.Muted == true && Sends;

    // At most one problem at a time, the first to solve.
    public string TroubleTitle => NeedsVirtual ? "Máy này không có loa"
        : NeedsRestart ? "Loa ảo chưa chạy"
        : Sends && !OtherHasSpeaker ? $"{OtherName} chưa có loa hoặc tai nghe"
        : Muted ? $"Tiếng trên {OtherName} đang tắt"
        : "";
    public string TroubleText => NeedsVirtual ? "Windows chưa phát tiếng nào để gửi đi. Hãy cài loa ảo VB-CABLE của VB-Audio, miễn phí cho cá nhân, để nghe tiếng của máy này ở máy khác."
        : NeedsRestart ? "Loa ảo đã cài xong. Hãy khởi động lại máy này để dùng."
        : Sends && !OtherHasSpeaker ? $"Hãy cắm loa hoặc tai nghe vào {OtherName}. Nếu là tai nghe Bluetooth, hãy kết nối nó trong Cài đặt Windows của {OtherName}."
        : Muted ? "Bấm phím tắt tiếng hoặc tăng âm lượng để bật lại."
        : "";
    public bool HasTrouble => TroubleTitle.Length > 0;
    public bool IsRunning => !HasTrouble && (IsReceiving || (_sender?.IsSending == true && _sender.HearsSound));
    public string StateText => HasTrouble ? "Cần xử lý" : IsRunning ? "Đang chạy"
        : !Sends ? HasSpeaker ? "Phát ở máy này" : "Chưa có loa" : Other?.State != LinkState.Connected ? "Chưa kết nối" : "Sẵn sàng";

    /// <summary>The way back: the other machines' sound, heard here.</summary>
    public string BackHeader => $"Nghe tiếng của {Others} ở máy này";
    public string BackText => IsReceiving ? ReceivingText
        : NoSpeakerHere || NeedsVirtual ? "Hãy cắm loa hoặc tai nghe vào máy này trước. Nếu là tai nghe Bluetooth, hãy kết nối nó trong cài đặt Bluetooth."
        : $"Đang tắt. Muốn nghe, hãy mở Deskmate trên {(CanPick ? "từng máy đó" : OtherName)}, vào Âm thanh và chọn {Environment.MachineName}. Hai chiều không chạy cùng lúc: chọn sau thì được dùng.";
    /// <summary>Where the sound is, or why it is not on its way.</summary>
    public string SendingText =>
        !OtherHasSpeaker && !Sends ? !HasSpeaker ? "Cả hai máy đều chưa có loa hoặc tai nghe." : $"{OtherName} chưa có loa hoặc tai nghe, nên chỉ nghe được ở máy này."
        : !Sends || HasTrouble ? ""
        : Other?.State != LinkState.Connected ? $"Chưa kết nối với {OtherName}. Hãy mở Deskmate trên máy đó."
        : _sender?.IsSending != true ? ""
        : _sender.HearsSound ? $"Đang gửi tiếng của máy này sang {OtherName}."
        : $"Đã sẵn sàng gửi sang {OtherName}, nhưng máy này chưa phát tiếng nào. Hãy mở nhạc thử.";
    public bool HasSendingText => SendingText.Length > 0;

    public bool IsReceiving => _player?.IsReceiving == true;
    string ReceivingText => _player?.LatencyMs is { } ms ? $"Đang phát tiếng của {string.Join(" và ", _player.Playing.Select(s => s.PeerName))}, trễ khoảng {ms:F0} ms." : "Đang phát.";

    public bool HasAdvanced => HasSpeaker || Virtual.Installed;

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
