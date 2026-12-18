using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using PCL.Core.App;
using PCL.Core.UI.Theme;
using PCL.UI.Theming;

namespace PCL.UI.Controls;

internal static class ThemeRefreshWatcher
{
    public static void Watch(Control control, Action refresh)
    {
        var isWatching = false;

        void OnThemeChanged(ColorTheme _)
        {
            refresh();
        }

        void OnAttachedToVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
        {
            if (isWatching) return;
            ThemeService.ColorThemeChanged += OnThemeChanged;
            AppearanceCoordinator.Changed += refresh;
            isWatching = true;
        }

        void OnDetachedFromVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
        {
            if (!isWatching) return;
            ThemeService.ColorThemeChanged -= OnThemeChanged;
            AppearanceCoordinator.Changed -= refresh;
            isWatching = false;
        }

        control.AttachedToVisualTree += OnAttachedToVisualTree;
        control.DetachedFromVisualTree += OnDetachedFromVisualTree;
    }
}
