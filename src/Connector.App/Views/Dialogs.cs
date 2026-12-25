using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Connector.App.Views;

public static class Dialogs
{
    public static async Task<bool> ConfirmAsync(UIElement owner, string title, string text, string yes) =>
        await new ContentDialog
        {
            XamlRoot = owner.XamlRoot, RequestedTheme = ((FrameworkElement)owner).ActualTheme, Title = title, Content = text,
            PrimaryButtonText = yes, CloseButtonText = "Hủy", DefaultButton = ContentDialogButton.Close,
        }.ShowAsync() == ContentDialogResult.Primary;
}
