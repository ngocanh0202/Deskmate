using Connector.Core;
using Connector.Platform.Sessions;

namespace Connector.App.ViewModels;

public sealed class PcViewModel(PcSession session) : SessionViewModel(session)
{
    public bool IsPaused => session.State == LinkState.Disconnected;
    public string LinkButton => IsPaused ? "Kết nối" : "Ngắt";
    public void ToggleLink() { if (IsPaused) session.Start(); else session.Pause(); }

    public bool InputEnabled { get => S.InputEnabled; set => Settings.Update(s => s with { InputEnabled = value }); }
    // RadioButtons reports -1 while it loads.
    public int SideIndex { get => (int)S.LaptopSide; set { if (value >= 0) Settings.Update(s => s with { LaptopSide = (Side)value }); } }
    public int AudioIndex { get => (int)S.AudioTarget; set { if (value >= 0) Settings.Update(s => s with { AudioTarget = (AudioTarget)value }); } }
    public double Volume { get => S.LaptopVolume; set => Settings.Update(s => s with { LaptopVolume = (int)value }); }
    public string VolumeText => $"{S.LaptopVolume}%";

    protected override IReadOnlyList<DeviceLine> Lines(DeviceSnapshot d, bool own) => own
        ? Lines(d, Connected && S.InputEnabled, false)
        : Lines(d, false, Connected && S.AudioTarget != AudioTarget.Pc);
}
