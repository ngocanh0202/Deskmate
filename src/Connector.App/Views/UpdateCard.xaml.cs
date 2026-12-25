using Connector.App.ViewModels;
using Microsoft.UI.Xaml.Controls;

namespace Connector.App.Views;

public sealed partial class UpdateCard : UserControl
{
    public UpdateViewModel Vm => App.Host.Updates;
    public UpdateCard() => InitializeComponent();
}
