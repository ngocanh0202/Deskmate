using Connector.Core;
using Connector.Platform.Audio;
using Connector.Platform.Input;
using Connector.Platform.Sessions;

namespace Connector.App.ViewModels;

public sealed class PcViewModel : SessionViewModel
{
    readonly PcSession _session;
    readonly PcInput? _input = App.Host.Input;
    readonly PcAudio? _audio = App.Host.PcAudio;

    public PcViewModel(PcSession s) : base(s)
    {
        _session = s;
        if (_input is not null) _input.Changed += Refresh;
        if (_audio is not null) _audio.Changed += Refresh;
    }

    public override void Dispose()
    {
        if (_input is not null) _input.Changed -= Refresh;
        if (_audio is not null) _audio.Changed -= Refresh;
        base.Dispose();
    }

    public string InputNote =>
        _input?.Locked == true ? "Đang khóa việc chuyển máy. Bấm Ctrl+Alt+F11 để mở khóa."
        : Connected && !_session.LaptopAllowsControl ? "Laptop đang tắt quyền điều khiển. Hãy bật lại trong Deskmate trên laptop."
        : "";
    public bool HasInputNote => InputNote.Length > 0;

    public bool IsPaused => _session.State == LinkState.Disconnected;
    public string LinkButton => IsPaused ? "Kết nối" : "Ngắt";
    public void ToggleLink() { if (IsPaused) _session.Start(); else _session.Pause(); }

    public bool InputEnabled { get => S.InputEnabled; set => Settings.Update(s => s with { InputEnabled = value }); }
    // RadioButtons reports -1 while it loads.
    public int SideIndex { get => (int)S.LaptopSide; set { if (value >= 0) Settings.Update(s => s with { LaptopSide = (Side)value }); } }
    public int AudioIndex { get => (int)S.AudioTarget; set { if (value >= 0) Settings.Update(s => s with { AudioTarget = (AudioTarget)value }); } }
    public double Volume { get => S.LaptopVolume; set => Settings.Update(s => s with { LaptopVolume = (int)value }); }
    /// <summary>Unknown while disconnected, so the choice stays open then.</summary>
    bool LaptopHasSpeaker => _session.PeerDevices is not { Speakers.Count: 0 };
    static bool PcHasSpeaker => App.Host.Devices.Current.Speakers.Count > 0;
    public bool CanUseLaptopSpeaker => LaptopHasSpeaker && PcHasSpeaker;
    public bool CanSetVolume => CanUseLaptopSpeaker && S.AudioTarget != AudioTarget.Pc;
    public string AudioNote =>
        !PcHasSpeaker ? "Không tìm thấy loa trên PC này. Windows cần một thiết bị phát tiếng, kể cả khi bạn chỉ nghe ở laptop."
        : !LaptopHasSpeaker ? "Không tìm thấy loa trên laptop."
        : _audio?.Muted == true && S.AudioTarget != AudioTarget.Pc ? "Tiếng trên laptop đang tắt. Bấm phím tắt tiếng hoặc tăng âm lượng để bật lại."
        : "";
    public bool HasAudioNote => AudioNote.Length > 0;

    protected override DeviceLine[] Lines(DeviceSnapshot d, bool own) => own
        ? Lines(d, Connected && S.InputEnabled && _session.LaptopAllowsControl, false)
        : Lines(d, false, Connected && S.AudioTarget != AudioTarget.Pc);
}
