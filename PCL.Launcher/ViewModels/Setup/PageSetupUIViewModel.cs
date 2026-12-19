using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using PCL.Core.App;
using PCL.Core.App.Localization;
using PCL.Core.UI.Dialogs;
using PCL.Core.UI.Theme;
using PCL.Core.UI.Theming;
using PCL.Core.ViewModel;

namespace PCL;

/// <summary>界面个性化设置页的视图模型。</summary>
public partial class PageSetupUIViewModel : ViewModelBase
{
    private int _backgroundCount;

    [ObservableProperty] private bool _darkCustomVisible;

    private bool _forceShowFeatureHide;
    private bool _hasBackground;
    private bool _hasMusic;

    [ObservableProperty] private bool _lightCustomVisible;

    private int _musicCount;

    // 页面首次绑定控件时可能自动选中下拉框/分段项，必须先等待 Reload 回填真实配置，
    // 否则会把第一项误写回配置（例如把迁移后的黑白主题改回冰川蓝）。
    private bool _reloading = true;

    private IReadOnlyList<ColorTheme> _themeColorOptions = [];

    [ObservableProperty] public partial bool AnimationsEnabled { get; set; } = true;

    [ObservableProperty] public partial int AnimationSpeed { get; set; } = 100;

    [ObservableProperty]
    public partial int BackgroundBlur { get; set; } =
        Config.Preference.Background.WallpaperBlurRadius;

    [ObservableProperty] public partial bool BackgroundBlurVisible { get; set; }

    [ObservableProperty] public partial bool BackgroundClearEnabled { get; set; } = true;

    [ObservableProperty] public partial bool BackgroundClearVisible { get; set; }

    [ObservableProperty]
    public partial int BackgroundOpacity { get; set; } =
        Config.Preference.Background.WallpaperOpacity;

    [ObservableProperty] public partial bool BackgroundOpacityVisible { get; set; }

    [ObservableProperty] public partial int BackgroundSuitSelectedIndex { get; set; }

    [ObservableProperty] public partial bool BackgroundSuitVisible { get; set; }

    [ObservableProperty]
    public partial int BlurRadius { get; set; } = Config.Preference.Blur.Radius;

    [ObservableProperty] public partial int CornerRadius { get; set; } = 16;

    [ObservableProperty] public partial string CustomNetText { get; set; } = string.Empty;

    [ObservableProperty] public partial int CustomPresetSelectedIndex { get; set; } = -1;

    [ObservableProperty] public partial int DarkColorSelectedIndex { get; set; } = -1;

    [ObservableProperty] public partial Color DarkCustomColor { get; set; } = Colors.DodgerBlue;

    [ObservableProperty] public partial int DarkHueSpread { get; set; }

    [ObservableProperty] public partial ThemePalette DarkPalette { get; set; } = ThemePalette.Empty;

    [ObservableProperty] public partial int DensitySelectedIndex { get; set; } = 1;

    [ObservableProperty] public partial bool FeatureHideVisible { get; set; } = true;

    [ObservableProperty] public partial int FontScale { get; set; } = 100;

    [ObservableProperty] public partial int FontScaleSelectedIndex { get; set; } = 2;

    [ObservableProperty] public partial bool LauncherHideVisible { get; set; }

    [ObservableProperty]
    public partial int LauncherOpacity { get; set; } = Config.Preference.Theme.WindowOpacity;

    [ObservableProperty] public partial int LayoutSelectedIndex { get; set; }

    [ObservableProperty] public partial int LightColorSelectedIndex { get; set; } = -1;

    [ObservableProperty] public partial Color LightCustomColor { get; set; } = Colors.DodgerBlue;

    [ObservableProperty] public partial int LightHueSpread { get; set; }

    [ObservableProperty]
    public partial ThemePalette LightPalette { get; set; } = ThemePalette.Empty;

    [ObservableProperty] public partial string LogoText { get; set; } = string.Empty;

    [ObservableProperty] public partial bool MusicClearEnabled { get; set; } = true;

    [ObservableProperty] public partial bool MusicClearVisible { get; set; }

    [ObservableProperty] public partial bool MusicDetailVisible { get; set; }

    [ObservableProperty]
    public partial int MusicVolume { get; set; } = Config.Preference.Music.Volume;

    [ObservableProperty] public partial bool MusicVolumeVisible { get; set; }

    [ObservableProperty] public partial bool ShowDarkMode { get; set; }

    [ObservableProperty] public partial bool ShowLightMode { get; set; } = true;

    [ObservableProperty] public partial int ShadowStrength { get; set; } = 100;

    [ObservableProperty] public partial bool SidebarExpanded { get; set; } = true;

    [ObservableProperty] public partial int SidebarWidth { get; set; } = 200;

    [ObservableProperty] public partial int SurfaceOpacity { get; set; } = 100;

    public string BackgroundTitle =>
        _hasBackground
            ? Lang.Text("Setup.Ui.Background.TitleWithCount", _backgroundCount)
            : Lang.Text("Setup.Ui.Background.TitleDefault");

    public string FeatureHideTitle =>
        _forceShowFeatureHide
            ? Lang.Text("Setup.Ui.FeatureHide.TitleTemporarilyDisabled")
            : Lang.Text("Setup.Ui.FeatureHide.Title");

    public string MusicTitle =>
        _hasMusic
            ? Lang.Text("Setup.Ui.Music.TitleWithCount", _musicCount)
            : Lang.Text("Setup.Ui.Music.Title");

    partial void OnLightColorSelectedIndexChanged(int value)
    {
        if (_reloading)
            return;
        if (value >= 0)
            Config.Preference.Theme.LightColor = GetThemeAt(value);
        RefreshLightCustomVisibility();
        if (GetThemeAt(value) == ColorTheme.Custom)
            LoadLightCustom();
        RefreshLightPalette();
    }

    partial void OnDarkColorSelectedIndexChanged(int value)
    {
        if (_reloading)
            return;
        if (value >= 0)
            Config.Preference.Theme.DarkColor = GetThemeAt(value);
        RefreshDarkCustomVisibility();
        if (GetThemeAt(value) == ColorTheme.Custom)
            LoadDarkCustom();
        RefreshDarkPalette();
    }

    public void ApplyLightCustomColor(Color value)
    {
        var current = ThemeService.GetCustomColor(false);
        var updated = ThemeCustomColor.FromSrgb(
            value.R,
            value.G,
            value.B,
            ThemeService.ToneProfiles.Light,
            current.HueSpread,
            current.Hue);
        ThemeService.SetCustomColor(false, updated);
        RefreshLightPalette();
    }

    public void ApplyDarkCustomColor(Color value)
    {
        var current = ThemeService.GetCustomColor(true);
        var updated = ThemeCustomColor.FromSrgb(
            value.R,
            value.G,
            value.B,
            ThemeService.ToneProfiles.Dark,
            current.HueSpread,
            current.Hue);
        ThemeService.SetCustomColor(true, updated);
        RefreshDarkPalette();
    }

    public void ApplyLightHueSpread(int value)
    {
        var updated = (ThemeService.GetCustomColor(false) with
        {
            HueSpread = Math.Clamp(value, -90, 90)
        }).Normalize();
        ThemeService.SetCustomColor(false, updated);
        LightHueSpread = updated.HueSpread;
    }

    public void ApplyDarkHueSpread(int value)
    {
        var updated = (ThemeService.GetCustomColor(true) with
        {
            HueSpread = Math.Clamp(value, -90, 90)
        }).Normalize();
        ThemeService.SetCustomColor(true, updated);
        DarkHueSpread = updated.HueSpread;
    }

    partial void OnBackgroundSuitSelectedIndexChanged(int value)
    {
        if (!_reloading && value >= 0)
            Config.Preference.Background.WallpaperSuitMode = value;
    }

    partial void OnCustomPresetSelectedIndexChanged(int value)
    {
        if (!_reloading && value >= 0)
            Config.Preference.Homepage.SelectedPreset = value;
    }

    partial void OnLogoTextChanged(string value)
    {
        if (!_reloading)
            Config.Preference.WindowTitleCustomText = value ?? string.Empty;
    }

    partial void OnLauncherOpacityChanged(int value)
    {
        if (!_reloading) Config.Preference.Theme.WindowOpacity = value;
    }

    partial void OnBackgroundOpacityChanged(int value)
    {
        if (!_reloading) Config.Preference.Background.WallpaperOpacity = value;
    }

    partial void OnBackgroundBlurChanged(int value)
    {
        if (!_reloading) Config.Preference.Background.WallpaperBlurRadius = value;
    }

    partial void OnBlurRadiusChanged(int value)
    {
        if (!_reloading) Config.Preference.Blur.Radius = value;
    }

    partial void OnMusicVolumeChanged(int value)
    {
        if (!_reloading) Config.Preference.Music.Volume = value;
    }

    partial void OnAnimationsEnabledChanged(bool value)
    {
        if (!_reloading) Config.Preference.Appearance.AnimationsEnabled = value;
    }

    partial void OnAnimationSpeedChanged(int value)
    {
        if (_reloading) return;
        var clamped = Math.Clamp(value, 50, 150);
        Config.Preference.Appearance.AnimationSpeed = clamped;
        if (clamped != value) AnimationSpeed = clamped;
    }

    partial void OnCornerRadiusChanged(int value)
    {
        if (_reloading) return;
        var clamped = Math.Clamp(value, 0, 28);
        Config.Preference.Appearance.CornerRadius = clamped;
        if (clamped != value) CornerRadius = clamped;
    }

    partial void OnDensitySelectedIndexChanged(int value)
    {
        if (_reloading) return;
        Config.Preference.Appearance.Density = Math.Clamp(value, 0, 2) switch
        {
            0 => InterfaceDensity.Compact,
            2 => InterfaceDensity.Spacious,
            _ => InterfaceDensity.Comfortable
        };
    }

    partial void OnFontScaleChanged(int value)
    {
        if (_reloading) return;
        var clamped = Math.Clamp(value, 80, 130);
        Config.Preference.Appearance.FontScale = clamped;
        if (clamped != value) FontScale = clamped;
        var presetIndex = FontScaleToPresetIndex(clamped);
        if (FontScaleSelectedIndex == presetIndex) return;
        _reloading = true;
        try
        {
            FontScaleSelectedIndex = presetIndex;
        }
        finally
        {
            _reloading = false;
        }
    }

    partial void OnFontScaleSelectedIndexChanged(int value)
    {
        if (_reloading || (uint)value >= 6U) return;
        var target = 80 + value * 10;
        if (FontScale != target) FontScale = target;
    }

    partial void OnLayoutSelectedIndexChanged(int value)
    {
        if (!_reloading)
            Config.Preference.Appearance.LayoutMode = value == 1
                ? AppLayoutMode.Sidebar
                : AppLayoutMode.TopNavigation;
    }

    partial void OnShadowStrengthChanged(int value)
    {
        if (_reloading) return;
        var clamped = Math.Clamp(value, 0, 200);
        Config.Preference.Appearance.ShadowStrength = clamped;
        if (clamped != value) ShadowStrength = clamped;
    }

    partial void OnSidebarExpandedChanged(bool value)
    {
        if (_reloading) return;
        var appearance = Config.Preference.Appearance;
        if (value)
        {
            // 展开时恢复展开模式自己保存的 180–260px 宽度，不读取或覆盖收起模式宽度。
            var width = (int)Math.Clamp(
                appearance.SidebarExpandedWidth,
                SidebarLayoutMetrics.ExpandedMinWidth,
                SidebarLayoutMetrics.ExpandedMaxWidth);
            appearance.SidebarExpandedWidth = width;
            appearance.SidebarWidth = width;
            appearance.SidebarExpanded = true;
            SetSidebarLayoutMirror(width, true);
            return;
        }

        if (SidebarWidth is >= (int)SidebarLayoutMetrics.ExpandedMinWidth
            and <= (int)SidebarLayoutMetrics.ExpandedMaxWidth)
            appearance.SidebarExpandedWidth = SidebarWidth;
        var expandedWidth = (int)Math.Clamp(
            appearance.SidebarExpandedWidth,
            SidebarLayoutMetrics.ExpandedMinWidth,
            SidebarLayoutMetrics.ExpandedMaxWidth);
        appearance.SidebarExpandedWidth = expandedWidth;
        var collapsedWidth = (int)Math.Clamp(
            appearance.SidebarCollapsedWidth,
            SidebarLayoutMetrics.CollapsedMinWidth,
            SidebarLayoutMetrics.CollapsedMaxWidth);
        appearance.SidebarCollapsedWidth = collapsedWidth;
        appearance.SidebarExpanded = false;
        appearance.SidebarWidth = collapsedWidth;
        // 滑杆用于调节展开宽度，收起禁用时仍显示展开宽度，不再被收起栏的 32–64px 拉出范围。
        SetSidebarLayoutMirror(expandedWidth, false);
    }

    partial void OnSidebarWidthChanged(int value)
    {
        if (_reloading) return;
        var clamped = (int)Math.Clamp(
            value,
            SidebarLayoutMetrics.ExpandedMinWidth,
            SidebarLayoutMetrics.ExpandedMaxWidth);
        if (clamped != value)
        {
            SidebarWidth = clamped;
            return;
        }

        if (!SidebarExpanded) return;
        var appearance = Config.Preference.Appearance;
        appearance.SidebarWidth = clamped;
        appearance.SidebarExpandedWidth = clamped;
        appearance.SidebarExpanded = true;
    }

    /// <summary>只更新设置页控件镜像，不再反向写入配置，避免宽度与展开状态互相递归。</summary>
    private void SetSidebarLayoutMirror(int width, bool expanded)
    {
        var wasReloading = _reloading;
        _reloading = true;
        try
        {
            SidebarWidth = width;
            SidebarExpanded = expanded;
        }
        finally
        {
            _reloading = wasReloading;
        }
    }

    partial void OnSurfaceOpacityChanged(int value)
    {
        if (_reloading) return;
        var clamped = Math.Clamp(value, 50, 100);
        Config.Preference.Appearance.SurfaceOpacity = clamped;
        if (clamped != value) SurfaceOpacity = clamped;
    }

    /// <summary>同步可能由侧边栏按钮或全局重置改变的布局设置，不回写配置。</summary>
    public void SyncLayoutSettings()
    {
        var wasReloading = _reloading;
        _reloading = true;
        try
        {
            var appearance = Config.Preference.Appearance;
            LayoutSelectedIndex = appearance.LayoutMode == AppLayoutMode.Sidebar ? 1 : 0;
            var expanded = appearance.SidebarExpanded;
            SidebarExpanded = expanded;
            SidebarWidth = (int)Math.Clamp(
                appearance.SidebarExpandedWidth,
                SidebarLayoutMetrics.ExpandedMinWidth,
                SidebarLayoutMetrics.ExpandedMaxWidth);
        }
        finally
        {
            _reloading = wasReloading;
        }
    }

    public void Reload(IReadOnlyList<ColorTheme>? themeColorOptions = null)
    {
        _reloading = true;
        try
        {
            if (themeColorOptions is not null)
                _themeColorOptions = themeColorOptions;

            var appearance = Config.Preference.Appearance;
            LayoutSelectedIndex = appearance.LayoutMode == AppLayoutMode.Sidebar ? 1 : 0;
            var expanded = appearance.SidebarExpanded;
            SidebarWidth = (int)Math.Clamp(
                appearance.SidebarExpandedWidth,
                SidebarLayoutMetrics.ExpandedMinWidth,
                SidebarLayoutMetrics.ExpandedMaxWidth);
            SidebarExpanded = expanded;
            CornerRadius = Math.Clamp(appearance.CornerRadius, 0, 28);
            SurfaceOpacity = Math.Clamp(appearance.SurfaceOpacity, 50, 100);
            ShadowStrength = Math.Clamp(appearance.ShadowStrength, 0, 200);
            AnimationsEnabled = appearance.AnimationsEnabled;
            AnimationSpeed = Math.Clamp(appearance.AnimationSpeed, 50, 150);
            DensitySelectedIndex = appearance.Density switch
            {
                InterfaceDensity.Compact => 0,
                InterfaceDensity.Spacious => 2,
                _ => 1
            };
            FontScale = Math.Clamp(appearance.FontScale, 80, 130);
            FontScaleSelectedIndex = FontScaleToPresetIndex(FontScale);

            var theme = Config.Preference.Theme;
            LauncherOpacity = theme.WindowOpacity;
            LightColorSelectedIndex = FindThemeIndex(theme.LightColor);
            DarkColorSelectedIndex = FindThemeIndex(theme.DarkColor);
            LoadLightCustom();
            LoadDarkCustom();
            BlurRadius = Config.Preference.Blur.Radius;

            BackgroundOpacity = Config.Preference.Background.WallpaperOpacity;
            BackgroundBlur = Config.Preference.Background.WallpaperBlurRadius;
            BackgroundSuitSelectedIndex = Math.Clamp(
                Config.Preference.Background.WallpaperSuitMode,
                0,
                8);
            LogoText = Config.Preference.WindowTitleCustomText;
            CustomNetText = Config.Preference.Homepage.CustomUrl;
            CustomPresetSelectedIndex = Math.Clamp(
                Config.Preference.Homepage.SelectedPreset,
                0,
                15);

            MusicVolume = Config.Preference.Music.Volume;
        }
        finally
        {
            _reloading = false;
        }

        RefreshLightCustomVisibility();
        RefreshDarkCustomVisibility();
        RefreshLightPalette();
        RefreshDarkPalette();
        RefreshVisibleMode();
    }

    private ColorTheme GetThemeAt(int index)
    {
        if ((uint)index < (uint)_themeColorOptions.Count)
            return _themeColorOptions[index];
        return ColorTheme.Windows;
    }

    private static int FontScaleToPresetIndex(int value)
    {
        return Math.Clamp((int)Math.Round((value - 80) / 10d, MidpointRounding.AwayFromZero), 0, 5);
    }

    private int FindThemeIndex(ColorTheme theme)
    {
        for (var i = 0; i < _themeColorOptions.Count; i++)
            if (_themeColorOptions[i] == theme)
                return i;
        for (var i = 0; i < _themeColorOptions.Count; i++)
            if (_themeColorOptions[i] == ColorTheme.Windows)
                return i;
        return 0;
    }

    private void RefreshLightCustomVisibility()
    {
        LightCustomVisible = ThemeService.SupportsCustomThemes
            && GetThemeAt(LightColorSelectedIndex) == ColorTheme.Custom;
    }

    private void RefreshDarkCustomVisibility()
    {
        DarkCustomVisible = ThemeService.SupportsCustomThemes
            && GetThemeAt(DarkColorSelectedIndex) == ColorTheme.Custom;
    }

    private void LoadLightCustom()
    {
        var custom = ThemeService.GetCustomColor(false);
        LightHueSpread = custom.HueSpread;
        LightCustomColor = custom
            .ToReferenceColor(ThemeService.ToneProfiles.Light)
            .ToAvaloniaColor();
    }

    private void LoadDarkCustom()
    {
        var custom = ThemeService.GetCustomColor(true);
        DarkHueSpread = custom.HueSpread;
        DarkCustomColor = custom
            .ToReferenceColor(ThemeService.ToneProfiles.Dark)
            .ToAvaloniaColor();
    }

    private void RefreshLightPalette()
    {
        LightPalette = ThemePaletteBuilder.Build(false, GetThemeAt(LightColorSelectedIndex));
    }

    private void RefreshDarkPalette()
    {
        DarkPalette = ThemePaletteBuilder.Build(true, GetThemeAt(DarkColorSelectedIndex));
    }

    public void RefreshVisibleMode()
    {
        var mode = Config.Preference.Theme.ColorMode;
        var dark = mode switch
        {
            ColorMode.Dark => true,
            ColorMode.System => ThemeService.SystemIsDarkMode,
            _ => false
        };

        if (dark)
        {
            ShowLightMode = false;
            ShowDarkMode = true;
        }
        else
        {
            ShowDarkMode = false;
            ShowLightMode = true;
        }
    }

    public void ShowLauncherHint()
    {
        LauncherHideVisible = OperatingSystem.IsWindows();
    }

    public void ApplyBackgroundState(bool show, int count)
    {
        BackgroundOpacityVisible = show;
        BackgroundBlurVisible = show;
        BackgroundSuitVisible = show;
        BackgroundClearVisible = show;
        _hasBackground = show;
        _backgroundCount = count;
        OnPropertyChanged(nameof(BackgroundTitle));
    }

    public void ApplyMusicState(bool hasMusic, int count)
    {
        MusicVolumeVisible = hasMusic;
        MusicDetailVisible = hasMusic;
        MusicClearVisible = hasMusic;
        _hasMusic = hasMusic;
        _musicCount = count;
        OnPropertyChanged(nameof(MusicTitle));
    }

    public void ApplyFeatureHideState(bool forceShow, bool functionHidden)
    {
        _forceShowFeatureHide = forceShow;
        FeatureHideVisible = forceShow || !functionHidden;
        OnPropertyChanged(nameof(FeatureHideTitle));
    }

    public async Task<bool> ConfirmBackgroundClearAsync()
    {
        return (await Dialog.ShowAsync(
            new TextDialogRequest
            {
                Title = Lang.Text("Common.Dialog.Warning"),
                Content = Lang.Text("Setup.Ui.Background.Clear.Confirm.Message"),
                Buttons = DialogButtons.OkCancel,
                IsWarn = true
            })).IsConfirmed;
    }

    public async Task<bool> ConfirmMusicClearAsync()
    {
        return (await Dialog.ShowAsync(
            new TextDialogRequest
            {
                Title = Lang.Text("Common.Dialog.Warning"),
                Content = Lang.Text("Setup.Ui.Music.Clear.Confirm.Message"),
                Buttons = DialogButtons.OkCancel,
                IsWarn = true
            })).IsConfirmed;
    }

    /// <summary>统计目录中的背景图片数量；只统计图片扩展名。</summary>
    public static int CountContentFiles(string directory)
    {
        if (!Directory.Exists(directory)) return 0;
        try
        {
            string[] extensions = [".png", ".jpg", ".jpeg", ".bmp", ".gif"];
            return Directory
                .EnumerateFiles(directory)
                .Count(file => extensions.Contains(
                    Path.GetExtension(file),
                    StringComparer.OrdinalIgnoreCase));
        }
        catch (Exception)
        {
            return 0;
        }
    }

    public static object FormatMusicVolumeHint(object value)
    {
        return Lang.Number(Math.Ceiling(Convert.ToDouble(value) * 0.1d) / 100d, "P0");
    }

    public static object FormatLauncherOpacityHint(object value)
    {
        return Lang.Number(Math.Round(40 + Convert.ToDouble(value) * 0.1d) / 100d, "P0");
    }

    public static object FormatBackgroundOpacityHint(object value)
    {
        return Lang.Number(Math.Round(Convert.ToDouble(value) * 0.1d) / 100d, "P0");
    }

    public static object FormatPixelHint(object value)
    {
        return Lang.Text("Setup.Ui.Slider.Pixel", Lang.Number(Convert.ToDouble(value), "N0"));
    }

    public static object FormatPercentHint(object value)
    {
        return Lang.Number(Math.Round(Convert.ToDouble(value)), "N0") + "%";
    }

    public static object FormatSidebarWidthHint(object value)
    {
        return Lang.Number(Math.Round(Convert.ToDouble(value)), "N0") + " px";
    }
}
