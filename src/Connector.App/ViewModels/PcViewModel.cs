using Connector.Core;
using Connector.Platform.Input;
using Connector.Platform.Sessions;

namespace Connector.App.ViewModels;

public sealed class PcViewModel : SessionViewModel
{
    readonly PcSession _session;
    readonly PcInput? _input = App.Host.Input;

    public PcViewModel(PcSession s) : base(s)
    {
        _session = s;
        if (_input is not null) _input.Changed += Refresh;
    }

    public override void Dispose()
    {
        if (_input is not null) _input.Changed -= Refresh;
        base.Dispose();
    }

    public string InputNote =>
        _input?.Locked == true ? "Đang khóa việc chuyển máy. Bấm Ctrl+Alt+F11 để mở khóa."
        : Connected && !_session.LaptopAllowsControl ? "Máy phụ đang tắt quyền điều khiển. Hãy bật lại trong Deskmate trên máy đó."
        : "";
    public bool HasInputNote => InputNote.Length > 0;

    public bool IsPaused => _session.State == LinkState.Disconnected;
    public string LinkButton => IsPaused ? "Kết nối" : "Ngắt";
    public void ToggleLink() { if (IsPaused) _session.Start(); else _session.Pause(); }

    public bool InputEnabled { get => S.InputEnabled; set => Settings.Update(s => s with { InputEnabled = value }); }
    // RadioButtons reports -1 while it loads.
    public int SideIndex { get => (int)S.LaptopSide; set { if (value >= 0) Settings.Update(s => s with { LaptopSide = (Side)value }); } }

    protected override bool SharesOwnInput => Connected && S.InputEnabled && _session.LaptopAllowsControl;
}
