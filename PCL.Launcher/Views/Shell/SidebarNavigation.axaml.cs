using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using PCL.Core.App;
using PCL.Core.App.Configuration;
using PCL.Core.App.Localization;
using PCL.Core.Logging;
using PCL.Core.Minecraft.Profile;
using PCL.Core.Minecraft.Profile.Models;
using PCL.Navigation;
using PCL.Views.Pages.Launch;

namespace PCL.Views.Shell;

/// <summary>
///     Material 3 左侧导航。负责展示玩家档案、提供全局入口、处理展开/收起呈现；所有业务页面仍由
///     <see cref="PageRouter" /> 导航到原有宿主，不在本控件中复制任何页面功能。
/// </summary>
public partial class SidebarNavigation : UserControl
{
    private const double CollapsedWidth = 72d;

    private readonly TextBlock[] _labels;
    private Bitmap? _avatarBitmap;
    private bool _expanded = true;
    private bool _subscribed;
    private string? _selectedKey;
    private int _profileRevision;

    public SidebarNavigation()
    {
        InitializeComponent();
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

        AttachedToVisualTree += (_, _) => Subscribe();
        DetachedFromVisualTree += (_, _) => Unsubscribe();
    }

    /// <summary>用户请求切换侧边栏展开状态；由主窗口写入并持久化配置。</summary>
    public event Action? ToggleRequested;

    /// <summary>当前实际宽度（DIP）。</summary>
    public double CurrentWidth => Width;

    /// <summary>从持久化配置刷新展开状态、宽度与文字显示。</summary>
    public void RefreshFromConfig()
    {
        if (!ConfigService.IsInitialized) return;
        var appearance = Config.Preference.Appearance;
        _expanded = appearance.SidebarExpanded;
        var width = Math.Clamp(appearance.SidebarWidth, 208, 360);
        Width = _expanded ? width : CollapsedWidth;

        foreach (var label in _labels)
            label.IsVisible = _expanded;
        AccountText.IsVisible = _expanded;
        AccountChevron.IsVisible = _expanded;

        BtnAccount.Padding = new Thickness(8d);
        BtnAccount.HorizontalContentAlignment = _expanded
            ? Avalonia.Layout.HorizontalAlignment.Stretch
            : Avalonia.Layout.HorizontalAlignment.Center;

        foreach (var button in GetItemButtons())
        {
            button.HorizontalContentAlignment = _expanded
                ? Avalonia.Layout.HorizontalAlignment.Stretch
                : Avalonia.Layout.HorizontalAlignment.Center;
            button.Padding = _expanded ? new Thickness(14d, 0d) : new Thickness(10d, 0d, 10d, 0d);
        }

        CollapseIcon.Icon = _expanded ? "lucide/chevrons-left" : "lucide/chevron-right";
        ToolTip.SetTip(
            BtnCollapse,
            Lang.Text(_expanded ? "Sidebar.Items.Collapse" : "Sidebar.Items.Expand"));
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

    private void Account_OnClick(object? sender, EventArgs e)
    {
        if (PageRouter.Current.Page == PageIds.Launch
            && PageLaunchLeft.Current is { } launch
            && GameLaunch.mcLaunchLoader.State != LoadState.Loading)
        {
            // 再次点击头像时直接打开已有的档案切换列表，不改变当前已选档案。
            launch.ShowAccountManager();
            return;
        }

        PageRouter.Navigate(MainTab.Launch);
    }

    private void Nav_OnClick(object? sender, EventArgs e)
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

    private void Collapse_OnClick(object? sender, EventArgs e)
    {
        ToggleRequested?.Invoke();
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

    private static string? EnsureHead(string skinAddress)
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
