using System.ComponentModel;
using Connector.Core;
using Connector.Platform.Audio;
using Connector.Platform.Sessions;

namespace Connector.App.ViewModels;

/// <summary>The sound card, the same on both machines: "here" is this machine, "other" the one it is paired with.</summary>
public sealed class SoundViewModel : INotifyPropertyChanged, IDisposable
{
    readonly Session? _session = App.Host.Session;
    readonly SoundSender? _sender = App.Host.Sender;
    readonly SoundPlayer? _player = App.Host.Player;
    readonly Timer _timer; // for the delay and the sound level, which change without an event
    bool _disposed;

    public SoundViewModel()
    {
        if (_session is not null) _session.Changed += Refresh;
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

    public bool HasSpeaker => App.Host.Devices.Current.Speakers.Count > 0;
    /// <summary>Unknown while disconnected, so the choice stays open then.</summary>
    public bool OtherHasSpeaker => _session?.PeerDevices is not { Speakers.Count: 0 };
    public bool CanUseBoth => HasSpeaker && OtherHasSpeaker;
    public bool CanSetVolume => OtherHasSpeaker && S.SoundTarget != SoundTarget.Here;

    // RadioButtons reports -1 while it loads.
    public int TargetIndex { get => (int)S.SoundTarget; set { if (value >= 0) App.Host.Settings.Update(s => s with { SoundTarget = (SoundTarget)value }); } }
    public int DelayIndex { get => S.LowDelay ? 1 : 0; set { if (value >= 0) App.Host.Settings.Update(s => s with { LowDelay = value == 1 }); } }
    public double Volume { get => S.OtherVolume; set => App.Host.Settings.Update(s => s with { OtherVolume = (int)value }); }

    /// <summary>No speaker at all, so Windows plays nothing that could be sent.</summary>
    public bool NeedsVirtual => !Virtual.HasOutput && !Virtual.Installed;
    public string Note =>
        !OtherHasSpeaker ? "Không tìm thấy loa trên máy kia."
        : !Virtual.HasOutput && Virtual.Installed ? "Loa ảo đã cài nhưng chưa chạy. Hãy khởi động lại máy này."
        : _sender?.Muted == true && S.SoundTarget != SoundTarget.Here ? "Tiếng trên máy kia đang tắt. Bấm phím tắt tiếng hoặc tăng âm lượng để bật lại."
        : "";
    /// <summary>Where the sound is, or why it is not on its way.</summary>
    public string SendingText =>
        S.SoundTarget == SoundTarget.Here || NeedsVirtual ? ""
        : _session?.State != LinkState.Connected ? "Chưa kết nối với máy kia, nên chưa gửi được tiếng. Hãy mở Deskmate trên máy kia."
        : _sender?.IsSending != true ? ""
        : _sender.HearsSound ? "Đang gửi tiếng sang máy kia."
        : "Đã sẵn sàng gửi, nhưng máy này chưa phát tiếng nào ra loa mặc định. Hãy mở nhạc, hoặc xem lại loa đang chọn trong cài đặt âm thanh của Windows.";
    public bool HasSendingText => SendingText.Length > 0;
    public bool HasNote => Note.Length > 0;

    public bool IsReceiving => _player?.IsReceiving == true;
    public string ReceivingText => _player?.LatencyMs is { } ms ? $"Đang phát giùm tiếng của máy kia, trễ khoảng {ms:F0} ms." : "";

    public bool ShowVirtual => Virtual.Installed || NeedsVirtual || Virtual.HasMessage;
    public string VirtualText => Virtual.Installed ? "Máy này có loa ảo VB-CABLE của VB-Audio." : "Loa ảo là VB-CABLE của VB-Audio, miễn phí cho cá nhân.";

    public void Dispose()
    {
        _disposed = true;
        _timer.Dispose();
        if (_session is not null) _session.Changed -= Refresh;
        if (_sender is not null) _sender.Changed -= Refresh;
        if (_player is not null) _player.Changed -= Refresh;
        App.Host.Settings.Changed -= Refresh;
        App.Host.Devices.Changed -= Refresh;
        Virtual.PropertyChanged -= OnVirtual;
    }
}
