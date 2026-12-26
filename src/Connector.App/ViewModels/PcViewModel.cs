using Connector.Core;
using Connector.Platform.Input;
using Connector.Platform.Sessions;

namespace Connector.App.ViewModels;

public sealed class PcViewModel : SessionViewModel
{
    readonly PcSession _session;
    readonly PcSession _second = App.Host.Pc2!;
    readonly PcInput? _input = App.Host.Input;

    public PcViewModel(PcSession s) : base(s)
    {
        _session = s;
        _second.Changed += Refresh;
        if (_input is not null) _input.Changed += Refresh;
    }

    public override void Dispose()
    {
        _second.Changed -= Refresh;
        if (_input is not null) _input.Changed -= Refresh;
        base.Dispose();
    }

    public string InputNote =>
        _input?.Locked == true ? "Đang khóa việc chuyển máy. Bấm Ctrl+Alt+F11 để mở khóa."
        : Refuses(_session) ? RefusesText(_session)
        : Refuses(_second) ? RefusesText(_second)
        : "";
    static bool Refuses(PcSession s) => s is { State: LinkState.Connected, LaptopAllowsControl: false, PeerDevices: not { IsSpeakerOnly: true } };
    static string RefusesText(PcSession s) => $"{s.PeerName} đang tắt quyền điều khiển. Hãy bật lại trong Deskmate trên máy đó.";
    public bool HasInputNote => InputNote.Length > 0;

    public bool HasSecond => S.Peer2 is not null;
    public bool HasNoSecond => !HasSecond;
    public string SecondName => S.Peer2?.Name ?? "";
    public string SecondState => Describe(_second);
    public bool SecondConnected => _second.State == LinkState.Connected;
    public string SecondLinkButton => _second.State == LinkState.Disconnected ? "Kết nối" : "Ngắt";
    public void ToggleSecond() { if (_second.State == LinkState.Disconnected) _second.Start(); else _second.Pause(); }
    public DeviceLine[] SecondDevices => DevicesOf(_second);
    public bool HasSecondDevices => _second.PeerDevices is not null;
    public string FirstLabel => HasSecond ? PeerName : "Máy phụ";
    public string SideHeader => HasSecond ? $"{PeerName} nằm bên nào của máy này?" : "Máy phụ nằm bên nào của máy này?";
    public string ForgetText => HasSecond ? $"Quên {PeerName}" : "Quên máy phụ";
    public string SideNote => $"{SecondName} nằm ở bên còn lại.";
    public void AddSecond() => App.Host.AddSecond(true);

    /// <summary>The first machine's trouble comes first; the second one's shows when the first is fine.</summary>
    protected override LinkState ProblemState => _session.State is LinkState.VersionMismatch or LinkState.Unreachable || !HasSecond ? _session.State : _second.State;

    public bool IsPaused => _session.State == LinkState.Disconnected;
    public string LinkButton => IsPaused ? "Kết nối" : "Ngắt";
    public void ToggleLink() { if (IsPaused) _session.Start(); else _session.Pause(); }

    public bool InputEnabled { get => S.InputEnabled; set => Settings.Update(s => s with { InputEnabled = value }); }
    // RadioButtons reports -1 while it loads.
    public int SideIndex { get => (int)S.LaptopSide; set { if (value >= 0) Settings.Update(s => s with { LaptopSide = (Side)value }); } }

    protected override bool SharesOwnInput => S.InputEnabled && ((Connected && _session.LaptopAllowsControl) || (SecondConnected && _second.LaptopAllowsControl));
}
