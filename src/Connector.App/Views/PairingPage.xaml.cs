using Connector.App.ViewModels;
using Connector.Core;
using Connector.Platform.Net;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace Connector.App.Views;

public sealed partial class PairingPage : Page
{
    public PairingViewModel Vm { get; } = new();
    public PairingPage() => InitializeComponent();
    protected override void OnNavigatedFrom(NavigationEventArgs e) => Vm.Dispose();
    void OnLaptopClick(object s, ItemClickEventArgs e) => _ = Vm.Connect(((FoundLaptop)e.ClickedItem).Address);
    void OnChangeRole(object s, RoutedEventArgs e) => App.Host.SetRole(Role.Unset);
}
