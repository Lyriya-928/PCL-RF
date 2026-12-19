using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using PCL.Core.App;
using PCL.Core.App.Configuration;
using PCL.Core.App.Localization;
using PCL.Core.Logging;
using PCL.Core.Minecraft.Profile;
using PCL.Core.Minecraft.Profile.Models;
using PCL.Core.UI.Animation;
using PCL.Core.UI.Animation.Core;
using PCL.Core.UI.Animation.Easings;
using PCL.Navigation;
using PCL.UI.Theming;
using PCL.Views.Pages.Launch;

namespace PCL.Views.Shell;

/// <summary>
///     Material 3 左侧导航。负责展示玩家档案、提供全局入口、处理展开/收起呈现；所有业务页面仍由
///     <see cref="PageRouter" /> 导航到原有宿主，不在本控件中复制任何页面功能。
/// </summary>
public partial class SidebarNavigation : UserControl
{
    private const string CollapseSpinAnimationKey = "Sidebar Collapse Spin";
    private const double ExpandedAccountHeight = 48d;
    private const double CollapsedAccountHeight = 56d;

    private readonly Control[] _navIcons;
    private readonly TextBlock[] _labels;
    private Bitmap? _avatarBitmap;
    private bool _expanded = true;
    private bool _subscribed;
    private string? _selectedKey;
    private int _profileRevision;
    private bool _resizingSidebar;
    private double _resizeStartWidth;
    private double _resizeStartX;
    private double _navIconSize = SidebarLayoutMetrics.GetCollapsedNavIconSize(
        SidebarLayoutMetrics.CollapsedDefaultWidth);
    private double _navIndicatorSize = SidebarLayoutMetrics.GetCollapsedIndicatorSize(
        SidebarLayoutMetrics.CollapsedDefaultWidth);

    public SidebarNavigation()
    {
        InitializeComponent();
        RenderOptions.SetBitmapInterpolationMode(AvatarImage, BitmapInterpolationMode.None);
        _labels =
        [
            LabVersion,
            LabGameLink,
            LabDownload,
            LabInstances,
            LabInstanceSettings,
            LabSettings,
            LabCollapse
        ];
        _navIcons =
        [
            VersionIcon,
            GameLinkIcon,
            DownloadIcon,
            InstancesIcon,
            InstanceSettingsIcon,
            SettingsIcon,
            CollapseIcon
        ];

        AttachedToVisualTree += (_, _) => Subscribe();
        DetachedFromVisualTree += (_, _) => Unsubscribe();
        SidebarResizeGrip.PointerPressed += SidebarResizeGrip_OnPointerPressed;
        SidebarResizeGrip.PointerMoved += SidebarResizeGrip_OnPointerMoved;
        SidebarResizeGrip.PointerReleased += SidebarResizeGrip_OnPointerReleased;
        SidebarResizeGrip.PointerCaptureLost += (_, _) => FinishSidebarResize();
        SidebarResizeGrip.DoubleTapped += (_, e) => ResetSidebarWidth(e);
    }

    /// <summary>用户请求切换侧边栏展开状态；由主窗口写入并持久化配置。</summary>
    public event Action? ToggleRequested;

    /// <summary>从其它入口（例如皮肤/账户相关兼容接口）打开头像账户菜单。</summary>
    public void OpenAccountMenu()
    {
        AccountMenu.Current?.Open();
    }

    /// <summary>当前实际宽度（DIP）。</summary>
    public double CurrentWidth => Width;

    /// <summary>从持久化配置刷新展开状态、宽度与文字显示。</summary>
    public void RefreshFromConfig()
    {
        if (!ConfigService.IsInitialized) return;
        var appearance = Config.Preference.Appearance;
        if (appearance.SidebarExpanded)
        {
            // 展开模式不另外取一套图标大小：图标与指示格都固定沿用收起栏当前动态算出的结果。
            var compactWidth = Math.Clamp(
                appearance.SidebarCollapsedWidth,
                SidebarLayoutMetrics.CollapsedMinWidth,
                SidebarLayoutMetrics.CollapsedMaxWidth);
            _navIconSize = SidebarLayoutMetrics.GetCollapsedNavIconSize(
                compactWidth);
            _navIndicatorSize = SidebarLayoutMetrics.GetCollapsedIndicatorSize(compactWidth);
            ApplySidebarPresentation(appearance.SidebarExpandedWidth, true);
        }
        else
            ApplySidebarPresentation(appearance.SidebarCollapsedWidth, false);
    }

    /// <summary>
    /// 应用侧边栏当前模式的宽度。展开在 180–260px 内调整，收起的允许范围是 32–64px；
    /// 文字随全局字体缩放的原始字号；导航图标与指示格在两种模式中共用收起栏算出的同一尺寸，
    /// 收起时头像随栏宽连续缩放。
    /// </summary>
    private void ApplySidebarPresentation(double width, bool expanded)
    {
        _expanded = expanded;
        var actualWidth = expanded
            ? Math.Clamp(
                width,
                SidebarLayoutMetrics.ExpandedMinWidth,
                SidebarLayoutMetrics.ExpandedMaxWidth)
            : Math.Clamp(
                width,
                SidebarLayoutMetrics.CollapsedMinWidth,
                SidebarLayoutMetrics.CollapsedMaxWidth);
        Width = actualWidth;
        // 收起与展开状态都保留右缘手柄；各自只在自己模式的宽度范围内调整。
        SidebarResizeGrip.IsVisible = true;

        if (!expanded)
        {
            _navIconSize = SidebarLayoutMetrics.GetCollapsedNavIconSize(actualWidth);
            _navIndicatorSize = SidebarLayoutMetrics.GetCollapsedIndicatorSize(actualWidth);
        }
        var indicatorSize = _navIndicatorSize;
        // 指示格边长由模板的 DynamicResource 读取；本控件的局部值覆盖全局默认值，
        // 使选中、悬停与按下背景跟随同一个图标尺寸，不会在窄栏里被裁成竖条。
        Resources["MaterialSidebarIndicatorSize"] = indicatorSize;
        var navIconSize = _navIconSize;
        foreach (var icon in _navIcons)
        {
            icon.Width = navIconSize;
            icon.Height = navIconSize;
        }

        // 展开时头像固定 36px；收起时随栏宽从 24px 等比变化到 48px。
        var avatarSize = expanded
            ? SidebarLayoutMetrics.ExpandedAvatarSize
            : SidebarLayoutMetrics.GetCollapsedAvatarSize(actualWidth);
        var accountHeight = expanded
            ? ExpandedAccountHeight
            : CollapsedAccountHeight;
        var accountRowFont = ReadFontSize("MaterialFontSizeRow", 14d);
        var accountLabelFont = ReadFontSize("MaterialFontSizeLabel", 12d);
        AvatarView.Width = avatarSize;
        AvatarView.Height = avatarSize;
        AvatarFallback.Width = Math.Round(avatarSize * 0.625d, 1);
        AvatarFallback.Height = AvatarFallback.Width;
        BtnAccount.Height = accountHeight;
        // 收起时账户按钮仍铺满栏宽；头像按按钮实际可用宽度居中，即使比栏宽也向两侧等量裁切。
        // 可用宽度要扣除 SidebarContent 的左右边距和 SidebarSurface 的右描边；展开时位移为 0，紧贴文字列。
        var avatarShift = (TranslateTransform)AvatarView.RenderTransform!;
        var avatarAvailableWidth = actualWidth
            - SidebarContent.Margin.Left
            - SidebarContent.Margin.Right
            - SidebarSurface.BorderThickness.Right;
        avatarShift.X = expanded
            ? 0d
            : (avatarAvailableWidth - avatarSize) / 2d;
        // 分隔线位于账户区真实高度下方，不会压到名字/验证状态上。
        AccountDivider.Margin = new Thickness(6d, accountHeight, 6d, 0d);
        LabPlayerName.FontSize = accountRowFont;
        LabPlayerInfo.FontSize = accountLabelFont;

        foreach (var label in _labels)
        {
            label.IsVisible = _expanded;
        }
        AccountText.IsVisible = _expanded;
        AccountChevron.IsVisible = _expanded;

        BtnAccount.Padding = _expanded ? new Thickness(6d, 0d) : default;
        BtnAccount.HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Stretch;

        foreach (var button in GetItemButtons())
        {
            button.Height = SidebarLayoutMetrics.NavItemHeight;
            // 展开时点击区域是整行；收起时保留 48px 的居中逻辑格，使图标列、指示格和点击区域的中心重合。
            // 不通过 Padding 或 Margin 挪动图标，因此所有状态切换都不会改变位置。
            button.Padding = default;
            button.HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Stretch;
            button.Width = _expanded ? double.NaN : SidebarLayoutMetrics.IndicatorSize;
            button.HorizontalAlignment = _expanded
                ? Avalonia.Layout.HorizontalAlignment.Stretch
                : Avalonia.Layout.HorizontalAlignment.Center;
        }

        CollapseIcon.Icon = _expanded ? "lucide/chevrons-left" : "lucide/chevron-right";
        ToolTip.SetTip(
            BtnCollapse,
            Lang.Text(_expanded ? "Sidebar.Items.Collapse" : "Sidebar.Items.Expand"));
    }

    private double ReadFontSize(string key, double fallback)
    {
        return this.TryFindResource(key, out var value) && value is double size ? size : fallback;
    }

    private void SidebarResizeGrip_OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(SidebarResizeGrip).Properties.IsLeftButtonPressed is false)
            return;
        _resizingSidebar = true;
        _resizeStartX = e.GetPosition(this).X;
        _resizeStartWidth = Width;
        e.Pointer.Capture(SidebarResizeGrip);
        e.Handled = true;
    }

    private void SidebarResizeGrip_OnPointerMoved(object? sender, PointerEventArgs e)
    {
        if (!_resizingSidebar)
            return;
        var rawWidth = _resizeStartWidth + e.GetPosition(this).X - _resizeStartX;
        // 当前模式独立调整，不改变模式、不触发模式切换：实时夹在各自最小/最大宽度之间。
        var minWidth = _expanded
            ? SidebarLayoutMetrics.ExpandedMinWidth
            : SidebarLayoutMetrics.CollapsedMinWidth;
        var maxWidth = _expanded
            ? SidebarLayoutMetrics.ExpandedMaxWidth
            : SidebarLayoutMetrics.CollapsedMaxWidth;
        var target = Math.Clamp(rawWidth, minWidth, maxWidth);
        if (Math.Abs(target - Width) > 0.01d)
            ApplySidebarPresentation(target, _expanded);
        e.Handled = true;
    }

    private void SidebarResizeGrip_OnPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (!_resizingSidebar)
            return;
        FinishSidebarResize();
        e.Pointer.Capture(null);
        e.Handled = true;
    }

    /// <summary>提交当前模式的宽度到自己的配置字段，不覆盖另一种模式已保存的宽度。</summary>
    private void FinishSidebarResize()
    {
        if (!_resizingSidebar) return;
        _resizingSidebar = false;
        var expanded = _expanded;
        var minWidth = expanded
            ? SidebarLayoutMetrics.ExpandedMinWidth
            : SidebarLayoutMetrics.CollapsedMinWidth;
        var maxWidth = expanded
            ? SidebarLayoutMetrics.ExpandedMaxWidth
            : SidebarLayoutMetrics.CollapsedMaxWidth;
        var width = (int)Math.Round(Math.Clamp(Width, minWidth, maxWidth));
        if (ConfigService.IsInitialized)
        {
            var appearance = Config.Preference.Appearance;
            if (appearance.SidebarWidth != width)
                appearance.SidebarWidth = width;
            if (expanded)
            {
                if (appearance.SidebarExpandedWidth != width)
                    appearance.SidebarExpandedWidth = width;
            }
            else if (appearance.SidebarCollapsedWidth != width)
            {
                appearance.SidebarCollapsedWidth = width;
            }
        }
        ApplySidebarPresentation(width, expanded);
    }

    private void ResetSidebarWidth(TappedEventArgs e)
    {
        if (!ConfigService.IsInitialized) return;
        var expanded = _expanded;
        var width = expanded
            ? (int)SidebarLayoutMetrics.ExpandedDefaultWidth
            : (int)SidebarLayoutMetrics.CollapsedDefaultWidth;
        var appearance = Config.Preference.Appearance;
        appearance.SidebarWidth = width;
        if (expanded)
            appearance.SidebarExpandedWidth = width;
        else
            appearance.SidebarCollapsedWidth = width;
        ApplySidebarPresentation(width, expanded);
        e.Handled = true;
    }

    /// <summary>同步当前路由对应的导航高亮。</summary>
    public void UpdateState(PageNavigationState state)
    {
        var page = state.Current.Page;
        var key = page == PageIds.Launch ? "Version"
            : page == PageIds.Download ? "Download"
            : page == PageIds.InstanceSelect ? "Instances"
            : page == PageIds.InstanceSetup || page == PageIds.VersionSaves ? "InstanceSettings"
            : page == PageIds.Tools ? "GameLink"
            : page == PageIds.Setup ? "Settings"
            : state.Tab switch
            {
                MainTab.Launch => "Version",
                MainTab.Download => "Download",
                MainTab.Tools => "GameLink",
                MainTab.Setup => "Settings",
                _ => page == PageIds.TaskManager || page == PageIds.GameLog ? "Version" : null
            };
        SetSelected(key);
    }

    private IEnumerable<Button> GetItemButtons()
    {
        yield return BtnVersion;
        yield return BtnGameLink;
        yield return BtnDownload;
        yield return BtnInstances;
        yield return BtnInstanceSettings;
        yield return BtnSettings;
        yield return BtnCollapse;
    }

    private void SetSelected(string? key)
    {
        _selectedKey = key;
        foreach (var (itemKey, button, _) in GetNavBindings())
            button.Classes.Set("selected", string.Equals(itemKey, key, StringComparison.Ordinal));
    }

    private IEnumerable<(string Key, Button Button, TextBlock Label)> GetNavBindings()
    {
        yield return ("Version", BtnVersion, LabVersion);
        yield return ("GameLink", BtnGameLink, LabGameLink);
        yield return ("Download", BtnDownload, LabDownload);
        yield return ("Instances", BtnInstances, LabInstances);
        yield return ("InstanceSettings", BtnInstanceSettings, LabInstanceSettings);
        yield return ("Settings", BtnSettings, LabSettings);
    }

    private void Subscribe()
    {
        if (_subscribed) return;
        _subscribed = true;
        HiddenFeatureState.Changed += RefreshHiddenFeatures;
        ProfileService.CurrentChanged += OnProfileChanged;
        LocalizationService.LanguageChanged += RefreshLanguageText;
        AppearanceCoordinator.Changed += OnAppearanceChanged;
        RefreshHiddenFeatures();
        RefreshFromConfig();
        RefreshLanguageText();
        _ = RefreshProfileAsync();
    }

    private void Unsubscribe()
    {
        if (!_subscribed) return;
        _subscribed = false;
        HiddenFeatureState.Changed -= RefreshHiddenFeatures;
        ProfileService.CurrentChanged -= OnProfileChanged;
        LocalizationService.LanguageChanged -= RefreshLanguageText;
        AppearanceCoordinator.Changed -= OnAppearanceChanged;
    }

    private void OnAppearanceChanged()
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(OnAppearanceChanged);
            return;
        }
        if (_subscribed) RefreshFromConfig();
    }

    private void OnProfileChanged()
    {
        if (Dispatcher.UIThread.CheckAccess())
            _ = RefreshProfileAsync();
        else
            Dispatcher.UIThread.Post(() => _ = RefreshProfileAsync());
    }

    private void RefreshLanguageText()
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(RefreshLanguageText);
            return;
        }

        _selectedKey = _selectedKey ?? "Version";
        SetSelected(_selectedKey);
        RefreshFromConfig();
    }

    private void RefreshHiddenFeatures()
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(RefreshHiddenFeatures);
            return;
        }

        var forceShow = HiddenFeatureState.ForceShow;
        BtnGameLink.IsVisible = forceShow || !Config.Preference.Hide.ToolsGameLink;
        BtnDownload.IsVisible = forceShow || !Config.Preference.Hide.PageDownload;
        BtnInstances.IsVisible = forceShow || !Config.Preference.Hide.FunctionSelect;
        BtnSettings.IsVisible = forceShow || !Config.Preference.Hide.PageSetup;
        if (!forceShow && Config.Preference.Hide.FunctionSelect)
            BtnInstanceSettings.IsVisible = false;
        else
            BtnInstanceSettings.IsVisible = true;
    }

    private void Account_OnClick(object? sender, RoutedEventArgs e)
    {
        OpenAccountMenu();
    }

    private void Nav_OnClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string key }) return;
        switch (key)
        {
            case "Version":
                PageRouter.Navigate(MainTab.Launch);
                break;
            case "GameLink":
                PageRouter.Navigate(PageIds.Tools, SubPageIds.ToolsGameLink);
                break;
            case "Download":
                PageRouter.Navigate(PageIds.Download, SubPageIds.DownloadInstall);
                break;
            case "Instances":
                PageRouter.Navigate(PageIds.InstanceSelect);
                break;
            case "InstanceSettings":
                if (InstanceList.McMcInstanceSelected is { } instance)
                {
                    if (File.Exists(instance.PathInstance + ".pclignore"))
                    {
                        PageRouter.Navigate(PageIds.InstanceSelect);
                        return;
                    }

                    PageRouter.Navigate(PageIds.InstanceSetup, null, instance);
                }
                else
                {
                    PageRouter.Navigate(PageIds.InstanceSelect);
                }

                break;
            case "Settings":
                PageRouter.Navigate(PageIds.Setup, SubPageIds.SetupUi);
                break;
        }
    }

    private void Collapse_OnClick(object? sender, RoutedEventArgs e)
    {
        ToggleRequested?.Invoke();
        SpinCollapseIcon();
    }

    /// <summary>收起或展开时让箭头像转盘一样减速转一整圈；关闭界面动画时保持静态切换。</summary>
    private void SpinCollapseIcon()
    {
        if (!AnimationService.IsEnabled || !IsLoaded || TopLevel.GetTopLevel(this) is null)
            return;

        AnimationService.CancelAnimationByName(CollapseSpinAnimationKey);
        AnimationService.Run(
            new RotateTransformAnimation(
                CollapseIcon,
                360d,
                680,
                ease: new FluentEaseOut(EasePower.ExtraStrong)),
            CollapseSpinAnimationKey,
            true);
    }

    private async Task RefreshProfileAsync()
    {
        var revision = Interlocked.Increment(ref _profileRevision);
        var profile = ProfileService.Current;
        UpdateProfileText(profile);
        if (profile is null)
        {
            SetAvatar(null);
            return;
        }

        try
        {
            var skinAddress = profile.ProfileType == ProfileType.Offline
                ? LaunchLoginHelper.GetOfflineSkinAddress(profile.Uuid)
                : await LaunchLoginHelper.GetOnlineSkinAddressAsync(profile).ConfigureAwait(false);
            var path = await Dispatcher.UIThread.InvokeAsync(() => EnsureHead(skinAddress));
            if (revision != Volatile.Read(ref _profileRevision)) return;
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (revision == Volatile.Read(ref _profileRevision))
                    SetAvatar(path);
            });
        }
        catch (Exception ex)
        {
            LogWrapper.Debug(ex, "UI", $"侧边栏加载玩家头像失败：{profile.UserName}");
            try
            {
                var fallback = LaunchLoginHelper.GetOfflineSkinAddress(profile.Uuid);
                var path = await Dispatcher.UIThread.InvokeAsync(() => EnsureHead(fallback));
                if (revision != Volatile.Read(ref _profileRevision)) return;
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    if (revision == Volatile.Read(ref _profileRevision))
                        SetAvatar(path);
                });
            }
            catch (Exception fallbackException)
            {
                LogWrapper.Debug(fallbackException, "UI", "侧边栏加载默认头像失败");
                if (revision == Volatile.Read(ref _profileRevision))
                    await Dispatcher.UIThread.InvokeAsync(() => SetAvatar(null));
            }
        }
    }

    private void UpdateProfileText(McProfile? profile)
    {
        LabPlayerName.Text = profile?.UserName ?? Lang.Text("Sidebar.Account.Guest");
        LabPlayerInfo.Text = profile is null
            ? Lang.Text("Sidebar.Account.SignIn")
            : LaunchLoginHelper.GetProfileInfo(profile);
    }

    private void SetAvatar(string? path)
    {
        Bitmap? bitmap = null;
        if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
        {
            try
            {
                bitmap = new Bitmap(path);
            }
            catch (Exception ex)
            {
                LogWrapper.Debug(ex, "UI", $"侧边栏读取头像失败：{path}");
            }
        }

        AvatarImage.Source = bitmap;
        AvatarImage.IsVisible = bitmap is not null;
        AvatarFallback.IsVisible = bitmap is null;
        _avatarBitmap?.Dispose();
        _avatarBitmap = bitmap;
    }

    internal static string? EnsureHead(string skinAddress)
    {
        if (string.IsNullOrWhiteSpace(skinAddress)) return null;
        var path = LaunchLoginHelper.GetSkinHeadCachePath(skinAddress);
        var isAsset = skinAddress.StartsWith("avares://", StringComparison.OrdinalIgnoreCase);
        var isHttp = skinAddress.StartsWith("http", StringComparison.OrdinalIgnoreCase);
        if (!File.Exists(path) || (!isAsset && !isHttp
                                  && File.GetLastWriteTimeUtc(path)
                                  < File.GetLastWriteTimeUtc(skinAddress)))
        {
            using var stream = isAsset
                ? AssetLoader.Open(new Uri(skinAddress, UriKind.Absolute))
                : File.OpenRead(skinAddress);
            using (var skin = new Bitmap(stream))
            using (var head = PageToolsTestViewModel.CreateHeadBitmap(skin, 64))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                head.Save(path, PngBitmapEncoderOptions.Default);
            }
        }

        return path;
    }
}
