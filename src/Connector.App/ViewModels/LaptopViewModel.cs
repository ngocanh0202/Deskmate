using Connector.Core;
using Connector.Platform.Sessions;

namespace Connector.App.ViewModels;

public sealed class LaptopViewModel(LaptopSession session) : SessionViewModel(session)
{
    public string Addresses => LocalAddresses.Text;
    public bool AllowControl { get => S.AllowControl; set => Settings.Update(s => s with { AllowControl = value }); }

    // The laptop does not know the PC's own choices, so it only lists devices.
    protected override IReadOnlyList<DeviceLine> Lines(DeviceSnapshot d, bool own) => Lines(d, false, false);
}
