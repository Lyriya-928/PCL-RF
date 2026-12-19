using Avalonia.Media;
using PCL.Core.App;
using PCL.Core.UI.Theme;

namespace PCL.Core.UI.Theming;

/// <summary>按指定模式与主题生成色阶画刷，不修改全局主题资源。</summary>
public static class ThemePaletteBuilder
{
    private static readonly string[] LadderSuffixes = ["1", "2", "3", "4", "5", "6", "7", "8"];

    public static ThemePalette Build(bool isDarkMode, ColorTheme theme)
    {
        if (theme == ColorTheme.Windows)
        {
            // 雾蓝灰（中性主题）的预览色阶与 AppearanceCoordinator 中的实际令牌保持一致。
            string[] colors = isDarkMode
                ? ["#1D2026", "#272C33", "#85B7DF", "#243E52", "#2D4052", "#8C9AA8", "#BEC9D4", "#F2F5F8"]
                : ["#DDDDDD", "#ECECED", "#3F78A8", "#DCEAF5", "#DDE8F0", "#75838E", "#4F5D68", "#1B232B"];
            return new ThemePalette
            {
                Ladder = [.. colors.Select(color => (IBrush)new SolidColorBrush(Color.Parse(color)))]
            };
        }

        var tone = isDarkMode ? ThemeService.ToneProfiles.Dark : ThemeService.ToneProfiles.Light;
        var args = ThemeService.GetThemeArgs(theme, isDarkMode);
        var resources = ThemeService.CalculateColorResources(tone, args);
        var map = resources.ToDictionary(resource => resource.Suffix, StringComparer.Ordinal);

        return new ThemePalette
        {
            Ladder =
            [
                .. LadderSuffixes.Select(IBrush (suffix) =>
                    new SolidColorBrush(map[suffix].ToAvaloniaColor()))
            ]
        };
    }
}
