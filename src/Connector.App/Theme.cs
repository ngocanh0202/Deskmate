using Connector.Core;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;

namespace Connector.App;

/// <summary>Light or dark, as the user chose. Windows decides unless they did.</summary>
public static class Theme
{
    /// <summary>Applies the choice to a window now and whenever it changes. UI thread only.</summary>
    public static void Follow(Window window)
    {
        void Apply()
        {
            var theme = App.Host.Settings.Current.Theme;
            if (window.Content is FrameworkElement root)
                root.RequestedTheme = theme switch { AppTheme.Light => ElementTheme.Light, AppTheme.Dark => ElementTheme.Dark, _ => ElementTheme.Default };
            // The minimise and close buttons are drawn by Windows and do not see the theme above.
            window.AppWindow.TitleBar.PreferredTheme = theme switch
            {
                AppTheme.Light => TitleBarTheme.Light, AppTheme.Dark => TitleBarTheme.Dark, _ => TitleBarTheme.UseDefaultAppMode,
            };
        }
        bool closed = false;
        void Later() => App.OnUi(() => { if (!closed) Apply(); });
        App.Host.Settings.Changed += Later;
        window.Closed += (_, _) => { closed = true; App.Host.Settings.Changed -= Later; };
        Apply();
    }
}
