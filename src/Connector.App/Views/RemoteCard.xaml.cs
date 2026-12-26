using Connector.App.ViewModels;
using Microsoft.UI.Xaml.Controls;

namespace Connector.App.Views;

public sealed partial class RemoteCard : UserControl
{
    public RemoteMachineViewModel First { get; } = new(App.Host.Pc!);
    public RemoteMachineViewModel Second { get; } = new(App.Host.Pc2!);

    public RemoteCard()
    {
        InitializeComponent();
        Unloaded += (_, _) => { First.Dispose(); Second.Dispose(); };
    }
}
