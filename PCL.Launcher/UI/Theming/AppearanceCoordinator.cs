using Avalonia;
using Avalonia.Media;
using Avalonia.Threading;
using PCL.Core.App;
using PCL.Core.App.Configuration;
using PCL.Core.App.IoC;
using PCL.Core.Logging;
using PCL.Core.UI.Theme;
using PCL.Core.UI.Theming;

namespace PCL.UI.Theming;

/// <summary>
///     把持久化的外观设置集中翻译成 Material 3 语义令牌（画刷、圆角、字体与间距）。
///     页面和控件只消费 <c>Material*</c> 动态资源，避免在业务页面中散落颜色或尺寸魔法数。
/// </summary>
public static class AppearanceCoordinator
{
    private const int DefaultSidebarWidth = 248;

    private static bool _configObserversRegistered;
    private static bool _installed;

    /// <summary>令牌或布局相关外观配置发生变化后触发；控件可据此恢复动态解析的颜色。</summary>
    public static event Action? Changed;

    public static void Install()
    {
        if (_installed) return;
        _installed = true;

        ThemeService.ColorModeChanged += (_, _) => ApplyAppearance();
        ThemeService.ColorThemeChanged += _ => ApplyAppearance();

        if (!ConfigService.IsInitialized) return;
        RegisterConfigObservers();
        if (Lifecycle.CurrentState >= LifecycleState.WindowCreating)
            ApplyAppearance();
    }

    private static void RegisterConfigObservers()
    {
        if (_configObserversRegistered || !ConfigService.IsInitialized) return;
        _configObserversRegistered = true;
        var appearance = Config.Preference.Appearance;
        Register(appearance.LayoutModeConfig);
        Register(appearance.SidebarExpandedConfig);
        Register(appearance.SidebarWidthConfig);
        Register(appearance.CornerRadiusConfig);
        Register(appearance.SurfaceOpacityConfig);
        Register(appearance.ShadowStrengthConfig);
        Register(appearance.AnimationsEnabledConfig);
        Register(appearance.AnimationSpeedConfig);
        Register(appearance.DensityConfig);
        Register(appearance.FontScaleConfig);
    }

    /// <summary>立即把当前配置写入应用资源。可在窗口构造阶段主动调用以初始化令牌。</summary>
    public static void ApplyAppearance()
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(ApplyAppearance);
            return;
        }

        if (Application.Current is not { } application || !ConfigService.IsInitialized) return;

        try
        {
            RegisterConfigObservers();
            ApplyCore(application);
            Changed?.Invoke();
        }
        catch (Exception ex)
        {
            LogWrapper.Warn(ex, "UI", "应用 Material 外观令牌失败，已保留现有资源");
        }
    }

    /// <summary>只恢复布局相关默认值，保留用户已经选好的主题与其它外观偏好。</summary>
    public static void ResetLayoutDefaults()
    {
        var appearance = Config.Preference.Appearance;
        appearance.LayoutMode = AppLayoutMode.TopNavigation;
        appearance.SidebarExpanded = true;
        appearance.SidebarWidth = DefaultSidebarWidth;
    }

    private static void Register<TValue>(ConfigItem<TValue> item)
    {
        item.Observe(new ConfigObserver(ConfigEvent.Update, _ => ApplyAppearance()));
    }

    private static void ApplyCore(Application application)
    {
        var appearance = Config.Preference.Appearance;
        var isDark = ThemeService.IsDarkMode;
        var tone = ThemeService.CurrentTone;
        var args = ThemeService.GetCurrentThemeArgs();
        var hue = args.Hue;
        var palette = ThemeService
            .CalculateColorResources(tone, args)
            .ToDictionary(resource => resource.Suffix, StringComparer.Ordinal);

        var primary = palette["3"].ToAvaloniaColor();
        var primaryHover = Blend(primary, isDark ? Colors.White : Colors.Black, 0.1d);
        var onPrimary = ContrastColor(primary);
        var primaryContainer = Tonal(isDark ? 0.32d : 0.89d, Math.Min(0.085d, tone.C5 * 1.35d), hue);
        var onPrimaryContainer = Tonal(isDark ? 0.93d : 0.2d, tone.C1 * 0.6d, hue);
        var secondaryContainer = Tonal(isDark ? 0.29d : 0.9d, Math.Min(0.05d, tone.C7 * 1.5d), hue);
        var secondaryContainerHover = Blend(secondaryContainer, primary, 0.07d);
        var onSecondaryContainer = Tonal(isDark ? 0.93d : 0.19d, tone.C1 * 0.7d, hue);
        var surface = Tonal(isDark ? 0.145d : 0.985d, isDark ? 0.025d : 0.018d, hue);
        var surfaceContainerLow = Tonal(isDark ? 0.19d : 0.96d, isDark ? 0.03d : 0.025d, hue);
        var surfaceContainer = Tonal(isDark ? 0.22d : 0.94d, isDark ? 0.032d : 0.03d, hue);
        var surfaceContainerHigh = Tonal(isDark ? 0.26d : 0.91d, isDark ? 0.036d : 0.035d, hue);
        var surfaceContainerHighest = Tonal(isDark ? 0.31d : 0.88d, isDark ? 0.04d : 0.04d, hue);
        var onSurface = Tonal(isDark ? 0.92d : 0.19d, 0.014d, hue);
        var onSurfaceVariant = Tonal(isDark ? 0.77d : 0.43d, 0.026d, hue);
        var outline = Tonal(isDark ? 0.59d : 0.56d, 0.032d, hue);
        var outlineVariant = Tonal(isDark ? 0.38d : 0.82d, 0.02d, hue);
        var error = isDark ? Color.Parse("#FFB4AB") : Color.Parse("#BA1A1A");
        var errorContainer = isDark ? Color.Parse("#93000A") : Color.Parse("#FFDAD6");
        var onErrorContainer = isDark ? Color.Parse("#FFDAD6") : Color.Parse("#410002");

        var opacity = Math.Clamp(appearance.SurfaceOpacity, 40, 100) / 100d;
        var surfaceAlpha = (byte)Math.Round(255d * opacity);
        var cardRadius = new CornerRadius(Math.Clamp(appearance.CornerRadius, 0, 28));
        var controlRadius = new CornerRadius(Math.Clamp(appearance.CornerRadius * 0.75d, 4d, 18d));
        var smallRadius = new CornerRadius(Math.Clamp(appearance.CornerRadius * 0.5d, 2d, 12d));
        var dialogRadius = new CornerRadius(Math.Clamp(appearance.CornerRadius + 4d, 8d, 32d));
        var shadowFactor = Math.Clamp(appearance.ShadowStrength, 0, 200) / 100d;
        var shadowIdle = 0.07d * shadowFactor;
        var shadowHover = 0.18d * shadowFactor;
        var shadowColor = isDark ? Colors.Black : Color.FromRgb(0x23, 0x20, 0x20);
        var shadowAlpha = (byte)Math.Round(255d * Math.Min(1d, 0.12d * shadowFactor));

        var density = appearance.Density switch
        {
            InterfaceDensity.Compact => 0.88d,
            InterfaceDensity.Spacious => 1.16d,
            _ => 1d
        };
        var fontScale = Math.Clamp(appearance.FontScale, 80, 140) / 100d;

        SetColor(application, "MaterialColorPrimary", primary);
        SetColor(application, "MaterialColorPrimaryHover", primaryHover);
        SetColor(application, "MaterialColorPrimaryContainer", primaryContainer);
        SetColor(application, "MaterialColorOnPrimaryContainer", onPrimaryContainer);
        SetColor(application, "MaterialColorSecondaryContainer", secondaryContainer);
        SetColor(application, "MaterialColorOnSecondaryContainer", onSecondaryContainer);
        SetColor(application, "MaterialColorSurface", surface);
        SetColor(application, "MaterialColorSurfaceContainerLow", surfaceContainerLow);
        SetColor(application, "MaterialColorSurfaceContainer", surfaceContainer);
        SetColor(application, "MaterialColorSurfaceContainerHigh", surfaceContainerHigh);
        SetColor(application, "MaterialColorSurfaceContainerHighest", surfaceContainerHighest);
        SetColor(application, "MaterialColorOnSurface", onSurface);
        SetColor(application, "MaterialColorOnSurfaceVariant", onSurfaceVariant);
        SetColor(application, "MaterialColorOutline", outline);
        SetColor(application, "MaterialColorOutlineVariant", outlineVariant);
        SetColor(application, "MaterialColorError", error);
        SetColor(application, "MaterialColorErrorContainer", errorContainer);

        SetBrush(application, "MaterialBrushPrimary", primary);
        SetBrush(application, "MaterialBrushPrimaryHover", primaryHover);
        SetBrush(application, "MaterialBrushOnPrimary", onPrimary);
        SetBrush(application, "MaterialBrushPrimaryContainer", primaryContainer);
        SetBrush(application, "MaterialBrushOnPrimaryContainer", onPrimaryContainer);
        SetBrush(application, "MaterialBrushSecondaryContainer", secondaryContainer);
        SetBrush(application, "MaterialBrushSecondaryContainerHover", secondaryContainerHover);
        SetBrush(application, "MaterialBrushOnSecondaryContainer", onSecondaryContainer);
        SetBrush(application, "MaterialBrushSurface", WithAlpha(surface, surfaceAlpha));
        SetBrush(application, "MaterialBrushSurfaceContainerLow", WithAlpha(surfaceContainerLow, surfaceAlpha));
        SetBrush(application, "MaterialBrushSurfaceContainer", WithAlpha(surfaceContainer, surfaceAlpha));
        SetBrush(application, "MaterialBrushSurfaceContainerHigh", WithAlpha(surfaceContainerHigh, surfaceAlpha));
        SetBrush(application, "MaterialBrushSurfaceContainerHighest", WithAlpha(surfaceContainerHighest, surfaceAlpha));
        SetBrush(application, "MaterialBrushOnSurface", onSurface);
        SetBrush(application, "MaterialBrushOnSurfaceVariant", onSurfaceVariant);
        SetBrush(application, "MaterialBrushOnSurfaceDisabled", WithAlpha(onSurfaceVariant, 0x66));
        SetBrush(application, "MaterialBrushOutline", outline);
        SetBrush(application, "MaterialBrushOutlineVariant", outlineVariant);
        SetBrush(application, "MaterialBrushHover", WithAlpha(primary, isDark ? (byte)0x24 : (byte)0x1A));
        SetBrush(application, "MaterialBrushError", error);
        SetBrush(application, "MaterialBrushErrorContainer", errorContainer);
        SetBrush(application, "MaterialBrushOnErrorContainer", onErrorContainer);
        SetBrush(application, "MaterialBrushSelection",
            WithAlpha(primary, isDark ? (byte)0x52 : (byte)0x38));
        SetColor(application, "MaterialColorSelection",
            WithAlpha(primary, isDark ? (byte)0x52 : (byte)0x38));

        application.Resources["MaterialCornerCard"] = cardRadius;
        application.Resources["MaterialCornerControl"] = controlRadius;
        application.Resources["MaterialCornerSmall"] = smallRadius;
        application.Resources["MaterialCornerDialog"] = dialogRadius;
        application.Resources["MaterialCornerPill"] = new CornerRadius(1000d);

        application.Resources["MaterialShadowCardIdleOpacity"] = shadowIdle;
        application.Resources["MaterialShadowCardHoverOpacity"] = shadowHover;
        application.Resources["MaterialCardShadow"] = new BoxShadows(
            new BoxShadow
            {
                OffsetX = 0d,
                OffsetY = 1d,
                Blur = 4d,
                Spread = 0d,
                Color = WithAlpha(shadowColor, shadowAlpha)
            });
        application.Resources["MaterialDialogShadow"] = new BoxShadows(
            new BoxShadow
            {
                OffsetX = 0d,
                OffsetY = 8d,
                Blur = 28d,
                Spread = 0d,
                Color = WithAlpha(Colors.Black, (byte)Math.Round(70d * shadowFactor))
            });

        application.Resources["MaterialFontSizeDisplay"] = 24d * fontScale;
        application.Resources["MaterialFontSizeTitle"] = 20d * fontScale;
        application.Resources["MaterialFontSizeHeading"] = 16d * fontScale;
        application.Resources["MaterialFontSizeRow"] = 14d * fontScale;
        application.Resources["MaterialFontSizeBody"] = 13d * fontScale;
        application.Resources["MaterialFontSizeLabel"] = 12d * fontScale;
        application.Resources["MaterialFontSizeDialogTitle"] = 23d * fontScale;
        application.Resources["MaterialFontSizeDialogBody"] = 15d * fontScale;
        application.Resources["MaterialFontSizeDialogLineHeight"] = 20d * fontScale;

        application.Resources["MaterialDensityFactor"] = density;
        application.Resources["MaterialSpacingUnit"] = 8d * density;
        application.Resources["MaterialSidebarItemHeight"] = Math.Round(44d * density);
        application.Resources["MaterialControlHeight"] = Math.Round(36d * density);
        application.Resources["MaterialListItemHeight"] = Math.Round(42d * density);
        application.Resources["MaterialMenuItemHeight"] = Math.Round(30d * density);
        application.Resources["MaterialPageTitleMargin"] =
            new Thickness(0d, 0d, 0d, Math.Round(14d * density));
        application.Resources["MaterialSectionTitleMargin"] =
            new Thickness(Math.Round(13d * density), Math.Round(18d * density), 5d, Math.Round(4d * density));
        application.Resources["MaterialCardHeaderMargin"] =
            new Thickness(Math.Round(20d * density), Math.Round(15d * density), 0d, 0d);
    }

    private static Color Tonal(double lightness, double chroma, double hue)
    {
        return OklabColor.FromLch(Math.Clamp(lightness, 0d, 1d), Math.Max(0d, chroma), hue)
            .ToAvaloniaColor();
    }

    private static Color Blend(Color from, Color to, double amount)
    {
        var factor = Math.Clamp(amount, 0d, 1d);
        return Color.FromArgb(
            from.A,
            (byte)Math.Round(from.R + (to.R - from.R) * factor),
            (byte)Math.Round(from.G + (to.G - from.G) * factor),
            (byte)Math.Round(from.B + (to.B - from.B) * factor));
    }

    private static Color WithAlpha(Color color, byte alpha)
    {
        return Color.FromArgb(alpha, color.R, color.G, color.B);
    }

    private static Color ContrastColor(Color background)
    {
        var dark = Color.FromRgb(0x19, 0x12, 0x14);
        return ContrastRatio(background, Colors.White) >= ContrastRatio(background, dark)
            ? Colors.White
            : dark;
    }

    private static double ContrastRatio(Color first, Color second)
    {
        var firstLuminance = RelativeLuminance(first);
        var secondLuminance = RelativeLuminance(second);
        var lighter = Math.Max(firstLuminance, secondLuminance);
        var darker = Math.Min(firstLuminance, secondLuminance);
        return (lighter + 0.05d) / (darker + 0.05d);
    }

    private static double RelativeLuminance(Color color)
    {
        static double Channel(byte value)
        {
            var normalized = value / 255d;
            return normalized <= 0.04045d
                ? normalized / 12.92d
                : Math.Pow((normalized + 0.055d) / 1.055d, 2.4d);
        }

        return 0.2126d * Channel(color.R)
               + 0.7152d * Channel(color.G)
               + 0.0722d * Channel(color.B);
    }

    private static void SetColor(Application application, string key, Color color)
    {
        application.Resources[key] = color;
    }

    private static void SetBrush(Application application, string key, Color color)
    {
        application.Resources[key] = new SolidColorBrush(color);
    }
}
