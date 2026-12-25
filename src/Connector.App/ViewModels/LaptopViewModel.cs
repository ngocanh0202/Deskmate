using Connector.Core;
using Connector.Platform.Sessions;

namespace Connector.App.ViewModels;

public sealed class LaptopViewModel : SessionViewModel
{
    readonly Timer _timer;
    public LaptopViewModel(LaptopSession session) : base(session) => _timer = new(_ => Refresh(), null, 2000, 2000);
    public override void Dispose() { _timer.Dispose(); base.Dispose(); }

    static double? Latency => App.Host.LaptopAudio?.LatencyMs;
    public string SoundText => Latency is { } ms ? $"Đang phát tiếng của PC, trễ khoảng {ms:F0} ms." : "Chưa phát tiếng của PC. Chọn loa trong Deskmate trên PC.";

    public string Addresses => LocalAddresses.Text;
    public bool AllowControl { get => S.AllowControl; set => Settings.Update(s => s with { AllowControl = value }); }

    // The laptop does not know the PC's own choices, only that sound is arriving.
    protected override DeviceLine[] Lines(DeviceSnapshot d, bool own) => Lines(d, false, own && Latency is not null);
}
