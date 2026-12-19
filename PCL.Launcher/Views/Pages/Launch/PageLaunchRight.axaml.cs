using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Threading;
using PCL.Core.App;
using PCL.Core.App.Localization;
using PCL.Core.Logging;
using PCL.Core.Minecraft.Profile;
using PCL.Core.Minecraft.Saves;
using PCL.Core.UI.Dialogs;
using PCL.Core.UI.Hints;
using PCL.Navigation;
using PCL.UI.Controls;
using PCL.UI.Xaml;
using PCL.Views.Pages.Homepage;
using PCL.Views.Shell;
using PCL.Xaml;

namespace PCL.Views.Pages.Launch;

/// <summary>
/// 启动页右栏：按 <c>Preference.Homepage</c> 配置构建主页内容，另带社区版提示与启动日志卡片。
/// 主页来源分为空白、内置“你知道吗”、Minecraft 信息流与运行时 XAML 主页四类； 运行时内容支持旧 WPF XAML 与 AXAML
/// 两种格式，统一走预设、本地文件、URL、 缓存与 CustomLive.json 实时补丁流程。
/// </summary>
public partial class PageLaunchRight : MyPageRight, IRefreshable, IShellShortcutTarget
{
    private const string HomepageLivePatchFileName = "CustomLive.json";
    private const string HomepageLiveSupportFileName = "CustomLive.supported.json";

    private static readonly Dictionary<string, string> HomepageLiveAllowedProperties =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["text"] = "Text",
            ["title"] = "Title",
            ["info"] = "Info",
            ["tooltip"] = "ToolTip",
            ["visibility"] = "Visibility",
            ["isEnabled"] = "IsEnabled",
            ["opacity"] = "Opacity"
        };

    private readonly TextBlock _labHint1;
    private readonly TextBlock _labHint2;
    private readonly TextBlock _labLog;
    private PageHomepageNewsView? _newsView;
    private readonly MyScrollViewer _panBack;
    private readonly StackPanel _panCustom;
    private readonly Grid _gridCalendar;
    private readonly TextBlock _labCalendarMonth;
    private readonly TextBlock _labCalendarStats;
    private readonly TextBlock _labCalendarToday;
    private readonly TextBlock _labDashboardDate;
    private readonly TextBlock _labDashboardGreeting;
    private readonly Grid _launchHomeRoot;
    private readonly ContentControl _heroHost;
    private readonly StackPanel _panDashboard;
    private readonly MyCard _panHint;
    private readonly MyCard _panLog;
    private readonly StackPanel _panFavoriteInstances;
    private readonly StackPanel _panFavoritesEmpty;
    private readonly StackPanel _panRecentEmpty;
    private readonly StackPanel _panRecentInstances;
    private readonly StackPanel _panWorlds;
    private readonly StackPanel _panWorldsEmpty;
    private PageLaunchLeft? _hero;

    private bool _communityHintDialogOpen;

    private DispatcherTimer? _homepageLivePatchTimer;
    private FileSystemWatcher? _homepageLiveWatcher;
    private bool _initialContentPending;
    private HomepageSourceKind _displayedHomepageKind = HomepageSourceKind.Blank;
    private string? _lastWpfToastSource;
    private HomepageContent? _pendingBackgroundContent;
    private int _dashboardRefreshVersion;
    private int _refreshVersion;

    public PageLaunchRight()
    {
        InitializeComponent();
        Current = this;

        _panBack = this.FindControl<MyScrollViewer>("PanBack")!;
        _panCustom = this.FindControl<StackPanel>("PanCustom")!;
        _panHint = this.FindControl<MyCard>("PanHint")!;
        _panLog = this.FindControl<MyCard>("PanLog")!;
        _labHint1 = this.FindControl<TextBlock>("LabHint1")!;
        _labHint2 = this.FindControl<TextBlock>("LabHint2")!;
        _labLog = this.FindControl<TextBlock>("LabLog")!;
        _panDashboard = this.FindControl<StackPanel>("PanDashboard")!;
        _labDashboardDate = this.FindControl<TextBlock>("LabDashboardDate")!;
        _labDashboardGreeting = this.FindControl<TextBlock>("LabDashboardGreeting")!;
        _panRecentInstances = this.FindControl<StackPanel>("PanRecentInstances")!;
        _panRecentEmpty = this.FindControl<StackPanel>("PanRecentEmpty")!;
        _panWorlds = this.FindControl<StackPanel>("PanWorlds")!;
        _panWorldsEmpty = this.FindControl<StackPanel>("PanWorldsEmpty")!;
        _gridCalendar = this.FindControl<Grid>("GridCalendar")!;
        _labCalendarMonth = this.FindControl<TextBlock>("LabCalendarMonth")!;
        _labCalendarToday = this.FindControl<TextBlock>("LabCalendarToday")!;
        _labCalendarStats = this.FindControl<TextBlock>("LabCalendarStats")!;
        _panFavoriteInstances = this.FindControl<StackPanel>("PanFavoriteInstances")!;
        _panFavoritesEmpty = this.FindControl<StackPanel>("PanFavoritesEmpty")!;
        _launchHomeRoot = this.FindControl<Grid>("LaunchHomeRoot")!;
        _heroHost = this.FindControl<ContentControl>("HeroHost")!;
        PanScroll = _panBack;

        FileDragHandler.CustomHomepageDropped += _ => ForceRefresh();
        InstanceList.mcInstanceListLoader.LoadingStateChanged += (_, _) => PostDashboardRefresh();
        LauncherState.InstanceSelectionChanged += _ => PostDashboardRefresh();
        ProfileService.CurrentChanged += PostDashboardRefresh;
        LocalizationService.LanguageChanged += PostDashboardRefresh;
        RefreshDashboard();

        _panHint.IsVisible = States.Hint.CEMessage;
        _labHint1.SetLocalizedValue(TextBlock.TextProperty, "Launch.Right.CommunityHint.Message");
        _labHint2.SetLocalizedValue(
            TextBlock.TextProperty,
            "Launch.Right.CommunityHint.HidePrompt");
        this.FindControl<MyIconButton>("BtnHintClose")!.Click += (_, _) => HideCommunityHint();

        _panLog.IsVisible = LauncherCommon.ModeDebug;
        UpdateLaunchHomeLayout();

        Loaded += (_, _) =>
        {
            LauncherCommon.ModeDebugChanged -= OnModeDebugChanged;
            LauncherCommon.ModeDebugChanged += OnModeDebugChanged;
            OnModeDebugChanged(LauncherCommon.ModeDebug);
            _panBack.ScrollToHome();
            RefreshDashboard();
            EnsureHomepageLiveWatcher();
            // 首次进入不主动清缓存：有缓存时先显示缓存并在后台检查新版本。
            RefreshContent();
        };
        Unloaded += (_, _) =>
        {
            LauncherCommon.ModeDebugChanged -= OnModeDebugChanged;
            DisposeHomepageLiveWatcher();
        };
    }

    public static PageLaunchRight? Current { get; private set; }

    /// <summary>把原启动页主控件嵌入现代主页，使启动按钮、启动进度和快捷键仍使用同一实例与状态机。</summary>
    internal void AttachHero(PageLaunchLeft hero)
    {
        _hero = hero;
        _heroHost.Content = hero;
    }

    public bool ToggleHiddenInstances() => _hero?.ToggleHiddenInstances() ?? false;

    public bool LaunchGame() => _hero?.LaunchGame() ?? false;

    /// <inheritdoc />
    public void Refresh()
    {
        ForceRefresh();
    }

    public void AppendLaunchLog(string text)
    {
        if (Dispatcher.UIThread.CheckAccess())
            _labLog.Text += text;
        else
            Dispatcher.UIThread.Post(() => _labLog.Text += text);
    }

    private void OnModeDebugChanged(bool enabled)
    {
        if (Dispatcher.UIThread.CheckAccess())
        {
            _panLog.IsVisible = enabled;
            UpdateLaunchHomeLayout();
        }
        else
            Dispatcher.UIThread.Post(() =>
            {
                _panLog.IsVisible = enabled;
                UpdateLaunchHomeLayout();
            });
    }

    public void ClearLaunchLog()
    {
        if (Dispatcher.UIThread.CheckAccess())
            _labLog.Text = "";
        else
            Dispatcher.UIThread.Post(() => _labLog.Text = "");
    }

    public override void OnNavigatedTo(PageParameter? parameter)
    {
        _hero?.OnNavigatedTo(parameter);
        RefreshDashboard();
        UpdateLaunchHomeLayout();
    }

    public override void OnNavigatedFrom()
    {
        _hero?.OnNavigatedFrom();
    }

    public void ForceRefresh()
    {
        LogWrapper.Info("Launch", "[Page] 要求强制刷新主页");
        HomepageSource.ClearCache();
        _panBack.ScrollToHome();
        RefreshContent();
    }

    /// <summary>「主页美化（Beta）」开关变化后即时显示或收起仪表盘，无需重启或重载页面。</summary>
    public void RefreshBeautification()
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(RefreshBeautification);
            return;
        }

        if (Config.Preference.Homepage.BeautifyEnabled)
            RefreshDashboard();
        _panDashboard.IsVisible = Config.Preference.Homepage.BeautifyEnabled
                                  && _displayedHomepageKind == HomepageSourceKind.Blank;
        UpdateLaunchHomeLayout();
    }

    /// <summary>
    /// 默认页面只显示居中的启动主视觉；只有显式开启仪表盘或使用自定义主页时，
    /// 才把主视觉收为上方区域，并把已有的可滚动扩展内容放到下方，功能和配置均保持不变。
    /// </summary>
    private void UpdateLaunchHomeLayout()
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(UpdateLaunchHomeLayout);
            return;
        }

        var hasSupplementaryContent = _panDashboard.IsVisible
                                      || _panCustom.Children.Count > 0
                                      || _panHint.IsVisible
                                      || _panLog.IsVisible;
        _panBack.IsVisible = hasSupplementaryContent;
        _launchHomeRoot.RowDefinitions[0].Height = hasSupplementaryContent
            ? new GridLength(1d, GridUnitType.Auto)
            : new GridLength(1d, GridUnitType.Star);
        // 默认整页只保留一个居中的主视觉；存在扩展内容时主视觉保持自然高度，下方独立滚动。
        _launchHomeRoot.RowDefinitions[1].Height = hasSupplementaryContent
            ? new GridLength(1d, GridUnitType.Star)
            : new GridLength(0d, GridUnitType.Pixel);
    }

    #region 启动仪表盘

    private void PostDashboardRefresh()
    {
        if (Dispatcher.UIThread.CheckAccess())
            RefreshDashboard();
        else
            Dispatcher.UIThread.Post(RefreshDashboard);
    }

    /// <summary>刷新可选主页美化的问候语、最近实例、收藏、月历与当前实例存档。</summary>
    private void RefreshDashboard()
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(RefreshDashboard);
            return;
        }

        var now = DateTime.Now;
        var dashboardCulture = CultureInfo.GetCultureInfo(LocalizationService.CurrentLanguage.CultureName);
        _labDashboardDate.Text = now.ToString("D", dashboardCulture);
        var greeting = Lang.Text(now.Hour switch
        {
            < 5 => "Launch.Dashboard.Greeting.Night",
            < 12 => "Launch.Dashboard.Greeting.Morning",
            < 18 => "Launch.Dashboard.Greeting.Afternoon",
            < 23 => "Launch.Dashboard.Greeting.Evening",
            _ => "Launch.Dashboard.Greeting.Night"
        });
        if (ProfileService.Current is { UserName: var userName } && !string.IsNullOrWhiteSpace(userName))
            greeting = Lang.Text("Launch.Dashboard.Greeting.Named", userName, greeting);
        _labDashboardGreeting.Text = greeting;

        RefreshRecentInstances();
        RefreshFavoriteInstances();
        RefreshCalendar(now, dashboardCulture);
        if (InstanceList.Instances.Count == 0
            && InstanceList.mcInstanceListLoader.State != LoadState.Loading)
            PCL.PageSelectRightViewModel.RefreshInstances(false);

        var version = Interlocked.Increment(ref _dashboardRefreshVersion);
        _ = RefreshWorldsAsync(InstanceList.McMcInstanceSelected, version);
    }

    private void RefreshRecentInstances()
    {
        _panRecentInstances.Children.Clear();
        var selected = InstanceList.McMcInstanceSelected;
        var available = InstanceList.Instances
            .Where(instance => instance.state != McInstanceState.Error)
            .ToList();
        if (selected is not null && !available.Contains(selected))
            available.Add(selected);
        var recent = available
            .OrderByDescending(PageLaunchLeftViewModel.GetInstanceLaunchCount)
            .ThenByDescending(instance => ReferenceEquals(instance, selected))
            .ThenByDescending(IsFavorite)
            .ThenBy(instance => instance.Name, StringComparer.OrdinalIgnoreCase)
            .Take(4)
            .ToList();
        _panRecentEmpty.IsVisible = recent.Count == 0;
        foreach (var instance in recent)
            _panRecentInstances.Children.Add(CreateDashboardInstanceItem(instance, true));
    }

    private void RefreshFavoriteInstances()
    {
        _panFavoriteInstances.Children.Clear();
        var favorites = InstanceList.Instances
            .Where(instance => instance.state != McInstanceState.Error && IsFavorite(instance))
            .Take(4)
            .ToList();
        _panFavoritesEmpty.IsVisible = favorites.Count == 0;
        foreach (var instance in favorites)
            _panFavoriteInstances.Children.Add(CreateDashboardInstanceItem(instance, false));
    }

    private static bool IsFavorite(McInstance instance)
    {
        try
        {
            return States.Instance.Starred[instance.PathInstance];
        }
        catch
        {
            return false;
        }
    }

    private MyListItem CreateDashboardInstanceItem(McInstance instance, bool withPlayButton)
    {
        try
        {
            if (!instance.IsLoaded)
                instance.Load();
        }
        catch (Exception ex)
        {
            LogWrapper.Debug(ex, "Launch", $"加载实例信息失败：{instance.Name}");
        }
        var item = new MyListItem
        {
            Title = instance.Name,
            Info = Lang.Text(
                "Launch.Dashboard.Recent.Info",
                instance.Desc,
                PageLaunchLeftViewModel.GetInstanceLaunchCount(instance)),
            Type = MyListItem.CheckType.Clickable,
            Margin = new Thickness(0d, 1d),
            PaddingLeft = 4,
            MinPaddingRight = 4
        };
        try
        {
            item.Logo = instance.Logo.EndsWith(Path.Combine("PCL", "Logo.png"))
                ? Path.Combine(instance.PathInstance, "PCL", "Logo.png")
                : instance.Logo;
        }
        catch (Exception ex)
        {
            LogWrapper.Debug(ex, "Launch", $"读取实例图标失败：{instance.Name}");
        }
        if (string.IsNullOrWhiteSpace(item.Logo))
            item.SvgIcon = "lucide/package";

        item.Click += (_, _) => SelectDashboardInstance(instance);
        if (withPlayButton)
        {
            var play = new MyIconButton
            {
                Width = 26d,
                Height = 26d,
                LogoScale = 0.88d,
                SvgIcon = "lucide/play"
            };
            play.SetLocalizedValue(ToolTip.TipProperty, "Launch.Dashboard.Play");
            play.Click += (_, _) => LaunchDashboardInstance(instance);
            item.Buttons = new List<MyIconButton> { play };
        }
        return item;
    }

    private void SelectDashboardInstance(McInstance instance)
    {
        if (GameLaunch.mcLaunchLoader.State == LoadState.Loading)
            return;
        try
        {
            InstanceList.McMcInstanceSelected = instance;
            States.Game.SelectedInstance = instance.Name;
            PageLaunchLeft.Current?.RefreshButtonsUI();
        }
        catch (Exception ex)
        {
            LogWrapper.Debug(ex, "Launch", $"切换实例失败：{instance.Name}");
        }
    }

    private void LaunchDashboardInstance(McInstance instance)
    {
        if (GameLaunch.mcLaunchLoader.State == LoadState.Loading)
            return;
        SelectDashboardInstance(instance);
        PageLaunchLeft.Current?.LaunchButtonClick();
    }

    private void RefreshCalendar(DateTime now, CultureInfo culture)
    {
        var first = new DateTime(now.Year, now.Month, 1);
        _labCalendarMonth.Text = first.ToString("Y", culture);
        _labCalendarToday.Text = now.ToString("M", culture)
                                 + " · "
                                 + Lang.Text("Launch.Dashboard.Calendar.NoRecord");
        _labCalendarStats.Text = Lang.Text("Launch.Dashboard.Calendar.Total", States.System.LaunchCount);

        _gridCalendar.Children.Clear();
        DayOfWeek[] weekdays =
        [
            DayOfWeek.Monday,
            DayOfWeek.Tuesday,
            DayOfWeek.Wednesday,
            DayOfWeek.Thursday,
            DayOfWeek.Friday,
            DayOfWeek.Saturday,
            DayOfWeek.Sunday
        ];
        for (var column = 0; column < weekdays.Length; column++)
        {
            var header = new TextBlock
            {
                Text = culture.DateTimeFormat.GetShortestDayName(weekdays[column])
            };
            header.Classes.Add("dashboard-weekday");
            Grid.SetRow(header, 0);
            Grid.SetColumn(header, column);
            _gridCalendar.Children.Add(header);
        }

        var offset = ((int)first.DayOfWeek + 6) % 7;
        for (var index = 0; index < 42; index++)
        {
            var date = first.AddDays(index - offset);
            var text = new TextBlock
            {
                Text = date.Day.ToString(culture),
                FontSize = 11.5d,
                HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center,
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center
            };
            if (date.Month != now.Month)
                text.Opacity = 0.32d;
            var cell = new Border
            {
                Width = 24d,
                Height = 24d,
                CornerRadius = new CornerRadius(12d),
                HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center,
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
                Child = text
            };
            if (date.Date == now.Date)
                cell.Classes.Add("dashboard-calendar-today");
            Grid.SetRow(cell, index / 7 + 1);
            Grid.SetColumn(cell, index % 7);
            _gridCalendar.Children.Add(cell);
        }
    }

    private async Task RefreshWorldsAsync(McInstance? instance, int version)
    {
        if (version != _dashboardRefreshVersion)
            return;
        _panWorlds.Children.Clear();
        _panWorldsEmpty.IsVisible = false;
        if (instance is null)
        {
            _panWorldsEmpty.IsVisible = true;
            return;
        }

        try
        {
            var savesPath = Path.Combine(instance.PathIndie, "saves");
            if (!Directory.Exists(savesPath))
            {
                _panWorldsEmpty.IsVisible = true;
                return;
            }
            var saves = await Task.Run(
                async () => await new SaveManager().ScanSaveFoldersAsync(savesPath))
                .ConfigureAwait(true);
            if (version != _dashboardRefreshVersion
                || !ReferenceEquals(instance, InstanceList.McMcInstanceSelected))
                return;

            _panWorlds.Children.Clear();
            var recent = saves.Take(3).ToList();
            _panWorldsEmpty.IsVisible = recent.Count == 0;
            foreach (var save in recent)
            {
                var saveItem = new MyListItem
                {
                    Title = save.LevelName,
                    Info = Lang.Date(save.LastPlayedUtc.ToLocalTime(), "g")
                           + (string.IsNullOrWhiteSpace(save.VersionName)
                               ? ""
                               : " · " + save.VersionName),
                    Type = MyListItem.CheckType.Clickable,
                    Margin = new Thickness(0d, 1d),
                    PaddingLeft = 4,
                    MinPaddingRight = 4,
                    SvgIcon = "lucide/globe"
                };
                var folder = save.FolderPath;
                saveItem.Click += (_, _) => Basics.OpenPath(folder);
                _panWorlds.Children.Add(saveItem);
            }
        }
        catch (Exception ex)
        {
            LogWrapper.Debug(ex, "Launch", $"读取实例存档失败：{instance.Name}");
            if (version == _dashboardRefreshVersion)
                _panWorldsEmpty.IsVisible = true;
        }
    }

    #endregion

    private void RefreshContent()
    {
        var version = Interlocked.Increment(ref _refreshVersion);
        _initialContentPending = true;
        _pendingBackgroundContent = null;
        EnsureHomepageLiveWatcher();

        Task.Run(() =>
        {
            HomepageContent content;
            try
            {
                content = HomepageSource.Resolve(
                    ShowHomepageLoadingHint,
                    updated => LauncherCommon.RunInUi(() =>
                    {
                        if (version != Volatile.Read(ref _refreshVersion))
                            return;
                        ApplyBackgroundUpdate(updated);
                    }));
            }
            catch (Exception ex)
            {
                LogWrapper.Error(ex, "Launch", "加载 PCL CE 主页自定义信息失败");
                content = new HomepageContent
                {
                    Kind = HomepageSourceKind.Blank,
                    ErrorMessage = Lang.Text("Launch.Homepage.LoadFailed.Title")
                };
            }

            LauncherCommon.RunInUi(() =>
            {
                if (version != Volatile.Read(ref _refreshVersion))
                    return;
                _initialContentPending = false;
                try
                {
                    if (content.ErrorMessage is { Length: > 0 } error)
                    {
                        ShowHomepageError(error);
                        return;
                    }

                    if (content.IsLoading)
                    {
                        // 新下载没有可复用的缓存：按 WPF 行为先清空旧页。
                        _panCustom.Children.Clear();
                        _panHint.Margin = new Thickness(0d, 0d, 0d, 15d);
                        return;
                    }

                    LoadContent(content);
                    _panBack.ScrollToHome();
                }
                finally
                {
                    // 极快返回的后台结果可能在初次内容落地前就到了，这里补一次。
                    if (_pendingBackgroundContent is { } pending)
                    {
                        _pendingBackgroundContent = null;
                        ApplyBackgroundUpdate(pending);
                    }
                }
            });
        });
    }

    private static void ShowHomepageLoadingHint()
    {
        HintService.Show(Hints.Info(Lang.Text("Launch.Homepage.Loading")));
    }

    private async void HideCommunityHint()
    {
        if (_communityHintDialogOpen)
            return;

        _communityHintDialogOpen = true;
        var closeButton = this.FindControl<MyIconButton>("BtnHintClose");
        closeButton?.IsEnabled = false;
        try
        {
            var result = await DialogService.Instance.ShowAsync(
                new InputDialogRequest
                {
                    Title = Lang.Text("Launch.Right.CommunityHint.InputTitle"),
                    Buttons = DialogButtons.OkCancel,
                    HighLight = false
                });
            var input = result.InputText ?? "";
            if (string.IsNullOrWhiteSpace(input))
                return;

            input = new string(input.Where(char.IsAsciiLetter).ToArray()).ToLowerInvariant();
            if (!input.Contains("pclcommunity"))
            {
                HintService.Show(Hints.Info(Lang.Text("Launch.Right.CommunityHint.WrongInput")));
                return;
            }

            AnimationService.DisposeControl(_panHint, true);
            _panHint.IsVisible = false;
            States.Hint.CEMessage = false;
            UpdateLaunchHomeLayout();
        }
        catch (Exception ex)
        {
            LogWrapper.Error(ex, "UI", "隐藏社区提示失败");
        }
        finally
        {
            _communityHintDialogOpen = false;
            closeButton?.IsEnabled = true;
        }
    }

    #region 主页内容

    private void ApplyBackgroundUpdate(HomepageContent content)
    {
        // 初次解析（通常是缓存）尚未落到界面时，暂存后台结果，等初次内容落地后再应用。
        if (_initialContentPending)
        {
            _pendingBackgroundContent = content;
            return;
        }

        if (content.ErrorMessage is { Length: > 0 } error)
        {
            // 有缓存/旧页时保留最后一次成功内容，只在完全没有内容时显示错误卡。
            if (_panCustom.Children.Count > 0)
            {
                LogWrapper.Info("Launch", $"[Page] 主页后台刷新失败，保留最后一次成功内容：{error}");
                HintService.Show(Hints.Error(error));
                return;
            }

            ShowHomepageError(error);
            return;
        }

        LoadContent(content);
    }

    private void LoadContent(HomepageContent content)
    {
        _displayedHomepageKind = content.Kind;
        _panDashboard.IsVisible = Config.Preference.Homepage.BeautifyEnabled
                                  && content.Kind == HomepageSourceKind.Blank;
        if (content.Kind != HomepageSourceKind.CustomXaml)
            _lastWpfToastSource = null;

        switch (content.Kind)
        {
            case HomepageSourceKind.Blank:
                LogWrapper.Info("Launch", "[Page] 实例化：清空主页 UI，来源为空");
                _panCustom.Children.Clear();
                _panHint.Margin = new Thickness(0d, 0d, 0d, 15d);
                break;

            case HomepageSourceKind.Removed:
                DialogService.Instance.ShowNotification(
                    new TextDialogRequest
                    {
                        Title = Lang.Text("Common.Dialog.Title"),
                        Content = Lang.Text("Launch.Homepage.Preset.EchoCave.Removed"),
                        Buttons = DialogButtons.Ok
                    });
                break;

            case HomepageSourceKind.Trivia:
                _panCustom.Children.Clear();
                _panCustom.Children.Add(
                    HomepageCardRenderer.CreateTrivia(
                        content.TriviaText ?? "",
                        ForceRefresh,
                        key => FindResource(key) as IBrush));
                break;

            case HomepageSourceKind.NewsFeed:
                _newsView ??= new PageHomepageNewsView();
                _panCustom.Children.Clear();
                _panCustom.Children.Add(_newsView);
                _newsView.Reload();
                break;

            case HomepageSourceKind.CustomXaml:
            default:
                LoadCustomXaml(content);
                break;
        }
        UpdateLaunchHomeLayout();
    }

    private void LoadCustomXaml(HomepageContent content)
    {
        if (string.IsNullOrWhiteSpace(content.Xaml))
        {
            if (content.ErrorMessage is { Length: > 0 } error)
                ShowHomepageError(error);
            else
                ShowHomepageError(
                    Lang.Text(
                        "Launch.Homepage.LoadFailed.Message",
                        Lang.Text("Launch.Homepage.LoadFailed.Title")));

            return;
        }

        var xaml = PageHelpDetailViewModel.ReplaceArguments(content.Xaml);
        if (!HomepageXamlFormatDetector.IsXaml(xaml))
        {
            LogWrapper.Error(
                new InvalidDataException("主页内容不是 XAML/AXAML"),
                "Launch",
                $"[Page] 主页内容格式无效：{content.SourceText}");
            ShowHomepageError(Lang.Text("Launch.Homepage.InvalidXaml"));
            return;
        }

        var format = HomepageXamlFormatDetector.Detect(xaml);
        if (format == HomepageXamlFormat.Avalonia)
        {
            _lastWpfToastSource = null;
            var avaloniaResult = HomepageAvaloniaRenderer.Render(xaml);
            if (avaloniaResult.Error is { Length: > 0 }
                || avaloniaResult.Root is null)
            {
                var avaloniaError = avaloniaResult.Error ?? "未知渲染错误";
                LogWrapper.Error(
                    new InvalidOperationException(avaloniaError),
                    "Launch",
                    $"[Page] AXAML 主页渲染失败：{content.SourceText}");
                ShowHomepageError(
                    Lang.Text(
                        "Launch.Homepage.LoadFailed.Message",
                        avaloniaError));
                return;
            }

            _panCustom.Children.Clear();
            _panCustom.Children.Add(avaloniaResult.Root);
            ApplyHomepageLivePatchesFromFile();
            return;
        }

        var rendered = RuntimeXamlRenderer.RenderFragment(xaml, FindResource);
        if (!rendered.Success)
        {
            LogWrapper.Error(
                new InvalidOperationException(rendered.Error ?? "未知渲染错误"),
                "Launch",
                $"[Page] 运行时 XAML 主页渲染失败：{content.SourceText}");
            ShowHomepageError(
                Lang.Text(
                    "Launch.Homepage.LoadFailed.Message",
                    rendered.Error ?? Lang.Text("Launch.Homepage.LoadFailed.Title")));
            return;
        }

        if (rendered.Controls.Count == 0)
        {
            ShowHomepageError(
                Lang.Text(
                    "Launch.Homepage.LoadFailed.Message",
                    "主页中没有可显示的内容"));
            return;
        }

        ShowWpfMigrationToast(content);

        _panCustom.Children.Clear();
        foreach (var control in rendered.Controls)
            _panCustom.Children.Add(control);

        ApplySanitizeHints(rendered);
        ApplyHomepageLivePatchesFromFile();
    }

    private void ShowWpfMigrationToast(HomepageContent content)
    {
        var source = content.SourceText ?? "wpf";
        if (string.Equals(_lastWpfToastSource, source, StringComparison.Ordinal))
            return;

        _lastWpfToastSource = source;
        HintService.Show(
            Hints.Warning(Lang.Text("Launch.Homepage.WpfMigrationToast")));
    }

    private static void ApplySanitizeHints(RuntimeXamlRenderResult result)
    {
        foreach (var warning in result.Warnings.Distinct(StringComparer.Ordinal))
            LauncherCommon.Log(
                "[Page] 主页运行时 XAML 警告：" + warning,
                LauncherLogLevel.Debug);

        foreach (var unsupported in result.UnsupportedEventTypes.Distinct(StringComparer.Ordinal))
            HintService.Show(
                Hints.Error(Lang.Text("Event.Sanitize.UnsupportedTypeHint", unsupported)));

        foreach (var unknown in result.UnrecognizedEventTypes.Distinct(StringComparer.Ordinal))
            HintService.Show(
                Hints.Error(Lang.Text("Event.Sanitize.UnknownTypeHint", unknown)));
    }

    private void ShowHomepageError(string message)
    {
        LogWrapper.Info("Launch", $"[Page] 主页加载失败：{message}");
        if (LauncherCommon.ModeDebug)
        {
            _ = ShowHomepageErrorDialogAsync(message);
            return;
        }

        HintService.Show(Hints.Error(Lang.Text("Launch.Homepage.LoadFailed.Title")));
    }

    private async Task ShowHomepageErrorDialogAsync(string message)
    {
        try
        {
            var result = await DialogService.Instance.ShowAsync(
                new TextDialogRequest
                {
                    Title = Lang.Text("Launch.Homepage.LoadFailed.Title"),
                    Content = Lang.Text("Launch.Homepage.LoadFailed.Message", message),
                    Buttons = DialogButtons.Create(
                        "Launch.Homepage.LoadFailed.Retry",
                        "Common.Action.Cancel"),
                    HighLight = false
                });
            if (result.IsConfirmed)
                ForceRefresh();
        }
        catch (Exception ex)
        {
            LogWrapper.Debug(ex, "Launch", "显示主页错误弹窗失败");
        }
    }

    private object? FindResource(string key)
    {
        return this.TryFindResource(key, out var value) ? value : null;
    }

    #endregion

    #region CustomLive.json

    private void EnsureHomepageLiveWatcher()
    {
        if (Config.Preference.Homepage.Type != 1)
        {
            if (_homepageLiveWatcher is not null)
                DisposeHomepageLiveWatcher();
            return;
        }

        if (_homepageLiveWatcher is not null)
            return;

        try
        {
            var directory = Paths.Data;
            Directory.CreateDirectory(directory);
            WriteHomepageLiveSupportMarker(directory);

            _homepageLiveWatcher = new FileSystemWatcher(directory, HomepageLivePatchFileName)
            {
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName
            };
            _homepageLiveWatcher.Changed += (_, _) => QueueHomepageLivePatchApply();
            _homepageLiveWatcher.Created += (_, _) => QueueHomepageLivePatchApply();
            _homepageLiveWatcher.Renamed += (_, _) => QueueHomepageLivePatchApply();
            _homepageLiveWatcher.EnableRaisingEvents = true;
            QueueHomepageLivePatchApply();
        }
        catch (Exception ex)
        {
            LauncherCommon.Log(
                ex,
                "[Page] 启动自定义主页实时补丁监视失败",
                LauncherLogLevel.Developer);
        }
    }

    private void DisposeHomepageLiveWatcher()
    {
        try
        {
            _homepageLiveWatcher?.Dispose();
        }
        catch (Exception ex)
        {
            LauncherCommon.Log(
                ex,
                "[Page] 释放自定义主页实时补丁监视失败",
                LauncherLogLevel.Developer);
        }

        _homepageLiveWatcher = null;

        try
        {
            if (_homepageLivePatchTimer is not null)
            {
                _homepageLivePatchTimer.Stop();
                _homepageLivePatchTimer.Tick -= HomepageLivePatchTimerTick;
                _homepageLivePatchTimer = null;
            }
        }
        catch (Exception ex)
        {
            LauncherCommon.Log(
                ex,
                "[Page] 释放自定义主页实时补丁防抖计时器失败",
                LauncherLogLevel.Developer);
        }

        DeleteHomepageLiveSupportMarker();
    }

    private void QueueHomepageLivePatchApply()
    {
        LauncherCommon.RunInUi(() =>
        {
            _homepageLivePatchTimer ??= new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(120)
            };
            _homepageLivePatchTimer.Tick -= HomepageLivePatchTimerTick;
            _homepageLivePatchTimer.Tick += HomepageLivePatchTimerTick;
            _homepageLivePatchTimer.Stop();
            _homepageLivePatchTimer.Start();
        });
    }

    private void HomepageLivePatchTimerTick(object? sender, EventArgs e)
    {
        _homepageLivePatchTimer?.Stop();
        ApplyHomepageLivePatchesFromFile();
    }

    private void ApplyHomepageLivePatchesFromFile()
    {
        if (_panCustom.Children.Count == 0)
            return;
        if (Config.Preference.Homepage.Type != 1)
            return;

        var file = Path.Combine(Paths.Data, HomepageLivePatchFileName);
        if (!File.Exists(file))
            return;

        try
        {
            var token = JsonNode.Parse(
                ReadHomepageLivePatchFile(file),
                new JsonNodeOptions
                {
                    PropertyNameCaseInsensitive = true
                },
                new JsonDocumentOptions
                {
                    CommentHandling = JsonCommentHandling.Skip,
                    AllowTrailingCommas = true
                });
            if (token is null)
                return;

            foreach (var patch in EnumerateHomepageLivePatches(token))
                ApplyHomepageLivePatch(patch);
        }
        catch (Exception ex)
        {
            LauncherCommon.Log(
                ex,
                "[Page] 应用自定义主页实时补丁失败",
                LauncherLogLevel.Developer);
        }
    }

    private static string ReadHomepageLivePatchFile(string file)
    {
        Exception? lastException = null;
        for (var i = 0; i < 3; i++)
            try
            {
                using var stream = new FileStream(
                    file,
                    FileMode.Open,
                    FileAccess.Read,
                    FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(stream);
                return reader.ReadToEnd();
            }
            catch (Exception ex)
            {
                lastException = ex;
                Thread.Sleep(50);
            }

        throw lastException ?? new IOException("无法读取自定义主页实时补丁文件");
    }

    private static void WriteHomepageLiveSupportMarker(string directory)
    {
        try
        {
            var marker = new JsonObject(
                new JsonNodeOptions
                {
                    PropertyNameCaseInsensitive = true
                })
            {
                ["processId"] = Environment.ProcessId,
                ["processPath"] = Environment.ProcessPath ?? "",
                ["patchFile"] = HomepageLivePatchFileName,
                ["startedAt"] = DateTime.Now.ToString("O", CultureInfo.InvariantCulture)
            };
            File.WriteAllText(
                Path.Combine(directory, HomepageLiveSupportFileName),
                marker.ToJsonString());
        }
        catch (Exception ex)
        {
            LauncherCommon.Log(
                ex,
                "[Page] 写入自定义主页实时补丁支持标记失败",
                LauncherLogLevel.Developer);
        }
    }

    private static void DeleteHomepageLiveSupportMarker()
    {
        try
        {
            var file = Path.Combine(Paths.Data, HomepageLiveSupportFileName);
            if (!File.Exists(file))
                return;

            var marker = JsonNode.Parse(
                ReadHomepageLivePatchFile(file),
                new JsonNodeOptions
                {
                    PropertyNameCaseInsensitive = true
                },
                new JsonDocumentOptions
                {
                    CommentHandling = JsonCommentHandling.Skip,
                    AllowTrailingCommas = true
                }) as JsonObject;
            if (marker?["processId"]?.GetValue<int>() == Environment.ProcessId)
                File.Delete(file);
        }
        catch (Exception ex)
        {
            LauncherCommon.Log(
                ex,
                "[Page] 删除自定义主页实时补丁支持标记失败",
                LauncherLogLevel.Developer);
        }
    }

    private static IEnumerable<JsonObject> EnumerateHomepageLivePatches(JsonNode token)
    {
        switch (token)
        {
            case JsonObject obj
                when TryGetProperty(obj, "patches", out var patchesNode)
                && patchesNode is JsonArray patches:
            {
                foreach (var patch in patches.OfType<JsonObject>())
                    yield return patch;
                yield break;
            }

            case JsonObject obj
                when TryGetString(obj, "target", "tag", "name") is not null:
            {
                yield return obj;
                yield break;
            }

            case JsonObject obj:
            {
                foreach (var property in obj)
                {
                    if (property.Value is not JsonObject patch)
                        continue;

                    var copy = (JsonObject)JsonNode.Parse(
                        patch.ToJsonString(),
                        new JsonNodeOptions
                        {
                            PropertyNameCaseInsensitive = true
                        },
                        new JsonDocumentOptions
                        {
                            CommentHandling = JsonCommentHandling.Skip,
                            AllowTrailingCommas = true
                        })!;
                    if (!TryGetProperty(copy, "target", out _))
                        copy["target"] = property.Key;
                    yield return copy;
                }

                break;
            }

            case JsonArray array:
            {
                foreach (var patch in array.OfType<JsonObject>())
                    yield return patch;
                break;
            }
        }
    }

    private void ApplyHomepageLivePatch(JsonObject patch)
    {
        var target = TryGetString(patch, "target", "tag", "name");
        if (string.IsNullOrWhiteSpace(target))
            return;

        foreach (var element in FindElementsByTag(_panCustom, target))
            ApplyHomepageLivePatchToElement(element, patch);
    }

    private void ApplyHomepageLivePatchToElement(Control element, JsonObject patch)
    {
        SetPropertyIfPresent(element, patch, "text", "Text");
        SetPropertyIfPresent(element, patch, "title", "Title");
        SetPropertyIfPresent(element, patch, "info", "Info");
        SetPropertyIfPresent(element, patch, "tooltip", "ToolTip");
        SetPropertyIfPresent(element, patch, "toolTip", "ToolTip");
        SetPropertyIfPresent(element, patch, "visibility", "Visibility");
        SetPropertyIfPresent(element, patch, "isEnabled", "IsEnabled");
        SetPropertyIfPresent(element, patch, "opacity", "Opacity");

        if (TryGetProperty(patch, "properties", out var propertiesNode)
            && propertiesNode is JsonObject properties)
            foreach (var property in properties)
                TrySetElementProperty(
                    element,
                    property.Key,
                    property.Value?.ToString() ?? "");

        var childrenXaml = TryGetString(patch, "childrenXaml", "ChildrenXaml");
        if (!string.IsNullOrEmpty(childrenXaml) && element is Panel panel)
            ReplacePanelChildren(panel, childrenXaml);
    }

    private static void SetPropertyIfPresent(
        Control element,
        JsonObject patch,
        string jsonName,
        string propertyName)
    {
        if (TryGetProperty(patch, jsonName, out var value))
            TrySetElementProperty(element, propertyName, value?.ToString() ?? "");
    }

    private static bool TrySetElementProperty(
        Control element,
        string propertyName,
        string value)
    {
        if (!HomepageLiveAllowedProperties.TryGetValue(propertyName, out var allowedPropertyName))
        {
            LogWrapper.Info("Launch", $"[Page] 忽略不支持的主页补丁属性：{propertyName}");
            return false;
        }

        try
        {
            switch (allowedPropertyName)
            {
                case "ToolTip":
                    ToolTip.SetTip(element, value);
                    return true;

                case "Visibility":
                    element.IsVisible = value.Trim().ToLowerInvariant() switch
                    {
                        "visible" or "true" or "1" => true,
                        "collapsed" or "hidden" or "false" or "0" => false,
                        _ => element.IsVisible
                    };
                    return true;
            }

            var property = element
                .GetType()
                .GetProperty(
                    allowedPropertyName,
                    BindingFlags.Instance | BindingFlags.Public);
            if (property is null || !property.CanWrite)
                return false;

            var propertyType = Nullable.GetUnderlyingType(property.PropertyType)
                ?? property.PropertyType;
            object convertedValue;
            var trimmedValue = value.Trim();
            if (propertyType == typeof(string))
                convertedValue = value;
            else if (propertyType == typeof(bool) && bool.TryParse(trimmedValue, out var boolValue))
                convertedValue = boolValue;
            else if (propertyType == typeof(int)
                     && int.TryParse(
                         trimmedValue,
                         NumberStyles.Integer,
                         CultureInfo.InvariantCulture,
                         out var intValue))
                convertedValue = intValue;
            else if (propertyType == typeof(double)
                     && double.TryParse(
                         trimmedValue,
                         NumberStyles.Float | NumberStyles.AllowThousands,
                         CultureInfo.InvariantCulture,
                         out var doubleValue))
                convertedValue = doubleValue;
            else if (propertyType.IsEnum
                     && Enum.TryParse(propertyType, trimmedValue, true, out var enumValue))
                convertedValue = enumValue;
            else
                return false;

            property.SetValue(element, convertedValue);
            return true;
        }
        catch (Exception ex)
        {
            LauncherCommon.Log(
                ex,
                $"[Page] 设置主页补丁属性失败：{propertyName}",
                LauncherLogLevel.Developer);
            return false;
        }
    }

    private void ReplacePanelChildren(Panel panel, string childrenXaml)
    {
        var rendered = RuntimeXamlRenderer.RenderFragment(
            PageHelpDetailViewModel.ReplaceArguments(childrenXaml),
            FindResource);
        if (!rendered.Success)
        {
            LauncherCommon.Log(
                new InvalidOperationException(rendered.Error ?? "未知错误"),
                "[Page] 替换主页子内容失败",
                LauncherLogLevel.Developer);
            return;
        }

        // MyCard 的前三个子元素是阴影、背景与标题层；只替换真正的页面内容。
        var firstContentIndex = panel is MyCard ? Math.Min(3, panel.Children.Count) : 0;
        for (var i = panel.Children.Count - 1; i >= firstContentIndex; i--)
            panel.Children.RemoveAt(i);

        foreach (var child in rendered.Controls)
            panel.Children.Add(child);
    }

    private static IEnumerable<Control> FindElementsByTag(Control root, string tag)
    {
        if (root.Tag is { } rootTag
            && string.Equals(rootTag.ToString(), tag, StringComparison.OrdinalIgnoreCase))
            yield return root;

        foreach (var child in root.GetLogicalChildren().OfType<Control>())
        foreach (var element in FindElementsByTag(child, tag))
            yield return element;
    }

    private static string? TryGetString(JsonObject obj, params string[] names)
    {
        foreach (var name in names)
            if (TryGetProperty(obj, name, out var value))
                return value?.ToString();

        return null;
    }

    private static bool TryGetProperty(JsonObject obj, string name, out JsonNode? value)
    {
        foreach (var property in obj)
            if (property.Key.Equals(name, StringComparison.OrdinalIgnoreCase))
            {
                value = property.Value;
                return true;
            }

        value = null;
        return false;
    }

    #endregion
}
