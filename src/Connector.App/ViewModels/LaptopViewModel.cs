using Connector.Platform.Sessions;

namespace Connector.App.ViewModels;

public sealed class LaptopViewModel(LaptopSession session) : SessionViewModel(session)
{
    public string Addresses => LocalAddresses.Text;
    public bool AllowControl { get => S.AllowControl; set => Settings.Update(s => s with { AllowControl = value }); }
}
