using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Connector.App.Views;

/// <summary>One machine in the drawing of <see cref="ArrangeView"/>.</summary>
public sealed partial class MachineBox : UserControl
{
    public MachineBox() => InitializeComponent();

    /// <param name="hasMouse">The mouse is on that machine now.</param>
    public void Show(string name, string help, bool connected, bool hasMouse)
    {
        Label.Text = name;
        ToolTipService.SetToolTip(this, name);
        AutomationProperties.SetName(this, help);
        Lit.Visibility = hasMouse ? Visibility.Visible : Visibility.Collapsed;
        Label.Opacity = connected ? 1 : 0.5;
    }
}
