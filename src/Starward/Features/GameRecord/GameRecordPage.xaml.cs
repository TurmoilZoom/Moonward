using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Navigation;
using Starward.Core;
using Starward.Core.GameRecord;
using Starward.Features.GameLauncher;
using Starward.Features.GameRecord.Account;
using Starward.Features.Notification;
using Starward.Features.GameRecord.ActivityCalendar;
using Starward.Features.GameRecord.Genshin;
using Starward.Features.GameRecord.SignIn;
using Starward.Features.GameRecord.StarRail;
using Starward.Features.GameRecord.ZZZ;
using Starward.Controls;
using Starward.Features.ViewHost;
using Starward.Frameworks;
using Starward.Helpers;
using Starward.Language;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;


namespace Starward.Features.GameRecord;

public sealed partial class GameRecordPage : PageBase
{
    /// <summary>
    /// 米游社/ HoYoLAB 工具箱主页面（GameRecordPage），负责角色管理、左侧功能导航（战绩/月报等）以及子页面的容器。
    /// </summary>

    private readonly ILogger<GameRecordPage> _logger = AppConfig.GetLogger<GameRecordPage>();

    private readonly GameRecordService _gameRecordService = AppConfig.GetService<GameRecordService>();

    private readonly AutoSignInService _autoSignInService = AppConfig.GetService<AutoSignInService>();

    /// <summary>
    /// 提供与设置页相同的流体导航悬停/按压动画效果（高亮条弹簧跟随、文字偏移、物理按压反馈）。
    /// </summary>
    private readonly FluidNavigationViewHoverEffect _navHoverEffect = new();



    private ActivityCalendarTarget? _calendarTarget;


    public GameRecordPage()
    {
        this.InitializeComponent();
        // NavigationView Left 模式默认展开；若上次收起，须在首次布局前关掉，避免先闪一整栏再收。
        ApplyToolboxPaneState();
    }




    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        _calendarTarget = e.Parameter as ActivityCalendarTarget;
        if (_calendarTarget is { } calendar)
        {
            CurrentGameBiz = calendar.Biz;
            CurrentGameId = Core.HoYoPlay.GameId.FromGameBiz(calendar.Biz)!;
        }

        // 将 B 服（bilibili）映射为国服，便于统一使用 HyperionClient 及国服逻辑。
        CurrentGameBiz = CurrentGameBiz.Value switch
        {
            GameBiz.hk4e_bilibili => GameBiz.hk4e_cn,
            GameBiz.hkrpg_bilibili => GameBiz.hkrpg_cn,
            GameBiz.nap_bilibili => GameBiz.nap_cn,
            _ => CurrentGameBiz,
        };

        // 根据区服选择客户端：国内用 HyperionClient，国际用 HoyolabClient。
        _gameRecordService.IsHoyolab = CurrentGameBiz.IsGlobalServer();

        _gameRecordService.Language = System.Globalization.CultureInfo.CurrentUICulture.Name;
        InitializeNavigationViewItemVisibility();

        // 国服：短信验证码登录；国际服无 passport 短信，提供账号密码登录
        var captchaVisible = _gameRecordService.IsHoyolab ? Visibility.Collapsed : Visibility.Visible;
        var passwordLoginVisible = _gameRecordService.IsHoyolab ? Visibility.Visible : Visibility.Collapsed;
        if (MenuFlyoutItem_PasswordLogin_1 is not null)
        {
            MenuFlyoutItem_PasswordLogin_1.Visibility = passwordLoginVisible;
        }
        if (MenuFlyoutItem_PasswordLogin_2 is not null)
        {
            MenuFlyoutItem_PasswordLogin_2.Visibility = passwordLoginVisible;
        }
        if (MenuFlyoutItem_CaptchaLogin_1 is not null)
        {
            MenuFlyoutItem_CaptchaLogin_1.Visibility = captchaVisible;
        }
        if (MenuFlyoutItem_CaptchaLogin_2 is not null)
        {
            MenuFlyoutItem_CaptchaLogin_2.Visibility = captchaVisible;
        }
    }




    protected override async void OnLoaded()
    {
        // 附加与「设置」页一致的流体导航动画效果（必须在 Loaded 后，视觉树就绪）。
        _navHoverEffect.Attach(NavigationView_Toolbox, NavIndicatorHost, _logger);

        // 模板应用后可能把 Pane 打回默认展开，再同步一次上次收起/展开状态。
        ApplyToolboxPaneState();

        // 注册跨组件消息：角色变更时刷新列表，验证账号时弹出战绩窗口。
        WeakReferenceMessenger.Default.Register<GameRecordRoleChangedMessage>(this, (r, m) =>
        {
            LoadGameRoles(m.GameRole);
        });
        WeakReferenceMessenger.Default.Register<GameRecordVerifyAccountMessage>(this, (r, m) =>
        {
            // 优先当前页选中角色，避免多账号时打开错误战绩页
            GameRecordAccountRecovery.RequestVerifyAccount(CurrentGameBiz, CurrentRole);
        });
        WeakReferenceMessenger.Default.Register<GameRecordOpenLoginMessage>(this, (r, m) =>
        {
            // 仅打开登录，不消费 PendingOpenLogin（该标志专供跨页导航后 OnLoaded 使用，避免旧实例抢消费）
            OpenLoginForRecovery();
        });
        // 须在注册消息之后再标记存活，保证「已在工具箱」路径发出的 OpenLogin 消息能被收到
        GameRecordAccountRecovery.SetGameRecordPageAlive(true);

        await Task.Delay(16);
        if (!IsLoaded)
        {
            return;
        }
        NavigateTo(typeof(BlankPage));

        // 先进行免责声明检查（仅首次），通过后才加载角色、更新设备指纹并导航到默认月报页。
        if (await CheckAgreementAsync())
        {
            var target = _calendarTarget;
            _calendarTarget = null;
            LoadGameRoles(requestedUid: target?.Uid);
            await UpdateDeviceInfoAsync();
            if (!IsLoaded)
            {
                return;
            }
            if (target is not null && CurrentRole?.Uid == target.Uid)
            {
                NavigationView_Toolbox.SelectedItem = NavigationViewItem_ActivityCalendar;
                NavigateTo(typeof(ActivityCalendarPage), new ActivityCalendarSelection(CurrentRole, target.Batch), force_navigate: true);
            }
            else
            {
                if (target is not null)
                {
                    InAppToast.MainWindow?.Warning(Lang.ActivityReminder_RoleUnavailable);
                }
                NavigateToDefaultPage();
            }
            // 首次打开某游戏工具箱且无该游戏角色时，自动刷新一次已登录账号，补上之后才接入支持的游戏（如星布谷地）。
            // 放在导航之后：要逐个账号请求，多账号或 Cookie 过期时可能耗时数秒，不能让右侧一直空白
            await RefreshGameRolesOnFirstOpenIfNeededAsync();
            await RefreshGameRoleHeadIconSilentlyAsync();
        }

        // 从抽卡页等非战绩页触发「重新登录」：新页 Loaded 后消费挂起标志并打开登录
        if (GameRecordAccountRecovery.ConsumePendingOpenLogin())
        {
            OpenLoginForRecovery();
        }
    }



    protected override void OnUnloaded()
    {
        // 先取消存活标记，避免卸载过程中 RequestOpenLogin 误判「已在工具箱」而只发消息
        GameRecordAccountRecovery.SetGameRecordPageAlive(false);
        WeakReferenceMessenger.Default.UnregisterAll(this);
        NavigationViewItem_BattleChronicle.Tapped -= NavigationViewItem_BattleChronicle_Tapped;
        _navHoverEffect.Detach();
        CurrentRole = null;
        GameRoleGroups = null!;
        _battleChronicleWindow = null;
    }




    /// <summary>
    /// 检查是否已接受米游社工具箱免责声明。
    /// 首次使用时弹出对话框（Accept 按钮带 5 秒倒计时），拒绝则跳转回启动器页面。
    /// </summary>
    /// <returns>是否允许继续加载工具箱内容。</returns>
    private async Task<bool> CheckAgreementAsync()
    {
        try
        {
            if (!AppConfig.AcceptHoyolabToolboxAgreement)
            {
                var dialog = new ContentDialog
                {
                    Title = Lang.Common_Disclaimer,
                    Content = Lang.HoyolabToolboxPage_DisclaimerContent,
                    PrimaryButtonText = Lang.Common_Accept + " (5s)",
                    SecondaryButtonText = Lang.Common_Reject,
                    IsPrimaryButtonEnabled = false,
                    DefaultButton = ContentDialogButton.Secondary,
                    XamlRoot = this.XamlRoot,
                };
                var resultTask = dialog.ShowAsync();
                bool cancel = false;

                // 实现 5 秒倒计时：每 0.1s 检查一次对话框是否被关闭，防止用户提前操作。
                for (int i = 0; i < 5; i++)
                {
                    for (int j = 0; j < 10; j++)
                    {
                        await Task.Delay(100);
                        if (resultTask.Status is Windows.Foundation.AsyncStatus.Completed)
                        {
                            cancel = true;
                            break;
                        }
                    }
                    if (cancel)
                    {
                        break;
                    }
                    dialog.PrimaryButtonText = Lang.Common_Accept + $" ({4 - i}s)";
                }

                dialog.PrimaryButtonText = Lang.Common_Accept;
                dialog.IsPrimaryButtonEnabled = true;
                var result = await resultTask;

                if (result is ContentDialogResult.Primary)
                {
                    AppConfig.AcceptHoyolabToolboxAgreement = true;
                }
                else
                {
                    // 拒绝或关闭 → 返回启动器页面，不进入工具箱。
                    WeakReferenceMessenger.Default.Send(new MainViewNavigateMessage(typeof(GameLauncherPage)));
                    return false;
                }
            }
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Check agreement.");
            return false;
        }
    }




    #region Navigation Style


    /// <summary>
    /// 控制左侧工具箱面板内容区域的边距（展开时收紧，收起时留空）。
    /// </summary>
    public Thickness NavigationViewItemContentMargin { get; set => SetProperty(ref field, value); } = new Thickness(-2, 0, 0, 0);


    /// <summary>
    /// 点击宽头像区域 → 收起左侧面板（节省空间）。
    /// </summary>
    private void Grid_Avatar_1_Tapped(object sender, Microsoft.UI.Xaml.Input.TappedRoutedEventArgs e)
    {
        CloseNavigationViewPane();
    }


    /// <summary>
    /// 点击窄头像 → 展开左侧面板（显示角色列表和功能菜单）。
    /// </summary>
    private void Border_Avatar_2_Tapped(object sender, Microsoft.UI.Xaml.Input.TappedRoutedEventArgs e)
    {
        OpenNavigationViewPane();
    }


    /// <summary>
    /// 按设置恢复工具箱左侧面板展开/收起，须在首次绘制前调用以免闪一下。
    /// 内部 Open/Close 会把状态回写设置；此处读写同值（写同值不落库），重复调用无副作用。
    /// </summary>
    private void ApplyToolboxPaneState()
    {
        if (AppConfig.HoyolabToolboxPaneOpen)
        {
            OpenNavigationViewPane();
        }
        else
        {
            CloseNavigationViewPane();
        }
    }


    /// <summary>
    /// 展开工具箱左侧面板，并持久化状态。
    /// </summary>
    private void OpenNavigationViewPane()
    {
        NavigationViewItemContentMargin = new Thickness(-2, 0, 0, 0);
        NavigationView_Toolbox.IsPaneOpen = true;
        Grid_Avatar_1.Visibility = Visibility.Visible;
        Border_Avatar_2.Visibility = Visibility.Collapsed;
        AppConfig.HoyolabToolboxPaneOpen = true;
    }


    /// <summary>
    /// 收起工具箱左侧面板，并持久化状态到设置。
    /// </summary>
    private void CloseNavigationViewPane()
    {
        NavigationViewItemContentMargin = new Thickness(2, 0, 0, 0);
        NavigationView_Toolbox.IsPaneOpen = false;
        Grid_Avatar_1.Visibility = Visibility.Collapsed;
        Border_Avatar_2.Visibility = Visibility.Visible;
        AppConfig.HoyolabToolboxPaneOpen = false;
    }


    /// <summary>
    /// 根据当前游戏显示对应的左侧工具箱菜单项（战绩 + 各游戏专属月报/札记等），并设置对应战绩图片与活动日历图标。
    /// </summary>
    private void InitializeNavigationViewItemVisibility()
    {
        // 战绩入口文案按游戏区分：星布谷地叫「星球名片」，其余游戏叫「战绩」
        TextBlock_BattleChronicle.Text = CurrentGameBiz.Game is GameBiz.hyg ? Lang.HoyolabToolboxPage_PlanetCard : Lang.HoyolabToolboxPage_BattleChronicle;
        if (CurrentGameBiz.Game is GameBiz.bh3)
        {
            NavigationViewItem_BattleChronicle.Visibility = Visibility.Visible;
            // 崩坏3战绩图片（背景图）
            Image_BattleChronicle.Source = new BitmapImage(new("ms-appx:///Assets/Image/4d94fbd5ff63c8b4344876ce21e04d10_2581928258151711511.png"));
        }
        else if (CurrentGameBiz.Game is GameBiz.hk4e)
        {
            NavigationViewItem_BattleChronicle.Visibility = Visibility.Visible;
            NavigationViewItem_ActivityCalendar.Visibility = Visibility.Visible;
            NavigationViewItem_TravelersDiary.Visibility = Visibility.Visible;
            NavigationViewItem_SpiralAbyss.Visibility = Visibility.Visible;
            NavigationViewItem_ImaginariumTheater.Visibility = Visibility.Visible;
            NavigationViewItem_StygianOnslaught.Visibility = Visibility.Visible;
            // 原神战绩图片
            Image_BattleChronicle.Source = new BitmapImage(new("ms-appx:///Assets/Image/ced4deac2162690105bbc8baad2b51a3_4109616186965788891.png"));
            Image_ActivityCalendar.Source = new BitmapImage(new("ms-appx:///static/hk4e_activity_calendar.png"));
        }
        else if (CurrentGameBiz.Game is GameBiz.hkrpg)
        {
            NavigationViewItem_BattleChronicle.Visibility = Visibility.Visible;
            NavigationViewItem_ActivityCalendar.Visibility = Visibility.Visible;
            NavigationViewItem_TrailblazeMonthlyCalendar.Visibility = Visibility.Visible;
            NavigationViewItem_SimulatedUniverse.Visibility = Visibility.Visible;
            NavigationViewItem_ForgottenHall.Visibility = Visibility.Visible;
            NavigationViewItem_PureFiction.Visibility = Visibility.Visible;
            NavigationViewItem_ApocalypticShadow.Visibility = Visibility.Visible;
            NavigationViewItem_ChallengePeak.Visibility = Visibility.Visible;
            // 星穹铁道战绩图片
            Image_BattleChronicle.Source = new BitmapImage(new("ms-appx:///Assets/Image/ade9545750299456a3fcbc8c3b63521d_2941971308029698042.png"));
            Image_ActivityCalendar.Source = new BitmapImage(new("ms-appx:///static/hkrpg_activity_calendar.png"));
        }
        else if (CurrentGameBiz.Game is GameBiz.nap)
        {
            NavigationViewItem_BattleChronicle.Visibility = Visibility.Visible;
            NavigationViewItem_ActivityCalendar.Visibility = Visibility.Visible;
            NavigationViewItem_InterKnotMonthlyReport.Visibility = Visibility.Visible;
            NavigationViewItem_ShiyuDefense.Visibility = Visibility.Visible;
            NavigationViewItem_DeadlyAssault.Visibility = Visibility.Visible;
            NavigationViewItem_ZZZCultivate.Visibility = Visibility.Visible;
            // 绝区零战绩图片
            Image_BattleChronicle.Source = new BitmapImage(new("ms-appx:///Assets/Image/bc8f0b7384b306c80f2a1fcca9f3d14b_8590605504999484795.png"));
            Image_ActivityCalendar.Source = new BitmapImage(new("ms-appx:///static/nap_activity_calendar.gif"));
        }
        else if (CurrentGameBiz.Game is GameBiz.hyg)
        {
            NavigationViewItem_BattleChronicle.Visibility = Visibility.Visible;
            // 米游社星布谷地页「星球名片」入口的图标
            Image_BattleChronicle.Source = new BitmapImage(new("ms-appx:///static/hyg_planet_card.png"));
        }
    }




    #endregion




    #region Game Role Info



    /// <summary>
    /// 当前选中的游戏角色（含 Cookie），用于后续所有米游社 API 请求。
    /// </summary>
    public GameRecordRole? CurrentRole
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                OnPropertyChanged(nameof(AvatarUrl));
            }
        }
    }


    /// <summary>
    /// 当前游戏下所有已添加的角色，按账号分组（用于角色切换下拉）。
    /// </summary>
    public List<GameRecordRoleGroup> GameRoleGroups { get; set => SetProperty(ref field, value); }


    /// <summary>
    /// 头像地址：优先使用角色 HeadIcon，否则根据区服显示 Hyperion / HoYoLAB 默认图标。
    /// </summary>
    public string AvatarUrl => !string.IsNullOrWhiteSpace(CurrentRole?.HeadIcon) ? CurrentRole.HeadIcon : $"ms-appx:///Assets/Image/icon_{(CurrentGameBiz.IsGlobalServer() ? "hoyolab" : "hyperion")}.png";



    /// <summary>
    /// 加载当前游戏的角色列表。
    /// 优先使用传入角色或上次选择的角色，否则取第一个。
    /// </summary>
    /// <param name="role">手动切换到的角色。</param>
    /// <param name="requestedUid">从活动提醒打开时，在本区服仍有登录信息的角色中定位。</param>
    private void LoadGameRoles(GameRecordRole? role = null, long? requestedUid = null)
    {
        try
        {
            var list = _gameRecordService.GetGameRoles(CurrentGameBiz);
            if (requestedUid.HasValue)
            {
                role = list.FirstOrDefault(x => x.Uid == requestedUid.Value);
            }
            if (role != null)
            {
                _gameRecordService.SetLastSelectGameRecordRole(CurrentGameBiz, role);
            }
            role ??= _gameRecordService.GetLastSelectGameRecordRoleOrTheFirstOne(CurrentGameBiz);
            CurrentRole = role ?? list.FirstOrDefault();
            var directory = _gameRecordService.GetAccountDirectory();
            bool showHeader = directory.HasMultiple(CurrentGameBiz.IsGlobalServer());
            // 数据库里的先后会随刷新头像改变，按 UID 固定下来
            GameRoleGroups = directory.Group(list.OrderBy(x => x.Uid)).Select(x => new GameRecordRoleGroup(x.Account, x.Roles, showHeader)).ToList();
            UpdateSelectedGameRole();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Load game roles ({gameBiz}).", CurrentGameBiz);
        }
    }


    /// <summary>
    /// 让角色列表选中当前角色，并清掉其他账号那一段里的选中项。
    /// </summary>
    private void UpdateSelectedGameRole()
    {
        foreach (GameRecordRoleGroup group in GameRoleGroups)
        {
            group.SelectedRole = group.Roles.FirstOrDefault(x => x.Role.Uid == CurrentRole?.Uid);
        }
    }


    /// <summary>
    /// 首次打开某游戏工具箱且本地没有该游戏角色时，用已登录账号逐个刷新角色列表，
    /// 把之后才接入支持的游戏（如星布谷地）补进角色列表，避免用户误以为需要重新登录。
    /// 在默认子页显示之后进行，不阻塞导航；补到角色后按切换角色的方式重新打开当前子页。
    /// 后台静默进行：单个账号失败只记日志并继续下一个，不弹错误提示，也不弹人机验证；
    /// 至少一个账号刷新成功才记为已尝试，全部失败（如离线、Cookie 全部过期）则下次打开再试。
    /// </summary>
    private async Task RefreshGameRolesOnFirstOpenIfNeededAsync()
    {
        try
        {
            if (CurrentRole is not null || AppConfig.GetGameRecordRolesAutoRefreshed(CurrentGameBiz))
            {
                return;
            }
            // 只刷新同区服的已登录账号：国服游戏用米游社账号，国际服游戏用 HoYoLAB 账号（不读共享的 IsHoyolab，避免被后台任务改动）
            bool isHoyolab = CurrentGameBiz.IsGlobalServer();
            var users = _gameRecordService.GetRecordUsers(isHoyolab);
            if (users.Count == 0)
            {
                // 没有任何已登录账号，刷新也拉不到角色；不置位，等用户登录后自然走正常流程
                return;
            }
            bool anySucceeded = false;
            // 用户没有主动触发这次刷新，遇到风控时弹极验会很突兀；抑制后该账号按失败处理，下次打开再试
            using (_gameRecordService.SuppressInteractiveRiskChallenge())
            {
                foreach (var user in users)
                {
                    try
                    {
                        await _gameRecordService.AddRecordUserAsync(user.Cookie!, isHoyolab);
                        await _gameRecordService.AddGameRolesAsync(user.Cookie!, isHoyolab);
                        anySucceeded = true;
                    }
                    catch (Exception ex)
                    {
                        // 不用 RefreshAllGameRolesInfoAsync：它遇到第一个失败账号就整体中止，后面的账号补不上。
                        // 这是用户没有主动触发的后台行为，过期账号只记日志，由其它页面的错误提示或手动刷新引导重新登录
                        _logger.LogWarning(ex, "Auto refresh game roles on first open ({gameBiz}, account {uid}).", CurrentGameBiz, user.Uid);
                    }
                }
            }
            if (anySucceeded)
            {
                // 有账号成功即置位：此后仍没有该游戏角色，说明这些账号确实没有，不必每次打开都请求
                AppConfig.SetGameRecordRolesAutoRefreshed(CurrentGameBiz, true);
                // 请求期间用户可能已离开工具箱（PageBase 卸载后不会再加载，这个实例已作废），只落库不碰界面
                if (!IsLoaded)
                {
                    return;
                }
                // 请求期间右上角的登录按钮可以点，用户可能已手动登录：保留其选中的角色，只刷新列表
                GameRecordRole? previousRole = CurrentRole;
                LoadGameRoles(previousRole);
                if (previousRole is null && CurrentRole is not null && frame.SourcePageType is { } pageType && pageType != typeof(BlankPage))
                {
                    // 子页只在导航时从参数拿一次角色，与切换角色一样重新打开当前子页（用户期间可能已切到别的子页）
                    NavigateTo(pageType, force_navigate: true);
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Auto refresh game roles on first open ({gameBiz}).", CurrentGameBiz);
        }
    }




    /// <summary>
    /// 弹出登录方式菜单，供错误恢复（重新登录）与未登录引导复用。
    /// 无角色时锚定未登录按钮；已有角色时锚定角色列表按钮。
    /// </summary>
    private void OpenLoginMenu()
    {
        try
        {
            if (CurrentRole is null)
            {
                Flyout_LoginMenu_1.ShowAt(Button_Login);
            }
            else
            {
                Flyout_LoginMenu_2.ShowAt(Button_GameRoles);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Open login menu");
        }
    }


    /// <summary>
    /// 错误恢复 / 跨页重新登录入口：弹登录菜单（国服验证码 / Cookie，国际服密码 / Cookie）。
    /// </summary>
    private void OpenLoginForRecovery()
    {
        OpenLoginMenu();
    }




    [RelayCommand]
    private Task RefreshGameRoleInfoAsync() => RefreshAccountOfRoleAsync(CurrentRole);


    /// <summary>
    /// 刷新角色所属账号的信息和它的全部角色，完成后重新加载列表。
    /// </summary>
    /// <param name="role">账号名下的任一角色；为 null 时刷新当前平台的全部账号。</param>
    private async Task RefreshAccountOfRoleAsync(GameRecordRole? role)
    {
        try
        {
            if (role is null)
            {
                await _gameRecordService.RefreshAllGameRolesInfoAsync(CurrentGameBiz.IsGlobalServer());
            }
            else
            {
                await _gameRecordService.RefreshGameRoleInfoAsync(role);
            }
            LoadGameRoles();
        }
        catch (miHoYoApiException ex)
        {
            _logger.LogError(ex, "Refresh game role info ({gameBiz}, {uid}).", role?.GameBiz, role?.Uid);
            HandleMiHoYoApiException(ex, CurrentGameBiz, role);
        }
        catch (HttpRequestException ex)
        {
            _logger.LogError(ex, "Refresh game role info ({gameBiz}, {uid}).", role?.GameBiz, role?.Uid);
            HandleMiHoYoHttpException(ex);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Refresh game role info ({gameBiz}, {uid}).", role?.GameBiz, role?.Uid);
            InAppToast.MainWindow?.Error(ex);
        }
    }



    /// <summary>
    /// 在角色列表里选了角色：设为当前角色并重新打开右侧子页；点的是当前角色时不处理。
    /// </summary>
    private void ListView_GameRoles_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is GameRecordRoleItem item && item.Role.Uid != CurrentRole?.Uid)
        {
            CurrentRole = item.Role;
            _gameRecordService.SetLastSelectGameRecordRole(CurrentGameBiz, item.Role);
            UpdateSelectedGameRole();
            ReloadCurrentSubpage();
        }
    }


    /// <summary>
    /// 换了当前角色后重新打开右侧子页：子页只在导航时从参数拿一次角色。
    /// </summary>
    private void ReloadCurrentSubpage()
    {
        if (frame.SourcePageType is not null)
        {
            NavigateTo(frame.SourcePageType, force_navigate: true);
        }
    }



    /// <summary>
    /// 账号菜单「修改备注」：弹出输入框，留空表示清除备注。
    /// </summary>
    private async void MenuFlyoutItem_EditAccountRemark_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (sender is not FrameworkElement { Tag: GameRecordRoleGroup { Account: { AccountId.Length: > 0 } account } })
            {
                return;
            }
            // 角色列表浮层不收起的话会盖在对话框上面
            Flyout_GameRoles.Hide();
            var textBox = new TextBox
            {
                IsSpellCheckEnabled = false,
                MaxLength = 20,
                PlaceholderText = account.Nickname ?? "",
                Text = account.Remark ?? "",
            };
            textBox.SelectAll();
            var dialog = new ContentDialog
            {
                // 修改备注
                Title = Lang.GameRecordAccount_EditRemark,
                Content = new StackPanel
                {
                    Spacing = 12,
                    Children =
                    {
                        // 用来区分不同的账号，留空则显示账号昵称。
                        new TextBlock { Text = Lang.GameRecordAccount_EditRemarkDescription, TextWrapping = TextWrapping.Wrap },
                        textBox,
                    },
                },
                PrimaryButtonText = Lang.Common_Confirm,
                SecondaryButtonText = Lang.Common_Cancel,
                DefaultButton = ContentDialogButton.Primary,
                XamlRoot = this.XamlRoot,
            };
            if (await dialog.ShowAsync() is ContentDialogResult.Primary)
            {
                string remark = textBox.Text.Trim();
                AppConfig.SetGameRecordAccountRemark(account.IsHoyolab, account.AccountId, remark.Length > 0 ? remark : null);
                LoadGameRoles();
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Edit account remark");
        }
    }


    /// <summary>
    /// 账号菜单「刷新信息」：刷新这个账号，不必先切换到它的角色。
    /// </summary>
    private async void MenuFlyoutItem_RefreshAccount_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: GameRecordRoleGroup group })
        {
            await RefreshAccountOfRoleAsync(group.Roles[0].Role);
        }
    }


    /// <summary>
    /// 账号菜单「复制 Cookie」：同一账号的角色共用一份 Cookie。
    /// </summary>
    private void MenuFlyoutItem_CopyAccountCookie_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (sender is FrameworkElement { Tag: GameRecordRoleGroup group })
            {
                ClipboardHelper.SetText(group.Roles[0].Role.Cookie);
            }
        }
        catch { }
    }


    /// <summary>
    /// 账号菜单「退出账号」：确认后删除登录信息和名下全部游戏的角色。
    /// </summary>
    private async void MenuFlyoutItem_SignOutAccount_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (sender is not FrameworkElement { Tag: GameRecordRoleGroup { Account: { } account } group })
            {
                return;
            }
            Flyout_GameRoles.Hide();
            var dialog = new ContentDialog
            {
                // 退出账号
                Title = Lang.GameRecordAccount_SignOut,
                Content = new TextBlock
                {
                    // 将删除「{0}」的登录信息和 {1} 个游戏角色，已保存的战绩和抽卡记录不受影响。
                    Text = string.Format(Lang.GameRecordAccount_SignOutConfirm, account.DisplayName, account.Roles.Count),
                    TextWrapping = TextWrapping.Wrap,
                },
                PrimaryButtonText = Lang.GameRecordAccount_SignOut,
                SecondaryButtonText = Lang.Common_Cancel,
                DefaultButton = ContentDialogButton.Secondary,
                XamlRoot = this.XamlRoot,
            };
            if (await dialog.ShowAsync() is ContentDialogResult.Primary)
            {
                bool isCurrent = group.Roles.Any(x => x.Role.Uid == CurrentRole?.Uid);
                _gameRecordService.DeleteAccount(account);
                LoadGameRoles();
                if (isCurrent)
                {
                    ReloadCurrentSubpage();
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Sign out account");
            InAppToast.MainWindow?.Error(ex);
        }
    }



    private void MenuFlyoutItem_CopyCookie_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (sender is FrameworkElement { Tag: GameRecordRole role })
            {

                ClipboardHelper.SetText(role.Cookie);
            }
        }
        catch { }
    }



    private void MenuFlyoutItem_DeleteGameRole_Click(object sender, RoutedEventArgs e)
    {
        GameRecordRole? gameRole = null;
        try
        {
            if (sender is FrameworkElement { Tag: GameRecordRole role })
            {
                gameRole = role;
                _gameRecordService.DeleteGameRole(role);
                LoadGameRoles();
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Delete game role ({gameBiz}, {uid}).", gameRole?.GameBiz, gameRole?.Uid);
        }
    }



    [RelayCommand]
    private async Task InputCookieAsync()
    {
        try
        {
            var textbox = new TextBox
            {
                IsSpellCheckEnabled = false,
            };
            var dialog = new ContentDialog
            {
                Title = Lang.HoyolabToolboxPage_InputCookie,
                Content = textbox,
                PrimaryButtonText = Lang.Common_Confirm,
                SecondaryButtonText = Lang.Common_Cancel,
                DefaultButton = ContentDialogButton.Primary,
                XamlRoot = this.XamlRoot,
            };
            var result = await dialog.ShowAsync();
            if (result is ContentDialogResult.Primary)
            {
                var cookie = textbox.Text;
                if (string.IsNullOrWhiteSpace(cookie))
                {
                    _logger.LogInformation("Input cookie is null or white space.");
                    return;
                }
                bool isHoyolab = CurrentGameBiz.IsGlobalServer();
                var user = await _gameRecordService.AddRecordUserAsync(cookie, isHoyolab);
                var roles = await _gameRecordService.AddGameRolesAsync(cookie, isHoyolab);
                _autoSignInService.NotifyRolesReauthenticated(roles);
                InAppToast.MainWindow?.Success(null, string.Format(Lang.LoginPage_AlreadyAddedGameRoles, roles.Count, string.Join("\r\n", roles.Select(x => $"{x.Nickname}  {x.Uid}"))), 5000);
                LoadGameRoles(roles.FirstOrDefault(x => x.GameBiz == CurrentGameBiz.ToString()));
            }
        }
        catch (miHoYoApiException ex)
        {
            _logger.LogError(ex, "Input cookie");
            HandleMiHoYoApiException(ex, CurrentGameBiz, CurrentRole);
        }
        catch (HttpRequestException ex)
        {
            _logger.LogError(ex, "Input cookie");
            HandleMiHoYoHttpException(ex);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Input cookie");
            InAppToast.MainWindow?.Error(ex);
        }
    }



    /// <summary>
    /// 国服短信验证码登录：发码（可含独立极验弹层）→ 输入验证码 → 换票入库。
    /// </summary>
    [RelayCommand]
    private async Task CaptchaLoginAsync()
    {
        // 同上：按本页当前游戏判断。短信验证码登录仅国服
        if (CurrentGameBiz.IsGlobalServer())
        {
            return;
        }

        try
        {
            var dialog = new CaptchaLoginDialog();
            var result = await dialog.ShowAsync(XamlRoot);
            if (result is not ContentDialogResult.Primary || string.IsNullOrWhiteSpace(dialog.CookieResult))
            {
                return;
            }

            string cookie = dialog.CookieResult;
            var user = await _gameRecordService.AddRecordUserAsync(cookie, isHoyolab: false);
            var roles = await _gameRecordService.AddGameRolesAsync(cookie, isHoyolab: false);
            _autoSignInService.NotifyRolesReauthenticated(roles);
            InAppToast.MainWindow?.Success(null, string.Format(Lang.LoginPage_AlreadyAddedGameRoles, roles.Count, string.Join("\r\n", roles.Select(x => $"{x.Nickname}  {x.Uid}"))), 5000);
            LoadGameRoles(roles.FirstOrDefault(x => x.GameBiz == CurrentGameBiz.ToString()));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Captcha login");
            // 入库阶段异常：验证码登录上下文统一走 Factory（retcode 语义与战绩分离）
            MiHoYoApiErrorFeedbackFactory.Show(ex, MiHoYoApiContext.PassportCaptcha);
        }
    }



    /// <summary>
    /// 国际服账号密码登录：登录（含极验 / 身份验证弹层）→ stoken 换票 → 入库。
    /// Cookie 带 stoken，过期后可静默刷新（网页登录拿不到 stoken）。
    /// </summary>
    [RelayCommand]
    private async Task PasswordLoginAsync()
    {
        // 按本页当前游戏判断；密码登录只接了国际服 passport
        if (!CurrentGameBiz.IsGlobalServer())
        {
            return;
        }

        try
        {
            var dialog = new GlobalPasswordLoginDialog();
            var result = await dialog.ShowAsync(XamlRoot);
            if (result is not ContentDialogResult.Primary || string.IsNullOrWhiteSpace(dialog.CookieResult))
            {
                return;
            }

            string cookie = dialog.CookieResult;
            var user = await _gameRecordService.AddRecordUserAsync(cookie, isHoyolab: true);
            var roles = await _gameRecordService.AddGameRolesAsync(cookie, isHoyolab: true);
            _autoSignInService.NotifyRolesReauthenticated(roles);
            InAppToast.MainWindow?.Success(null, string.Format(Lang.LoginPage_AlreadyAddedGameRoles, roles.Count, string.Join("\r\n", roles.Select(x => $"{x.Nickname}  {x.Uid}"))), 5000);
            LoadGameRoles(roles.FirstOrDefault(x => x.GameBiz == CurrentGameBiz.ToString()));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Password login");
            // 入库阶段（拉账号与角色）用的是战绩接口，按战绩语义提示
            MiHoYoApiErrorFeedbackFactory.Show(ex, MiHoYoApiContext.GameRecord);
        }
    }



    /// <summary>
    /// 静默更新当前角色的头像（调用 index 接口获取最新 head icon）。
    /// 有内存 5 分钟缓存去重。
    /// </summary>
    private async Task RefreshGameRoleHeadIconSilentlyAsync()
    {
        try
        {
            if (CurrentRole is not null)
            {
                await _gameRecordService.UpdateGameRoleHeadIconAsync(CurrentRole);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Update game role head icon silently ({gameBiz}, {uid}).", CurrentRole?.GameBiz, CurrentRole?.Uid);
        }
    }




    #endregion




    #region Navigate



    /// <summary>
    /// 导航到子页面（旅行者札记、开拓月历、绳网月报、深渊等）。
    /// 默认参数为当前角色。
    /// </summary>
    private void NavigateTo(Type? page, object? parameter = null, bool force_navigate = false)
    {
        if (page is null)
        {
            return;
        }
        if (!force_navigate && frame.SourcePageType == page)
        {
            return;
        }
        frame.Navigate(page, parameter ?? CurrentRole);
    }



    /// <summary>
    /// 右侧 Frame 每次导航到子页后，对其内容根面板的直接子元素播放「从右滑入 + 淡入」错峰级联入场。
    /// 已 Loaded 则立即播放；否则挂一次性 Loaded 回调，与设置页 <c>Frame_Setting_Navigated</c> 对齐。
    /// </summary>
    /// <param name="sender">触发导航的 Frame。</param>
    /// <param name="e">导航事件参数；从 <see cref="NavigationEventArgs.Content"/> 取新页面。</param>
    private void frame_Navigated(object sender, NavigationEventArgs e)
    {
        if (e.Content is Page page)
        {
            if (page.IsLoaded)
            {
                EntranceAnimation.PlayFromRight(page);
            }
            else
            {
                void OnPageLoaded(object s, RoutedEventArgs args)
                {
                    page.Loaded -= OnPageLoaded;
                    EntranceAnimation.PlayFromRight(page);
                }
                page.Loaded += OnPageLoaded;
            }
        }
    }



    /// <summary>
    /// 根据当前游戏导航到默认统计页面：绝区零→绳网月报，原神→旅行者札记，铁道→开拓月历。
    /// 并同步选中左侧工具箱菜单项。
    /// </summary>
    private void NavigateToDefaultPage()
    {
        Type? type = CurrentGameBiz.Game switch
        {
            GameBiz.nap => typeof(InterKnotMonthlyReportPage),
            GameBiz.hk4e => typeof(TravelersDiaryPage),
            GameBiz.hkrpg => typeof(TrailblazeCalendarPage),
            _ => null,
        };
        if (type is null)
        {
            return;
        }
        NavigateTo(type);

        // 同步更新左侧导航栏选中状态，使菜单高亮与内容一致。
        NavigationViewItem? navItem = CurrentGameBiz.Game switch
        {
            GameBiz.nap => NavigationViewItem_InterKnotMonthlyReport,
            GameBiz.hk4e => NavigationViewItem_TravelersDiary,
            GameBiz.hkrpg => NavigationViewItem_TrailblazeMonthlyCalendar,
            _ => null,
        };
        if (navItem is not null)
        {
            NavigationView_Toolbox.SelectedItem = navItem;
        }
    }



    /// <summary>
    /// 左侧工具箱菜单点击时，根据 Tag 导航到对应页面（月报、深渊等）。
    /// </summary>
    private void NavigationView_Toolbox_ItemInvoked(NavigationView sender, NavigationViewItemInvokedEventArgs args)
    {
        try
        {
            var item = args.InvokedItemContainer as NavigationViewItem;
            if (item != null)
            {
                if (args.InvokedItemContainer?.IsSelected ?? false)
                {
                    return;
                }
                // Tag 与页面类型名对应，实现菜单到页面的映射。
                var type = item.Tag switch
                {
                    nameof(ActivityCalendarPage) => typeof(ActivityCalendarPage),
                    nameof(TravelersDiaryPage) => typeof(TravelersDiaryPage),
                    nameof(SpiralAbyssPage) => typeof(SpiralAbyssPage),
                    nameof(ImaginariumTheaterPage) => typeof(ImaginariumTheaterPage),
                    nameof(StygianOnslaughtPage) => typeof(StygianOnslaughtPage),
                    nameof(TrailblazeCalendarPage) => typeof(TrailblazeCalendarPage),
                    nameof(SimulatedUniversePage) => typeof(SimulatedUniversePage),
                    nameof(ForgottenHallPage) => typeof(ForgottenHallPage),
                    nameof(PureFictionPage) => typeof(PureFictionPage),
                    nameof(ApocalypticShadowPage) => typeof(ApocalypticShadowPage),
                    nameof(ChallengePeakPage) => typeof(ChallengePeakPage),
                    nameof(InterKnotMonthlyReportPage) => typeof(InterKnotMonthlyReportPage),
                    nameof(ShiyuDefensePage) => typeof(ShiyuDefensePage),
                    nameof(DeadlyAssaultPage) => typeof(DeadlyAssaultPage),
                    nameof(ZZZCultivatePage) => typeof(ZZZCultivatePage),
                    _ => null,
                };
                NavigateTo(type);
            }
        }
        catch { }
    }



    private void NavigationViewItem_BattleChronicle_Tapped(object sender, Microsoft.UI.Xaml.Input.TappedRoutedEventArgs e)
    {
        // 星布谷地的「星球名片」与其它游戏的战绩一样，弹出官方 H5 窗口（窗口标题按游戏区分）
        ShowBattleChronicleWindow();
    }



    private BattleChronicleWindow? _battleChronicleWindow;



    /// <summary>
    /// 显示战绩窗口（深渊/忘却/虚构等详细战斗数据）。
    /// 支持特定错误码（如 1034）时由外部触发。
    /// </summary>
    private void ShowBattleChronicleWindow()
    {
        // 窗口关闭后 AppWindow is null，需要重新创建实例
        if (_battleChronicleWindow?.AppWindow is null)
        {
            _battleChronicleWindow = new BattleChronicleWindow
            {
                CurrentRole = CurrentRole,
            };
        }
        else if (_battleChronicleWindow.CurrentRole != CurrentRole)
        {
            _battleChronicleWindow.CurrentRole = CurrentRole;
        }
        _battleChronicleWindow.Activate();
    }




    #endregion




    #region Device Info




    /// <summary>
    /// 在工具箱加载时同步设备指纹（仅国内服）。首次或超过 3 天会调用 public-data-api 获取新 fp。
    /// 用于后续所有 Hyperion 请求的 x-rpc-device-fp 头，降低风控概率。
    /// </summary>
    /// <returns>表示初始化同步已完成或已记录异常的任务。</returns>
    private async Task UpdateDeviceInfoAsync()
    {
        try
        {
            await _gameRecordService.UpdateDeviceFpAsync();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Update device info");
        }
    }





    #endregion





    /// <summary>
    /// 获取战绩页面应展示的米哈游 API 错误文案。
    /// </summary>
    /// <param name="ex">包含接口原始消息和返回码的米哈游 API 异常。</param>
    /// <returns>按战绩接口语义分类后的本地化错误文案。</returns>
    public static string GetMiHoYoApiExceptionMessage(miHoYoApiException ex)
    {
        return MiHoYoApiErrorFeedbackFactory.Create(ex, MiHoYoApiContext.GameRecord).Message;
    }


    /// <summary>
    /// 统一处理战绩相关的 <see cref="miHoYoApiException"/>，并提供站内登录或验证恢复入口。
    /// 恢复动作不依赖本页是否已加载（抽卡页、启动器等也可点按钮生效）。
    /// </summary>
    /// <param name="ex">米哈游 API 异常。</param>
    /// <param name="preferredBiz">验证账号时优先使用的游戏区服；为 null 时可从 preferredRole 推断。</param>
    /// <param name="preferredRole">触发错误时的角色；校验时应优先打开该角色的官方战绩页。</param>
    public static void HandleMiHoYoApiException(miHoYoApiException ex, GameBiz? preferredBiz = null, GameRecordRole? preferredRole = null)
    {
        var feedback = MiHoYoApiErrorFeedbackFactory.Create(ex, MiHoYoApiContext.GameRecord);
        MiHoYoApiErrorFeedbackFactory.Show(feedback, action =>
        {
            if (action is MiHoYoApiRecoveryAction.Relogin)
            {
                GameRecordAccountRecovery.RequestOpenLogin();
            }
            else if (action is MiHoYoApiRecoveryAction.VerifyAccount)
            {
                GameRecordAccountRecovery.RequestVerifyAccount(preferredBiz, preferredRole);
            }
        });
    }



    /// <summary>
    /// 统一处理战绩相关的 HTTP 请求异常，并按状态码显示可恢复的本地化反馈。
    /// </summary>
    /// <param name="ex">HTTP 请求异常。</param>
    public static void HandleMiHoYoHttpException(HttpRequestException ex)
    {
        var feedback = MiHoYoApiErrorFeedbackFactory.Create(ex, MiHoYoApiContext.GameRecord);
        MiHoYoApiErrorFeedbackFactory.Show(feedback, action =>
        {
            if (action is MiHoYoApiRecoveryAction.Relogin)
            {
                GameRecordAccountRecovery.RequestOpenLogin();
            }
        });
    }


}
