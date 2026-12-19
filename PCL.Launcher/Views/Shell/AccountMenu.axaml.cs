using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using PCL.Core.App;
using PCL.Core.App.Localization;
using PCL.Core.Logging;
using PCL.Core.Minecraft.Profile;
using PCL.Core.Minecraft.Profile.Models;
using PCL.Core.UI;
using PCL.Core.UI.Dialogs;
using PCL.Core.UI.Hints;
using PCL.UI.Controls;
using PCL.UI.Controls.SvgIcon;
using PCL.Views.Pages.Launch;
using SkiaSharp;
using AccountPageKind = PCL.PageLaunchLeftViewModel.LaunchPageKind;

namespace PCL.Views.Shell;

/// <summary>
/// 头像入口的全尺寸账户与皮肤中心。布局和皮肤选择器参考 Modrinth 桌面端的 Minecraft 账户卡片与
/// Skins 页面；账户、登录、皮肤上传和披风全部复用 PCL 的原生服务与页面。
/// </summary>
public partial class AccountMenu : UserControl
{
    private static readonly string[] OfficialSkins =
    [
        "Steve", "Alex", "Ari", "Efe", "Kai", "Makena", "Noor", "Sunny", "Zuri"
    ];

    private readonly Dictionary<AccountPageKind, Control> _loginPages = [];
    private readonly List<SkinCard> _skinCards = [];
    private readonly PageLoginProfileViewModel _profileList = new();
    private readonly PageLoginProfileSkinViewModel _profileSkin = new();
    private AccountPageKind _loginKind = AccountPageKind.None;
    private bool _officialTab;
    private bool _applyingSkin;
    private int _avatarRevision;
    private int _skinRevision;
    private int _capeRevision;
    private string? _currentSkinAddress;
    private string? _previewAddress;

    public AccountMenu()
    {
        InitializeComponent();
        Current = this;

        BtnCloseAccount.Click += (_, _) => Close();
        BtnLoginBack.Click += (_, _) => ExitLoginView();
        BtnCreateSkin.Click += (_, _) => _ = ImportSkinAsync();
        BtnApplySkin.Click += (_, _) => _ = ApplyPreviewAsync();
        BtnChangeSkin.Click += (_, _) => _ = ChangeSkinAsync();
        BtnChangeCape.Click += (_, _) => _ = ChangeCapeAsync();
        BtnSaveSkin.Click += (_, _) => _ = SaveCurrentSkinAsync();
        BtnRefreshSkin.Click += (_, _) => _ = RefreshPreviewAsync();
        BtnTabSaved.Click += (_, _) => SwitchTab(false);
        BtnTabOfficial.Click += (_, _) => SwitchTab(true);
        BtnAddMicrosoft.Click += (_, _) => BeginCreate(AccountPageKind.Ms);
        BtnAddOffline.Click += (_, _) => BeginCreate(AccountPageKind.Offline);
        BtnAddAuth.Click += (_, _) => _ = BeginCreateAuthAsync();
        KeyDown += (_, e) =>
        {
            if (!IsVisible || e.Key != Key.Escape || PanLoginHost.IsVisible) return;
            Close();
            e.Handled = true;
        };
        AttachedToVisualTree += (_, _) => Subscribe();
        DetachedFromVisualTree += (_, _) => Unsubscribe();
        FileDragHandler.AuthlibServerDropped += OnAuthlibServerDropped;
        Loaded += (_, _) => _ = ReloadAccountsAsync();
    }

    public static AccountMenu? Current { get; private set; }

    private static string SkinLibraryFolder => Path.Combine(Paths.Data, "Skins");

    /// <summary>从左上角头像打开账户中心。</summary>
    public void Open()
    {
        IsVisible = true;
        PanLoginHost.IsVisible = false;
        _loginKind = AccountPageKind.None;
        _avatarRevision++;
        _skinRevision++;
        _ = ReloadAccountsAsync();
        _ = LoadCurrentSkinAsync();
        Dispatcher.UIThread.Post(() => Focus(), DispatcherPriority.Input);
    }

    public void Close()
    {
        if (!IsVisible) return;
        IsVisible = false;
        PanLoginHost.IsVisible = false;
        _loginKind = AccountPageKind.None;
    }

    private void Subscribe()
    {
        ProfileService.CurrentChanged -= OnProfileChanged;
        ProfileService.CurrentChanged += OnProfileChanged;
        MicrosoftProfileUi.ProfileChanged -= OnExternalProfileChanged;
        MicrosoftProfileUi.ProfileChanged += OnExternalProfileChanged;
        LocalizationService.LanguageChanged -= OnLanguageChanged;
        LocalizationService.LanguageChanged += OnLanguageChanged;
    }

    private void Unsubscribe()
    {
        ProfileService.CurrentChanged -= OnProfileChanged;
        MicrosoftProfileUi.ProfileChanged -= OnExternalProfileChanged;
        LocalizationService.LanguageChanged -= OnLanguageChanged;
    }

    private void OnProfileChanged()
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(OnProfileChanged);
            return;
        }
        if (!IsVisible) return;
        _avatarRevision++;
        _skinRevision++;
        _ = ReloadAccountsAsync();
        _ = LoadCurrentSkinAsync();
    }

    private void OnExternalProfileChanged() => OnProfileChanged();

    private void OnLanguageChanged()
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(OnLanguageChanged);
            return;
        }
        if (!IsVisible) return;
        _ = ReloadAccountsAsync();
        RebuildSkinCards();
    }

    // ---------------------------------------------------------------------
    // 原生账户列表
    // ---------------------------------------------------------------------

    private async Task ReloadAccountsAsync()
    {
        if (!ProfileService.IsLoaded)
        {
            try
            {
                await Task.Run(ProfileService.Load);
            }
            catch (Exception ex)
            {
                LogWrapper.Warn(ex, "Account", "加载账户列表失败");
            }
        }

        if (!Dispatcher.UIThread.CheckAccess())
        {
            await Dispatcher.UIThread.InvokeAsync(ReloadAccountsAsync);
            return;
        }

        var profiles = ProfileService.Profiles.ToList();
        var current = ProfileService.Current;
        LabAccountCount.Text = Lang.Text("Account.Center.Count", profiles.Count);
        LabSelectedName.Text = current?.UserName ?? Lang.Text("Account.Center.NoAccount");
        LabSelectedType.Text = current is null
            ? Lang.Text("Account.Center.NoAccount.Hint")
            : LaunchLoginHelper.GetProfileInfo(current);
        if (current is null)
        {
            ImgSelectedAvatar.Source = null;
            ImgSelectedAvatar.IsVisible = false;
            IconSelectedFallback.IsVisible = true;
        }
        else
        {
            _ = LoadAvatarAsync(current, ImgSelectedAvatar, IconSelectedFallback, _avatarRevision);
        }

        PanAccounts.Children.Clear();
        PanNoAccounts.IsVisible = profiles.Count == 0;
        foreach (var profile in profiles)
            PanAccounts.Children.Add(CreateAccountRow(profile, ReferenceEquals(profile, current)));
    }

    private Border CreateAccountRow(McProfile profile, bool selected)
    {
        var row = new Border
        {
            Padding = new Thickness(0),
            CornerRadius = ResourceCorner("MaterialCornerControl", new CornerRadius(9d)),
            BorderThickness = new Thickness(1),
            BorderBrush = Brushes.Transparent
        };
        row.Classes.Add("account-list-row");
        row.Classes.Set("selected", selected);

        var layout = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,32,32"),
            ColumnSpacing = 2
        };

        var selectButton = new Button
        {
            Padding = new Thickness(4, 6),
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            HorizontalContentAlignment = HorizontalAlignment.Stretch
        };
        selectButton.Classes.Add("account-row");

        var selectContent = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("22,30,*"),
            ColumnSpacing = 6
        };
        var radio = new SvgIcon
        {
            Icon = selected ? "lucide/circle-check" : "lucide/circle",
            Width = 18d,
            Height = 18d,
            VerticalAlignment = VerticalAlignment.Center,
            IconBrush = ResourceBrush(selected ? "MaterialBrushPrimary" : "MaterialBrushOnSurfaceVariant")
        };
        selectContent.Children.Add(radio);

        var avatarHost = new Grid
        {
            Width = 28d,
            Height = 28d,
            VerticalAlignment = VerticalAlignment.Center
        };
        var fallback = new SvgIcon
        {
            Icon = "lucide/user-round",
            Width = 17d,
            Height = 17d,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            IconBrush = ResourceBrush("MaterialBrushOnSurfaceVariant")
        };
        var avatar = new Image
        {
            Width = 28d,
            Height = 28d,
            Stretch = Stretch.Uniform,
            IsVisible = false
        };
        RenderOptions.SetBitmapInterpolationMode(avatar, BitmapInterpolationMode.None);
        avatarHost.Children.Add(fallback);
        avatarHost.Children.Add(avatar);
        Grid.SetColumn(avatarHost, 1);
        selectContent.Children.Add(avatarHost);

        var name = new TextBlock
        {
            Text = profile.UserName,
            FontSize = 13d,
            FontWeight = selected ? FontWeight.SemiBold : FontWeight.Normal,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        name.Bind(
            TextBlock.ForegroundProperty,
            new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension(
                selected ? "MaterialBrushOnSurface" : "MaterialBrushOnSurfaceVariant"));
        Grid.SetColumn(name, 2);
        selectContent.Children.Add(name);
        selectButton.Content = selectContent;
        selectButton.Click += (_, _) => SelectProfile(profile);
        layout.Children.Add(selectButton);
        _ = LoadAvatarAsync(profile, avatar, fallback, 0);

        var edit = new MyIconButton
        {
            Width = 28d,
            Height = 28d,
            VerticalAlignment = VerticalAlignment.Center,
            SvgIcon = "lucide/pencil"
        };
        edit.SetLocalizedValue(ToolTip.TipProperty, "Account.Center.EditAccount");
        edit.Click += (_, _) => OpenEditProfileMenu(profile, edit);
        Grid.SetColumn(edit, 1);
        layout.Children.Add(edit);

        var delete = new MyIconButton
        {
            Width = 28d,
            Height = 28d,
            VerticalAlignment = VerticalAlignment.Center,
            SvgIcon = "lucide/trash-2"
        };
        delete.SetLocalizedValue(ToolTip.TipProperty, "Account.Center.RemoveAccount");
        delete.Click += (_, _) => _ = DeleteProfileAsync(profile);
        Grid.SetColumn(delete, 2);
        layout.Children.Add(delete);

        row.Child = layout;
        return row;
    }

    private void SelectProfile(McProfile profile)
    {
        if (!ReferenceEquals(ProfileService.Current, profile))
            ProfileService.Select(profile);
        if (PanLoginHost.IsVisible)
            ExitLoginView();
    }

    private async Task DeleteProfileAsync(McProfile profile)
    {
        try
        {
            await _profileList.DeleteProfileAsync(new ProfileItem(profile));
        }
        catch (Exception ex)
        {
            LogWrapper.Warn(ex, "Account", "删除账户失败");
            HintService.Show(Hints.Error(Lang.Text("Launch.Account.Profile.Error.Write")));
        }
    }

    private void OpenEditProfileMenu(McProfile profile, Control anchor)
    {
        SelectProfile(profile);
        if (profile.ProfileType == ProfileType.Offline)
        {
            LaunchLoginHelper.EditOfflineUuid(profile);
            return;
        }

        if (profile.ProfileType is ProfileType.Authlib or ProfileType.YggdrasilConnect)
        {
            _profileSkin.EditPasswordCommand.Execute(null);
            return;
        }

        var items = new List<MyMenuItem>();
        var name = new MyMenuItem { SvgIcon = "lucide/user-pen" };
        name.SetLocalizedValue(MenuItem.HeaderProperty, "Launch.Account.ProfileSkin.EditUsername");
        name.Click += (_, _) => _profileSkin.EditUserNameCommand.Execute(null);
        items.Add(name);
        var password = new MyMenuItem { SvgIcon = "lucide/key-round" };
        password.SetLocalizedValue(MenuItem.HeaderProperty, "Launch.Account.ProfileSkin.EditPassword");
        password.Click += (_, _) => _profileSkin.EditPasswordCommand.Execute(null);
        items.Add(password);
        new ContextMenu { ItemsSource = items }.Open(anchor);
    }

    private async Task LoadAvatarAsync(
        McProfile profile,
        Image target,
        SvgIcon fallback,
        int revision)
    {
        try
        {
            string address;
            if (profile.ProfileType == ProfileType.Offline)
                address = LaunchLoginHelper.GetOfflineSkinAddress(profile.Uuid);
            else
                address = await LaunchLoginHelper.GetOnlineSkinAddressAsync(profile);
            var path = SidebarNavigation.EnsureHead(address);
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) path = null;
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (revision != 0 && revision != _avatarRevision) return;
                if (path is null) return;
                try
                {
                    target.Source = new Bitmap(path);
                    target.IsVisible = true;
                    fallback.IsVisible = false;
                }
                catch (Exception ex)
                {
                    LogWrapper.Debug(ex, "Account", $"读取账户头像失败：{profile.UserName}");
                }
            });
        }
        catch (Exception ex)
        {
            LogWrapper.Debug(ex, "Account", $"刷新账户头像失败：{profile.UserName}");
        }
    }

    // ---------------------------------------------------------------------
    // 原生登录 / 新建账户
    // ---------------------------------------------------------------------

    private void BeginCreate(AccountPageKind kind)
    {
        ProfileService.IsCreatingProfile = true;
        ShowLoginPage(kind);
    }

    private async Task BeginCreateAuthAsync()
    {
        var dialog = await DialogService.Instance.ShowAsync(
            new AuthServerDialogRequest
            {
                Title = Lang.Text("Launch.Account.Auth.SelectServer"),
                DefaultServer = "https://littleskin.cn/api/yggdrasil",
                Presets = new Dictionary<string, string>
                {
                    [Lang.Text("Launch.Account.Auth.Preset.LittleSkin")] = "https://littleskin.cn/api/yggdrasil",
                    [Lang.Text("Common.Option.Customize")] = ""
                },
                Buttons = DialogButtons.OkCancel,
                HighLight = false
            });
        var server = dialog.IsConfirmed ? dialog.InputText?.Trim() ?? "" : "";
        if (string.IsNullOrWhiteSpace(server)) return;
        ProfileService.IsCreatingProfile = true;
        PageLoginAuth.PendingAuthServer = server;
        ShowLoginPage(AccountPageKind.Auth);
    }

    private AccountPageKind ResolveKind(GameLaunch.McLoginType targetLoginType)
    {
        return targetLoginType switch
        {
            GameLaunch.McLoginType.Ms => AccountPageKind.Ms,
            GameLaunch.McLoginType.Auth => AccountPageKind.Auth,
            GameLaunch.McLoginType.Legacy => AccountPageKind.Offline,
            _ => AccountPageKind.Profile
        };
    }

    private Control GetLoginPage(AccountPageKind kind)
    {
        if (_loginPages.TryGetValue(kind, out var existing))
            return existing;

        Control page = kind switch
        {
            AccountPageKind.Auth => new PageLoginAuth(),
            AccountPageKind.Ms => new PageLoginMs(),
            AccountPageKind.Profile => new PageLoginProfile(),
            AccountPageKind.Offline => new PageLoginOffline(),
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "登录页面种类无效")
        };

        if (page is ILoginPage_Bindable bindable)
        {
            bindable.BackRequested += ExitLoginView;
            bindable.LoginTypeRequested += type => ShowLoginPage(ResolveKind(type));
            bindable.RefreshRequested += OnLoginCompleted;
        }
        _loginPages.Add(kind, page);
        return page;
    }

    private void ShowLoginPage(AccountPageKind kind)
    {
        try
        {
            var page = GetLoginPage(kind);
            _loginKind = kind;
            PanLoginPage.Children.Clear();
            PanLoginPage.Children.Add(page);
            LabLoginTitle.Text = Lang.Text(kind switch
            {
                AccountPageKind.Auth => "Account.Center.AddAuth",
                AccountPageKind.Offline => "Account.Center.AddOffline",
                _ => "Account.Center.AddMicrosoft"
            });
            PanLoginHost.IsVisible = true;
            (page as ILoginPage)?.Reload();
        }
        catch (Exception ex)
        {
            LogWrapper.Warn(ex, "Account", "打开账户登录页面失败");
            HintService.Show(Hints.Error(Lang.Text("Launch.Account.Profile.Error.Read")));
        }
    }

    private void ExitLoginView()
    {
        ProfileService.IsCreatingProfile = false;
        PanLoginHost.IsVisible = false;
        _loginKind = AccountPageKind.None;
        _ = ReloadAccountsAsync();
        _ = LoadCurrentSkinAsync();
    }

    private void OnLoginCompleted()
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(OnLoginCompleted);
            return;
        }
        ExitLoginView();
    }

    private void OnAuthlibServerDropped(string server)
    {
        if (string.IsNullOrWhiteSpace(server)) return;
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => OnAuthlibServerDropped(server));
            return;
        }
        if (!IsVisible) Open();
        ProfileService.IsCreatingProfile = true;
        PageLoginAuth.PendingAuthServer = server;
        ShowLoginPage(AccountPageKind.Auth);
    }

    // ---------------------------------------------------------------------
    // 皮肤选择器：真实皮肤预览、本地皮肤库和官方皮肤
    // ---------------------------------------------------------------------

    private async Task LoadCurrentSkinAsync()
    {
        var revision = Interlocked.Increment(ref _skinRevision);
        var capeRevision = Interlocked.Increment(ref _capeRevision);
        var profile = ProfileService.Current;
        string address;
        if (profile is null)
        {
            address = $"{LauncherPaths.ImageRoot}Skins/Steve.png";
            _currentSkinAddress = null;
            _previewAddress = address;
            LabPreviewName.Text = Lang.Text("Account.Center.NoAccount");
            await SkinPreview.SetCapeAsync(null);
        }
        else
        {
            if (profile.ProfileType == ProfileType.Microsoft)
                _ = RefreshCapeAsync(profile, capeRevision);
            else
                await SkinPreview.SetCapeAsync(null);
            address = await ResolveSkinAddressAsync(profile);
            if (revision != Volatile.Read(ref _skinRevision)) return;
            _currentSkinAddress = address;
            _previewAddress = address;
            LabPreviewName.Text = profile.UserName;
        }

        if (!Dispatcher.UIThread.CheckAccess())
        {
            await Dispatcher.UIThread.InvokeAsync(() => LoadCurrentSkinAsync());
            return;
        }
        await SkinPreview.SetSkinAsync(address);
        if (revision != Volatile.Read(ref _skinRevision)) return;
        RebuildSkinCards();
    }

    /// <summary>
    /// 先显示本地缓存的激活披风，再向 Microsoft Services 确认最新状态并刷新原图缓存。
    /// 这样打开皮肤选择器时披风不会等待网络才出现，切换披风后也能立即更新 3D 预览。
    /// </summary>
    private async Task RefreshCapeAsync(McProfile profile, int revision)
    {
        if (revision != Volatile.Read(ref _capeRevision)) return;
        var cachePath = MicrosoftProfileUi.GetActiveCapeCachePath(profile);
        var cached = File.Exists(cachePath) ? cachePath : null;
        await SkinPreview.SetCapeAsync(cached);
        if (revision != Volatile.Read(ref _capeRevision)) return;

        var latest = await MicrosoftProfileUi.RefreshActiveCapeCacheAsync(profile);
        if (revision != Volatile.Read(ref _capeRevision)) return;
        // 同一路径的缓存可能刚被新披风覆写，因此只要列表状态发生变化就重新解码一次。
        if (latest is not null || cached is not null)
            await SkinPreview.SetCapeAsync(latest);
    }

    private static async Task<string> ResolveSkinAddressAsync(McProfile profile)
    {
        try
        {
            return profile.ProfileType == ProfileType.Offline
                ? LaunchLoginHelper.GetOfflineSkinAddress(profile.Uuid)
                : await LaunchLoginHelper.GetOnlineSkinAddressAsync(profile);
        }
        catch (Exception ex)
        {
            LogWrapper.Debug(ex, "Account", $"读取皮肤失败，改用离线头像：{profile.UserName}");
            return LaunchLoginHelper.GetOfflineSkinAddress(profile.Uuid);
        }
    }

    private void SwitchTab(bool official)
    {
        _officialTab = official;
        BtnTabSaved.Classes.Set("selected", !official);
        BtnTabOfficial.Classes.Set("selected", official);
        RebuildSkinCards();
    }

    private void RebuildSkinCards()
    {
        if (!IsLoaded && PanSkins is null) return;
        PanSkins.Children.Clear();
        _skinCards.Clear();
        if (_officialTab)
        {
            foreach (var name in OfficialSkins)
                AddSkinCard(name, $"{LauncherPaths.ImageRoot}Skins/{name}.png");
        }
        else
        {
            if (_currentSkinAddress is not null)
                AddSkinCard(Lang.Text("Account.Center.CurrentSkin"), _currentSkinAddress);
            try
            {
                if (Directory.Exists(SkinLibraryFolder))
                {
                    foreach (var file in Directory
                                 .EnumerateFiles(SkinLibraryFolder, "*.png")
                                 .OrderByDescending(File.GetLastWriteTimeUtc))
                        AddSkinCard(Path.GetFileNameWithoutExtension(file), file);
                }
            }
            catch (Exception ex)
            {
                LogWrapper.Debug(ex, "Account", "枚举本地皮肤库失败");
            }
        }
        AddImportTile();
        RefreshSkinSelection();
    }

    private void AddSkinCard(string title, string address)
    {
        var preview = new SkinPreview3D
        {
            Interactive = false,
            InitialYaw = 0d,
            Height = 112d,
            Margin = new Thickness(3, 3, 3, 0),
            IsHitTestVisible = false
        };
        _ = preview.SetSkinAsync(address);
        var label = new TextBlock
        {
            Text = title,
            FontSize = 12d,
            HorizontalAlignment = HorizontalAlignment.Center,
            TextAlignment = TextAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Margin = new Thickness(6, 0, 6, 8),
            MaxWidth = 100d
        };
        label.Bind(
            TextBlock.ForegroundProperty,
            new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("MaterialBrushOnSurface"));
        var content = new StackPanel();
        content.Children.Add(preview);
        content.Children.Add(label);
        var frame = new Border
        {
            Child = content,
            ClipToBounds = true
        };
        frame.Classes.Add("skin-card-frame");
        var card = new Button { Content = frame };
        card.Classes.Add("skin-card");
        card.Click += (_, _) => SelectPreviewSkin(address);
        PanSkins.Children.Add(card);
        _skinCards.Add(new SkinCard(card, address));
    }

    private void AddImportTile()
    {
        var stack = new StackPanel
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Spacing = 3d
        };
        stack.Children.Add(new SvgIcon
        {
            Icon = "lucide/circle-plus",
            Width = 24d,
            Height = 24d,
            HorizontalAlignment = HorizontalAlignment.Center,
            IconBrush = ResourceBrush("MaterialBrushOnSurfaceVariant"),
            StrokeThickness = 1.7d
        });
        var add = new TextBlock
        {
            Text = Lang.Text("Account.Center.Library.Add"),
            FontSize = 13d,
            FontWeight = FontWeight.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Center
        };
        add.Bind(
            TextBlock.ForegroundProperty,
            new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("MaterialBrushOnSurface"));
        var hint = new TextBlock
        {
            Text = Lang.Text("Account.Center.Library.AddHint"),
            FontSize = 11d,
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            MaxWidth = 82d,
            HorizontalAlignment = HorizontalAlignment.Center
        };
        hint.Bind(
            TextBlock.ForegroundProperty,
            new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("MaterialBrushOnSurfaceVariant"));
        stack.Children.Add(add);
        stack.Children.Add(hint);
        var frame = new Border
        {
            Child = stack,
            BorderBrush = ResourceBrush("MaterialBrushOutline"),
            BorderThickness = new Thickness(1),
            CornerRadius = ResourceCorner("MaterialCornerControl", new CornerRadius(9d)),
            Opacity = 0.78d
        };
        var button = new Button { Content = frame };
        button.Classes.Add("skin-card");
        button.Click += (_, _) => _ = ImportSkinAsync();
        PanSkins.Children.Add(button);
    }

    private void SelectPreviewSkin(string address)
    {
        _previewAddress = address;
        _ = SkinPreview.SetSkinAsync(address);
        RefreshSkinSelection();
    }

    private void RefreshSkinSelection()
    {
        foreach (var card in _skinCards)
            card.Button.Classes.Set(
                "selected",
                string.Equals(card.Address, _previewAddress, StringComparison.OrdinalIgnoreCase));
    }

    private async Task ImportSkinAsync()
    {
        try
        {
            var file = await SystemDialogs.SelectFileAsync(
                Lang.Text("Account.Center.Library.Filter"),
                Lang.Text("Account.Center.Library.SelectTitle"));
            if (string.IsNullOrWhiteSpace(file)) return;
            if (!File.Exists(file))
            {
                HintService.Show(Hints.Error(Lang.Text("Launch.Skin.File.Error")));
                return;
            }

            using (var decoded = SKBitmap.Decode(file))
            {
                if (decoded is null
                    || decoded.Width != 64
                    || decoded.Height is not (32 or 64))
                {
                    HintService.Show(Hints.Error(Lang.Text("Launch.Skin.InvalidSize")));
                    return;
                }
            }

            Directory.CreateDirectory(SkinLibraryFolder);
            var baseName = Path.GetFileNameWithoutExtension(file);
            baseName = string.Concat(baseName.Where(c => !Path.GetInvalidFileNameChars().Contains(c))).Trim();
            if (string.IsNullOrWhiteSpace(baseName)) baseName = "Skin";
            var destination = Path.Combine(SkinLibraryFolder, baseName + ".png");
            for (var suffix = 2; File.Exists(destination); suffix++)
                destination = Path.Combine(SkinLibraryFolder, $"{baseName}-{suffix}.png");
            File.Copy(file, destination);
            HintService.Show(Hints.Success(Lang.Text("Account.Center.Library.Imported")));
            _officialTab = false;
            BtnTabSaved.Classes.Set("selected", true);
            BtnTabOfficial.Classes.Set("selected", false);
            _previewAddress = destination;
            RebuildSkinCards();
            await SkinPreview.SetSkinAsync(destination);
        }
        catch (Exception ex)
        {
            LogWrapper.Warn(ex, "Account", "导入本地皮肤失败");
            HintService.Show(Hints.Error(Lang.Text("Launch.Skin.File.Error")));
        }
    }

    private async Task ApplyPreviewAsync()
    {
        if (_applyingSkin) return;
        var profile = ProfileService.Current;
        if (profile is null || profile.ProfileType != ProfileType.Microsoft)
        {
            HintService.Show(Hints.Warning(Lang.Text("Account.Center.ApplyNeedsMicrosoft")));
            return;
        }
        if (string.IsNullOrWhiteSpace(_previewAddress)) return;

        _applyingSkin = true;
        BtnApplySkin.IsEnabled = false;
        try
        {
            var file = await MaterializeSkinAsync(_previewAddress);
            if (string.IsNullOrWhiteSpace(file)) return;
            await MicrosoftProfileUi.ApplySkinFileAsync(profile, file);
            await LoadCurrentSkinAsync();
        }
        catch (Exception ex)
        {
            LogWrapper.Warn(ex, "Account", "应用预览皮肤失败");
            HintService.Show(Hints.Error(Lang.Text("Launch.Account.Profile.Error.ChangeSkin")));
        }
        finally
        {
            _applyingSkin = false;
            BtnApplySkin.IsEnabled = true;
        }
    }

    private static async Task<string?> MaterializeSkinAsync(string address)
    {
        if (!address.StartsWith("avares://", StringComparison.OrdinalIgnoreCase))
            return File.Exists(address) ? address : null;
        var folder = Path.Combine(LauncherPaths.Temp, "Cache", "Skin", "Apply");
        Directory.CreateDirectory(folder);
        var target = Path.Combine(folder, LauncherCommon.GetHash(address) + ".png");
        await using var source = AssetLoader.Open(new Uri(address, UriKind.Absolute));
        await using var destination = File.Create(target);
        await source.CopyToAsync(destination);
        return target;
    }

    private async Task ChangeSkinAsync()
    {
        if (ProfileService.Current is not { } profile) return;
        if (profile.ProfileType == ProfileType.Microsoft)
        {
            await MicrosoftProfileUi.ChangeSkinAsync(profile);
            await LoadCurrentSkinAsync();
            return;
        }
        await _profileSkin.ReloadAsync();
        _profileSkin.ChangeSkinCommand.Execute(null);
    }

    private async Task ChangeCapeAsync()
    {
        if (ProfileService.Current is not { } profile) return;
        if (profile.ProfileType == ProfileType.Microsoft)
        {
            await MicrosoftProfileUi.ChangeCapeAsync(profile);
            await LoadCurrentSkinAsync();
            return;
        }
        await _profileSkin.ReloadAsync();
        _profileSkin.ChangeCapeCommand.Execute(null);
    }

    private async Task SaveCurrentSkinAsync()
    {
        try
        {
            var address = _currentSkinAddress;
            if (string.IsNullOrWhiteSpace(address))
            {
                HintService.Show(Hints.Error(Lang.Text("Launch.Skin.Fetching")));
                return;
            }
            var saver = new MySkinViewModel { Address = address };
            await saver.SaveSkinAsync();
        }
        catch (Exception ex)
        {
            LogWrapper.Warn(ex, "Account", "保存当前皮肤失败");
        }
    }

    private async Task RefreshPreviewAsync()
    {
        if (string.IsNullOrWhiteSpace(_previewAddress)) return;
        await SkinPreview.SetSkinAsync(_previewAddress);
        if (string.Equals(_previewAddress, _currentSkinAddress, StringComparison.OrdinalIgnoreCase))
        {
            var profile = ProfileService.Current;
            if (profile is not null)
                _ = LoadAvatarAsync(profile, ImgSelectedAvatar, IconSelectedFallback, _avatarRevision);
        }
    }

    private IBrush ResourceBrush(string key)
    {
        return this.TryFindResource(key, out var resource) && resource is IBrush brush
            ? brush
            : Brushes.Gray;
    }

    private static CornerRadius ResourceCorner(string key, CornerRadius fallback)
    {
        return Application.Current is { } app
               && app.TryFindResource(key, out var resource)
               && resource is CornerRadius radius
            ? radius
            : fallback;
    }

    private readonly record struct SkinCard(Button Button, string Address);
}
