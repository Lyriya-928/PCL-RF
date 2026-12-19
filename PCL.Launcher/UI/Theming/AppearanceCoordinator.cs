using Avalonia;
using Avalonia.Media;
using Avalonia.Threading;
using PCL.Core.App;
using PCL.Core.App.Configuration;
using PCL.Core.App.IoC;
using PCL.Core.Logging;
using PCL.Core.UI.Theme;
using PCL.Core.UI.Background;
using PCL.Core.UI.Theming;

namespace PCL.UI.Theming;

/// <summary>
///     把持久化的外观设置集中翻译成 Material 3 语义令牌（画刷、圆角、字体与间距）。
///     页面和控件只消费 <c>Material*</c> 动态资源，避免在业务页面中散落颜色或尺寸魔法数。
/// </summary>
public static class AppearanceCoordinator
{
    private const int CurrentAppearanceDefaultsVersion = 5;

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
            MigrateAppearanceDefaults();
            RegisterConfigObservers();
            ApplyCore(application);
            Changed?.Invoke();
        }
        catch (Exception ex)
        {
            LogWrapper.Warn(ex, "UI", "应用 Material 外观令牌失败，已保留现有资源");
        }
    }

    /// <summary>
    ///     旧版本会把默认的龙猫蓝明确写入共享配置。升级到中性默认配色时只迁移一次，
    ///     后续用户主动选择蓝/其它配色不再被覆盖。版本 2 恢复过被旧实现错误折叠的侧栏。
    ///     版本 5 将旧的单一/固定宽度迁移为两档独立配置：展开 180–260px、收起 32–64px；
    ///     旧 UiSidebarWidth 作为当前生效宽度迁移到对应模式，另一模式缺失时使用各自设计默认值。
    /// </summary>
    private static void MigrateAppearanceDefaults()
    {
        var appearance = Config.Preference.Appearance;
        var version = appearance.AppearanceDefaultsVersion;
        if (version >= CurrentAppearanceDefaultsVersion) return;
        if (version < 1)
        {
            var theme = Config.Preference.Theme;
            if (theme.LightColor == ColorTheme.CatBlue)
                theme.LightColor = ColorTheme.Windows;
            if (theme.DarkColor == ColorTheme.CatBlue)
                theme.DarkColor = ColorTheme.Windows;
        }
        if (version < 5)
        {
            var wasExpanded = version < 3 || appearance.SidebarExpanded;
            var legacyActiveWidth = appearance.SidebarWidth;
            var expandedCandidate = wasExpanded
                ? legacyActiveWidth
                : appearance.SidebarExpandedWidth;
            var collapsedCandidate = wasExpanded
                ? appearance.SidebarCollapsedWidth
                : legacyActiveWidth;
            var expandedWidth = (int)Math.Clamp(
                expandedCandidate,
                SidebarLayoutMetrics.ExpandedMinWidth,
                SidebarLayoutMetrics.ExpandedMaxWidth);
            var collapsedWidth = (int)Math.Clamp(
                collapsedCandidate,
                SidebarLayoutMetrics.CollapsedMinWidth,
                SidebarLayoutMetrics.CollapsedMaxWidth);
            appearance.SidebarExpandedWidth = expandedWidth;
            appearance.SidebarCollapsedWidth = collapsedWidth;
            appearance.SidebarExpanded = wasExpanded;
            appearance.SidebarWidth = wasExpanded ? expandedWidth : collapsedWidth;
        }
        appearance.AppearanceDefaultsVersion = CurrentAppearanceDefaultsVersion;
    }

    /// <summary>只恢复布局相关默认值，保留用户已经选好的主题与其它外观偏好。</summary>
    public static void ResetLayoutDefaults()
    {
        var appearance = Config.Preference.Appearance;
        appearance.LayoutMode = AppLayoutMode.Sidebar;
        appearance.SidebarExpanded = true;
        appearance.SidebarWidth = (int)SidebarLayoutMetrics.ExpandedDefaultWidth;
        appearance.SidebarExpandedWidth = (int)SidebarLayoutMetrics.ExpandedDefaultWidth;
        appearance.SidebarCollapsedWidth = (int)SidebarLayoutMetrics.CollapsedDefaultWidth;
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

        var neutral = ThemeService.CurrentTheme == ColorTheme.Windows;
        Color primary;
        Color primaryContainer;
        Color onPrimaryContainer;
        Color secondaryContainer;
        Color secondaryContainerHover;
        Color secondaryContainerPressed;
        Color onSecondaryContainer;
        Color surface;
        Color surfaceContainerLow;
        Color surfaceContainer;
        Color surfaceContainerHigh;
        Color surfaceContainerHighest;
        Color onSurface;
        Color onSurfaceVariant;
        Color outline;
        Color outlineVariant;
        if (neutral)
        {
            // 默认雾蓝灰：侧边栏与画布是两级明确的底色，卡片再在画布上抬升一级；主色为低饱和度蓝。
            // 深色侧栏 #1D2026 / 画布 #272C33；浅色侧栏 #DDDDDD / 画布 #ECECED。
            primary = Color.Parse(isDark ? "#85B7DF" : "#3F78A8");
            primaryContainer = Color.Parse(isDark ? "#243E52" : "#DCEAF5");
            onPrimaryContainer = Color.Parse(isDark ? "#D9ECFB" : "#16354B");
            secondaryContainer = Color.Parse(isDark ? "#2D4052" : "#DDE8F0");
            secondaryContainerHover = Color.Parse(isDark ? "#394F63" : "#D0DFEA");
            secondaryContainerPressed = Color.Parse(isDark ? "#415A70" : "#C8D8E4");
            onSecondaryContainer = Color.Parse(isDark ? "#E4F1FC" : "#1B3448");
            surface = Color.Parse(isDark ? "#272C33" : "#ECECED");
            surfaceContainerLow = Color.Parse(isDark ? "#2C333B" : "#E5E7E9");
            surfaceContainer = Color.Parse(isDark ? "#303841" : "#E3E6E9");
            surfaceContainerHigh = Color.Parse(isDark ? "#36414C" : "#F2F3F4");
            surfaceContainerHighest = Color.Parse(isDark ? "#414E5C" : "#FAFAFB");
            onSurface = Color.Parse(isDark ? "#F2F5F8" : "#1B232B");
            onSurfaceVariant = Color.Parse(isDark ? "#BEC9D4" : "#4F5D68");
            outline = Color.Parse(isDark ? "#8C9AA8" : "#75838E");
            outlineVariant = Color.Parse(isDark ? "#465360" : "#C0C8CF");
        }
        else
        {
            primary = palette["3"].ToAvaloniaColor();
            primaryContainer = Tonal(isDark ? 0.32d : 0.89d, Math.Min(0.085d, tone.C5 * 1.35d), hue);
            onPrimaryContainer = Tonal(isDark ? 0.93d : 0.2d, tone.C1 * 0.6d, hue);
            secondaryContainer = Tonal(isDark ? 0.29d : 0.9d, Math.Min(0.05d, tone.C7 * 1.5d), hue);
            secondaryContainerHover = Blend(secondaryContainer, primary, 0.07d);
            secondaryContainerPressed = Blend(secondaryContainer, primary, isDark ? 0.14d : 0.16d);
            onSecondaryContainer = Tonal(isDark ? 0.93d : 0.19d, tone.C1 * 0.7d, hue);
            surface = Tonal(isDark ? 0.145d : 0.985d, isDark ? 0.025d : 0.018d, hue);
            surfaceContainerLow = Tonal(isDark ? 0.19d : 0.96d, isDark ? 0.03d : 0.025d, hue);
            surfaceContainer = Tonal(isDark ? 0.22d : 0.94d, isDark ? 0.032d : 0.03d, hue);
            surfaceContainerHigh = Tonal(isDark ? 0.26d : 0.91d, isDark ? 0.036d : 0.035d, hue);
            surfaceContainerHighest = Tonal(isDark ? 0.31d : 0.88d, isDark ? 0.04d : 0.04d, hue);
            onSurface = Tonal(isDark ? 0.92d : 0.19d, 0.014d, hue);
            onSurfaceVariant = Tonal(isDark ? 0.77d : 0.43d, 0.026d, hue);
            outline = Tonal(isDark ? 0.59d : 0.56d, 0.032d, hue);
            outlineVariant = Tonal(isDark ? 0.38d : 0.82d, 0.02d, hue);
        }

        var onPrimary = ContrastColor(primary);
        for (var step = 0; step < 8 && ContrastRatio(primary, onPrimary) < 4.5d; step++)
            primary = Blend(primary, onPrimary == Colors.White ? Colors.Black : Colors.White, 0.08d);
        var primaryHover = neutral
            ? Blend(primary, isDark ? Colors.White : Colors.Black, isDark ? 0.10d : 0.08d)
            : Blend(primary, isDark ? Colors.White : Colors.Black, 0.1d);
        var error = isDark ? Color.Parse("#FFB4AB") : Color.Parse("#BA1A1A");
        var errorContainer = isDark ? Color.Parse("#93000A") : Color.Parse("#FFDAD6");
        var onErrorContainer = isDark ? Color.Parse("#FFDAD6") : Color.Parse("#410002");
        var sidebarSurface = neutral
            ? Color.Parse(isDark ? "#1D2026" : "#DDDDDD")
            : surfaceContainer;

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
        var fontScale = Math.Clamp(appearance.FontScale, 80, 130) / 100d;

        SetColor(application, "MaterialColorPrimary", primary);
        SetColor(application, "MaterialColorPrimaryHover", primaryHover);
        SetColor(application, "MaterialColorPrimaryContainer", primaryContainer);
        SetColor(application, "MaterialColorOnPrimaryContainer", onPrimaryContainer);
        SetColor(application, "MaterialColorSecondaryContainer", secondaryContainer);
        SetColor(application, "MaterialColorSecondaryContainerPressed", secondaryContainerPressed);
        SetColor(application, "MaterialColorOnSecondaryContainer", onSecondaryContainer);
        SetColor(application, "MaterialColorSurface", surface);
        SetColor(application, "MaterialColorSurfaceContainerLow", surfaceContainerLow);
        SetColor(application, "MaterialColorSurfaceContainer", surfaceContainer);
        SetColor(application, "MaterialColorSurfaceContainerHigh", surfaceContainerHigh);
        SetColor(application, "MaterialColorSurfaceContainerHighest", surfaceContainerHighest);
        SetColor(application, "MaterialColorSidebar", sidebarSurface);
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
        SetBrush(application, "MaterialBrushSecondaryContainerPressed", secondaryContainerPressed);
        SetBrush(application, "MaterialBrushOnSecondaryContainer", onSecondaryContainer);
        SetBrush(application, "MaterialBrushSurface", WithAlpha(surface, surfaceAlpha));
        SetBrush(application, "MaterialBrushSurfaceContainerLow", WithAlpha(surfaceContainerLow, surfaceAlpha));
        SetBrush(application, "MaterialBrushSurfaceContainer", WithAlpha(surfaceContainer, surfaceAlpha));
        SetBrush(application, "MaterialBrushSurfaceContainerHigh", WithAlpha(surfaceContainerHigh, surfaceAlpha));
        SetBrush(application, "MaterialBrushSurfaceContainerHighest", WithAlpha(surfaceContainerHighest, surfaceAlpha));
        // 侧边栏使用不透明的固定底色，不跟随背景图穿透；浅/深默认色分别是 #DDDDDD / #1D2026。
        SetBrush(application, "MaterialBrushSidebar", sidebarSurface);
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

        if (neutral)
        {
            // 旧业务页仍有一部分使用 ColorBrushBackground / Bg1 等旧令牌。默认雾蓝灰主题
            // 也把它们切到同一套蓝灰底色，避免新版页面与旧页面的灰色完全脱节。
            SetBrush(application, "ColorBrushBackground", surface);
            SetBrush(application, "ColorBrushTransparentBackground", WithAlpha(surface, 0xEF));
            SetBrush(application, "ColorBrushBg0", surfaceContainerLow);
            SetBrush(application, "ColorBrushBg1", surfaceContainer);
        }
        // 上面的语义令牌会触发 PanForm 上的动态资源重新求值，覆盖背景层写入的彩色渐变。
        // 所有主题在刷新令牌后都按当前主题重新应用画布，避免切换侧栏、拖动宽度或调字号后炫光消失。
        BackgroundHost.Current?.RefreshColor();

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
        application.Resources["MaterialSidebarItemHeight"] = SidebarLayoutMetrics.NavItemHeight;
        application.Resources["MaterialSidebarIndicatorSize"] = SidebarLayoutMetrics.IndicatorSize;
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
        return RelativeLuminance(background) <= 0.25d ? Colors.White : Colors.Black;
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
