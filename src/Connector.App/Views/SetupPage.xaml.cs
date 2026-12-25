using Connector.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Connector.App.Views;

public sealed partial class SetupPage : Page
{
    public SetupPage() => InitializeComponent();

    void OnPc(object s, RoutedEventArgs e) => App.Host.SetRole(Role.Pc);
    void OnLaptop(object s, RoutedEventArgs e) => App.Host.SetRole(Role.Laptop);
}
