using System.Diagnostics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Connector.App.Views;

/// <summary>The first line of a card: what it is about, and how it is going.</summary>
public sealed partial class CardState : UserControl
{
    public CardState() => InitializeComponent();

    static DependencyProperty Register(string name, Type type, object value) => DependencyProperty.Register(name, type, typeof(CardState), new(value));
    public static readonly DependencyProperty TitleProperty = Register(nameof(Title), typeof(string), "");
    public static readonly DependencyProperty StateProperty = Register(nameof(State), typeof(string), "");
    public static readonly DependencyProperty IsRunningProperty = Register(nameof(IsRunning), typeof(bool), false);
    public static readonly DependencyProperty IsTroubleProperty = Register(nameof(IsTrouble), typeof(bool), false);
    public string Title { get => (string)GetValue(TitleProperty); set => SetValue(TitleProperty, value); }
    public string State { get => (string)GetValue(StateProperty); set => SetValue(StateProperty, value); }
    public bool IsRunning { get => (bool)GetValue(IsRunningProperty); set => SetValue(IsRunningProperty, value); }
    public bool IsTrouble { get => (bool)GetValue(IsTroubleProperty); set => SetValue(IsTroubleProperty, value); }

    /// <summary>Opens a page of Windows' settings, such as "privacy-microphone".</summary>
    internal static void OpenSettings(string page)
    {
        try { Process.Start(new ProcessStartInfo("ms-settings:" + page) { UseShellExecute = true })?.Dispose(); }
        catch (System.ComponentModel.Win32Exception) { } // the text beside the button says where it is
    }
}
