using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Navigation;
using Starward.Controls;
using Starward.Core;
using Starward.Core.Gacha;
using Starward.Core.GameRecord;
using Starward.Core.GameRecord.ZZZ.GachaStat;
using Starward.Features.Gacha.UIGF;
using Starward.Features.Background;
using Starward.Features.GameLauncher;
using Starward.Features.GameRecord;
using Starward.Features.Screenshot;
using Starward.Features.ViewHost;
using Starward.Language;
using Starward.Frameworks;
using Starward.Helpers;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using Vanara.PInvoke;
using Windows.Storage;
using Windows.System;
using Windows.UI;


namespace Starward.Features.Gacha;

public sealed partial class GachaLogPage : PageBase
{

    private readonly ILogger<GachaLogPage> _logger = AppConfig.GetLogger<GachaLogPage>();

    private readonly GameLauncherService _gameLauncherService = AppConfig.GetService<GameLauncherService>();

    private readonly GameRecordService _gameRecordService = AppConfig.GetService<GameRecordService>();

    /// <summary>当前游戏对应的抽卡日志服务（由 <see cref="OnNavigatedTo"/> 根据游戏类型注入，支持原神/星铁/绝区零）。</summary>
    private GachaLogService _gachaLogService;


    /// <summary>卡片拖拽换位逻辑（按住统计区域拖动、悬停即换位、松手提交并持久化）。</summary>
    private readonly GachaStatsCardDragReorder _dragReorder;

    /// <summary>常驻抽卡卡片池：按卡池类型(GachaType)复用卡片实例。</summary>
    private readonly Dictionary<int, FrameworkElement> _gachaCardPool = new();

    /// <summary>上次重建卡片所基于的统计数据引用</summary>
    private List<GachaTypeStats>? _reconciledStatsSource;

    /// <summary>当前记录区视图模式（列表 / 紧凑图标网格）；全局持久化，新建卡片与分享图均按此模式。</summary>
    private GachaRecordViewMode _recordViewMode;

    /// <summary>卡片记录列表是否按版本分组（全局设置的本页副本，切换时重建卡片）。</summary>
    private bool _groupByVersion;

    /// <summary>当前软件 UI 语言代码。</summary>
    private static string CurrentLanguage => System.Globalization.CultureInfo.CurrentUICulture.Name;



    public GachaLogPage()
    {
        // 先读出视图模式再给 Segmented 赋选中项：赋值触发的 SelectionChanged 因模式未变而被忽略，不会提前重建卡片。
        // 设置里若存了未定义的数值，一律按列表处理。
        _recordViewMode = AppConfig.GachaRecordViewMode is GachaRecordViewMode.Compact ? GachaRecordViewMode.Compact : GachaRecordViewMode.List;
        _groupByVersion = AppConfig.GachaGroupByVersion;
        IsMonochromeIncluded = AppConfig.GachaResourcesIncludeMonochrome;
        this.InitializeComponent();
        _dragReorder = new GachaStatsCardDragReorder(ScrollViewer_GachaStats, Grid_GachaStats, StackPanel_GachaStats, SaveGachaCardOrder);
        Segmented_RecordViewMode.SelectedIndex = (int)_recordViewMode;
        ToggleButton_GroupByVersion.IsChecked = _groupByVersion;
    }


    /// <summary>
    /// 页面导航到此时初始化游戏特定的抽卡服务、UI 标志位与表情图标。
    /// <para><b>输入：</b><paramref name="e"/> — 导航事件参数（基类 PageBase 从中解析 CurrentGameBiz / CurrentGameId）。</para>
    /// <para><b>副作用：</b>设置 <see cref="GachaTypeText"/>、<see cref="SingleGameJsonFormatLabel"/>；
    /// 根据游戏类型注入对应 <see cref="_gachaLogService"/>
    /// （GenshinGachaService / StarRailGachaService / ZZZGachaService）、启用对应物品统计视图标志位、
    /// 设置表情图标；对原神/绝区零国服（含 B 服）显示米游社同步、绝区零国际服显示 HoYoLAB 同步；
    /// 关闭国际服的云游戏入口。
    /// 星铁不提供米游社同步（genAuthKey 端到端不可用）。</para>
    /// </summary>
    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        GachaTypeText = GachaLogService.GetGachaLogText(CurrentGameBiz);
        // 单游戏 Json 入口文案：原神/绝区零 UIGF v3、星铁 SRGF（协议名不翻译）
        SingleGameJsonFormatLabel = CurrentGameBiz.Game switch
        {
            GameBiz.hkrpg => "SRGF",
            _ => "UIGF v3.0",
        };
        if (CurrentGameBiz.Game == GameBiz.hk4e)
        {
            EnableGenshinGachaItemStats = true;
            _gachaLogService = AppConfig.GetService<GenshinGachaService>();
            Image_Emoji.Source = new BitmapImage(AppConfig.EmojiPaimon);
            // 原神国服/B 服：stoken genAuthKey → public-operation 抽卡接口
            if (CurrentGameBiz.IsChinaServer() || CurrentGameBiz.IsBilibili())
            {
                MenuFlyoutItem_SyncFromMiyoushe.Visibility = Visibility.Visible;
                MenuFlyoutItem_SyncFromMiyousheAll.Visibility = Visibility.Visible;
            }
        }
        if (CurrentGameBiz.Game == GameBiz.hkrpg)
        {
            EnableStarRailGachaItemStats = true;
            _gachaLogService = AppConfig.GetService<StarRailGachaService>();
            Image_Emoji.Source = new BitmapImage(AppConfig.EmojiPom);
        }
        if (CurrentGameBiz.Game == GameBiz.nap)
        {
            EnableZZZGachaItemStats = true;
            IsZZZGachaStatsCardVisible = true;
            _gachaLogService = AppConfig.GetService<ZZZGachaService>();
            Image_Emoji.Source = new BitmapImage(AppConfig.EmojiBangboo);
            MenuFlyoutItem_CloudGame.Visibility = Visibility.Collapsed;
            if (CurrentGameBiz.Value is GameBiz.nap_cn or GameBiz.nap_bilibili)
            {
                MenuFlyoutItem_SyncFromMiyoushe.Visibility = Visibility.Visible;
                MenuFlyoutItem_SyncFromMiyousheAll.Visibility = Visibility.Visible;
                MenuFlyoutItem_FillFromMiyoushe.Visibility = Visibility.Visible;
            }
            if (CurrentGameBiz == GameBiz.nap_global)
            {
                MenuFlyoutItem_SyncFromHoYoLAB.Visibility = Visibility.Visible;
                MenuFlyoutItem_SyncFromHoYoLABAll.Visibility = Visibility.Visible;
                MenuFlyoutItem_FillFromHoYoLAB.Visibility = Visibility.Visible;
            }
        }
        if (CurrentGameBiz.IsGlobalServer())
        {
            MenuFlyoutItem_CloudGame.Visibility = Visibility.Collapsed;
        }
        InitializeCardsPerPage();
    }


    public bool IsZZZGachaStatsCardVisible { get; set => SetProperty(ref field, value); }


    public string GachaTypeText { get; set => SetProperty(ref field, value); }


    /// <summary>
    /// 单游戏 Json 导入/导出按钮文案（原神/绝区零 UIGF v3.0、星铁 SRGF）。
    /// 协议名本身不翻译。
    /// </summary>
    public string SingleGameJsonFormatLabel { get; set => SetProperty(ref field, value); } = "UIGF v3.0";


    public ObservableCollection<long> UidList { get; set => SetProperty(ref field, value); }


    /// <summary>当前选中的 UID。切换时持久化并刷新抽卡统计数据。</summary>
    [ObservableProperty]
    public partial long? SelectUid { get; set; }
    partial void OnSelectUidChanged(long? value)
    {
        AppConfig.SetLastUidInGachaLogPage(CurrentGameBiz.Game, value ?? 0);
        UpdateGachaTypeStats(value);
        ShareGachaImageCommand.NotifyCanExecuteChanged();
        _ = UpdateGachaResourcesAsync(value, force: false);
    }


    /// <summary>顶栏抽卡资源胶囊是否显示：绝区零、当前 UID 有登录过的战绩角色且拉到了资源。</summary>
    [ObservableProperty]
    public partial bool IsGachaResourcesVisible { get; set; }


    /// <summary>当前 UID 的抽卡资源；为 null 时胶囊隐藏。</summary>
    [ObservableProperty]
    public partial ZZZGachaResources? GachaResources { get; set; }


    /// <summary>胶囊上的文字（限定频段可抽数）。</summary>
    [ObservableProperty]
    public partial string? GachaResourcesCapsuleText { get; set; }


    /// <summary>抽卡资源弹层「单色菲林计入抽数」开关：是否把单色菲林（充值所得）换算进可抽数。全局持久化，切换时在原数据上重算。</summary>
    [ObservableProperty]
    public partial bool IsMonochromeIncluded { get; set; }

    partial void OnIsMonochromeIncludedChanged(bool value)
    {
        if (AppConfig.GachaResourcesIncludeMonochrome != value)
        {
            AppConfig.GachaResourcesIncludeMonochrome = value;
        }
        // 弹层开关在 UI 线程触发；在原实例上重算可抽数，不换 PityProgress 列表，弹层列表不重建、不闪烁
        if (CurrentGameBiz.Game == GameBiz.nap && GachaResources is not null)
        {
            GachaResources.SetIncludeMonochrome(value);
            GachaResourcesCapsuleText = string.Format(Lang.GachaLogPage_ResourcePulls, GachaResources.LimitedPulls);
        }
    }


    /// <summary>
    /// 抽卡资源缓存（按 UID，进程内）：存官方统计总览，避免短时间内反复请求官方接口。
    /// </summary>
    private static readonly Dictionary<long, ZZZGachaResourcesCache> _gachaResourcesCache = new();

    /// <summary>一份抽卡资源缓存：官方统计总览（index 接口原始数据）与拉取时间。</summary>
    /// <param name="Index">官方统计总览。</param>
    /// <param name="UpdateTime">拉取时间。</param>
    private sealed record ZZZGachaResourcesCache(ZZZGachaStatIndex Index, DateTimeOffset UpdateTime);

    /// <summary>缓存有效期，过期后进页面或切 UID 时重新拉取。</summary>
    private static readonly TimeSpan GachaResourcesCacheDuration = TimeSpan.FromMinutes(10);

    /// <summary>进行中的抽卡资源请求；切 UID 或离开页面时取消。</summary>
    private CancellationTokenSource? _gachaResourcesCancelSource;

    /// <summary>每次点刷新加一；延迟恢复图标前比对，避免旧的恢复盖掉新一次刷新的状态。</summary>
    private int _gachaResourcesRefreshVersion;

    /// <summary>刷新太快时转圈一闪而过，至少转这么久让人看得见。</summary>
    private static readonly TimeSpan GachaResourcesRefreshMinSpin = TimeSpan.FromMilliseconds(500);

    /// <summary>刷新成功后打勾停留的时间。</summary>
    private static readonly TimeSpan GachaResourcesRefreshedDuration = TimeSpan.FromMilliseconds(1500);


    /// <summary>
    /// 刷新顶栏抽卡资源（弹出层里的刷新按钮）：忽略缓存重新拉取，失败时提示。
    /// 按钮图标依次显示转圈、打勾，再回到刷新图标；打勾阶段命令已结束，按钮不再是禁用色。
    /// </summary>
    [RelayCommand]
    private async Task RefreshGachaResourcesAsync()
    {
        int version = ++_gachaResourcesRefreshVersion;
        ShowGachaResourcesRefreshState(refreshing: true, refreshed: false);
        long start = System.Diagnostics.Stopwatch.GetTimestamp();
        bool success = await UpdateGachaResourcesAsync(SelectUid, force: true);
        TimeSpan remaining = GachaResourcesRefreshMinSpin - System.Diagnostics.Stopwatch.GetElapsedTime(start);
        if (remaining > TimeSpan.Zero)
        {
            await Task.Delay(remaining);
        }
        if (version != _gachaResourcesRefreshVersion)
        {
            return;
        }
        ShowGachaResourcesRefreshState(refreshing: false, refreshed: success);
        if (success)
        {
            _ = ResetGachaResourcesRefreshStateAsync(version);
        }
    }


    /// <summary>
    /// 打勾停留一会儿后恢复成刷新图标；期间又点了刷新则不动。
    /// </summary>
    /// <param name="version">打勾时的刷新序号。</param>
    private async Task ResetGachaResourcesRefreshStateAsync(int version)
    {
        await Task.Delay(GachaResourcesRefreshedDuration);
        if (version == _gachaResourcesRefreshVersion)
        {
            ShowGachaResourcesRefreshState(refreshing: false, refreshed: false);
        }
    }


    /// <summary>
    /// 切换刷新按钮里的图标：刷新中转圈、刷新成功打勾，否则显示刷新图标。
    /// </summary>
    /// <param name="refreshing">是否正在刷新。</param>
    /// <param name="refreshed">是否刚刷新成功（refreshing 为 false 时生效）。</param>
    private void ShowGachaResourcesRefreshState(bool refreshing, bool refreshed)
    {
        ProgressRing_GachaResourcesRefresh.IsActive = refreshing;
        ProgressRing_GachaResourcesRefresh.Visibility = refreshing ? Visibility.Visible : Visibility.Collapsed;
        FontIcon_GachaResourcesRefreshed.Visibility = !refreshing && refreshed ? Visibility.Visible : Visibility.Collapsed;
        FontIcon_GachaResourcesRefresh.Visibility = !refreshing && !refreshed ? Visibility.Visible : Visibility.Collapsed;
    }


    /// <summary>
    /// 拉取当前 UID 的抽卡资源（官方抽卡统计 index）并更新顶栏胶囊。
    /// 只对绝区零、且该 UID 有带 Cookie 的战绩角色时请求；没有角色或接口没返回资源时隐藏胶囊。
    /// </summary>
    /// <param name="uid">当前选中的 UID。</param>
    /// <param name="force">true 时忽略缓存，失败时提示用户；false 为进页面 / 切 UID 时的静默加载。</param>
    /// <returns>拿到了可显示的资源（含命中缓存）时为 true；无角色、失败、取消或接口没返回资源时为 false。</returns>
    private async Task<bool> UpdateGachaResourcesAsync(long? uid, bool force)
    {
        _gachaResourcesCancelSource?.Cancel();
        _gachaResourcesCancelSource = null;
        if (CurrentGameBiz.Game != GameBiz.nap || uid is not long currentUid || currentUid <= 0)
        {
            ApplyGachaResources(null);
            return false;
        }
        // B 服角色在米游社绑定表中仍记为 _cn
        GameBiz roleGameBiz = CurrentGameBiz.Value == GameBiz.nap_bilibili ? GameBiz.nap_cn : CurrentGameBiz;
        GameRecordRole? role = null;
        try
        {
            role = _gameRecordService.GetGameRoles(roleGameBiz).FirstOrDefault(x => x.Uid == currentUid && !string.IsNullOrWhiteSpace(x.Cookie));
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Get game record roles for gacha resources");
        }
        if (role is null)
        {
            ApplyGachaResources(null);
            return false;
        }
        _gachaResourcesCache.TryGetValue(currentUid, out var cached);
        // 过期的缓存也先贴上，拉到新数据再换；没有缓存时先隐藏，免得显示上一个 UID 的数据
        ApplyGachaResources(cached is null ? null : ZZZGachaResources.FromIndex(cached.Index, cached.UpdateTime, IsMonochromeIncluded));
        if (!force && cached is not null && DateTimeOffset.Now - cached.UpdateTime < GachaResourcesCacheDuration)
        {
            return true;
        }
        var cancelSource = new CancellationTokenSource();
        _gachaResourcesCancelSource = cancelSource;
        try
        {
            var index = await _gameRecordService.GetZZZOfficialGachaIndexAsync(role, CurrentLanguage, cancelSource.Token);
            if (cancelSource.IsCancellationRequested || SelectUid != currentUid)
            {
                return false;
            }
            DateTimeOffset updateTime = DateTimeOffset.Now;
            var resources = ZZZGachaResources.FromIndex(index, updateTime, IsMonochromeIncluded);
            if (resources is null)
            {
                _gachaResourcesCache.Remove(currentUid);
            }
            else
            {
                _gachaResourcesCache[currentUid] = new ZZZGachaResourcesCache(index, updateTime);
            }
            ApplyGachaResources(resources);
            return resources is not null;
        }
        catch (OperationCanceledException)
        {
        }
        catch (miHoYoApiException ex)
        {
            _logger.LogWarning(ex, "Get ZZZ gacha resources ({retcode})", ex.ReturnCode);
            if (force)
            {
                GameRecordPage.HandleMiHoYoApiException(ex, roleGameBiz, role);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Get ZZZ gacha resources");
            if (force)
            {
                InAppToast.MainWindow?.Error(ex);
            }
        }
        finally
        {
            if (_gachaResourcesCancelSource == cancelSource)
            {
                _gachaResourcesCancelSource = null;
            }
            cancelSource.Dispose();
        }
        return false;
    }


    /// <summary>
    /// 把抽卡资源写到顶栏胶囊与弹出层绑定的属性上（须在 UI 线程调用）。
    /// </summary>
    /// <param name="resources">抽卡资源；null 时隐藏胶囊。</param>
    private void ApplyGachaResources(ZZZGachaResources? resources)
    {
        if (resources is not null)
        {
            // 先量列宽再换数据，弹出层开着时不会先按旧列宽排一帧
            ((ZZZGachaResourcesColumnLayout)Resources["GachaResourcesColumnLayout"]).Update(resources);
        }
        GachaResources = resources;
        IsGachaResourcesVisible = resources is not null;
        GachaResourcesCapsuleText = resources is null ? null : string.Format(Lang.GachaLogPage_ResourcePulls, resources.LimitedPulls);
    }


    /// <summary>分享图生成进行中时为 true，用于禁用分享按钮。</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ShareGachaImageCommand))]
    public partial bool IsSharingGachaImage { get; set; }




    /// <summary>
    /// 页面加载完成后的初始化逻辑（由 <see cref="PageBase"/> 的 Loaded 事件在构造函数中订阅后触发）。
    /// <para>无显式输入参数。</para>
    /// <para>隐式输入依赖：</para>
    /// <para>1. <see cref="OnNavigatedTo(NavigationEventArgs)"/> 已执行，CurrentGameId / CurrentGameBiz 已正确设置；</para>
    /// <para>2. XAML 控件树已完成加载（Grid_GachaStats、ScrollViewer_GachaStats 等控件可用）。</para>
    /// <para>输出/副作用：</para>
    /// <para>1. 延迟一帧（Task.Delay(16)）后注册两个 WeakReferenceMessenger 处理器：<see cref="UpdateGachaLogMessage"/>（外部触发抽卡记录更新时激活窗口并拉取）和 <see cref="GachaLogImportedMessage"/>（本地导入完成后刷新 UID 列表与统计）；</para>
    /// <para>2. 订阅 <see cref="Grid_GachaStats"/> 的 PointerWheelChanged 事件，用于拖拽时横向滚轮优先滚动；</para>
    /// <para>3. 调用 <see cref="Initialize"/> 完成卡池筛选列表（GachaBanners）、UID 列表加载、恢复上次选中 UID、以及空数据时的表情占位显示；</para>
    /// <para>4. 异步调用 <see cref="EnsureWikiDataAsync"/> 确保当前语言的卡池/物品维基数据已缓存（不齐才联网并回写，不阻塞 UI）。</para>
    /// <para>注意：方法为 async void，符合基类事件驱动约定，不应被直接 await。</para>
    /// </summary>
    protected override async void OnLoaded()
    {
        await Task.Delay(16);
        WeakReferenceMessenger.Default.Register<UpdateGachaLogMessage>(this, (s, m) =>
        {
            if (m.GameBiz == CurrentGameBiz)
            {
                User32.SetForegroundWindow((nint)this.XamlRoot.ContentIslandEnvironment.AppWindowId.Value);
                _ = UpdateGachaLogInternalAsync(m.Url);
            }
        });
        WeakReferenceMessenger.Default.Register<GachaLogImportedMessage>(this, (s, m) => OnGachaLogImported(m));
        WeakReferenceMessenger.Default.Register<GachaItemNameProgressMessage>(this, (s, m) => OnGachaItemNameProgress(m));
        Grid_GachaStats.PointerWheelChanged += Grid_GachaStats_PointerWheelChanged;
        Initialize();
        await EnsureWikiDataAsync();
        await EnsureVersionScheduleAsync();
    }


    /// <summary>
    /// 从 Moonward-Assets 更新当前游戏的版本表（已有缓存时一天一次，不阻塞页面）；有变化且正按版本分组时重新计算统计。
    /// 失败只记日志；本地一直没有版本表时不分组并提示。
    /// </summary>
    private async Task EnsureVersionScheduleAsync()
    {
        try
        {
            bool changed = await _gachaLogService.RefreshVersionScheduleAsync();
            if (!_groupByVersion)
            {
                return;
            }
            if (changed && SelectUid is long uid && uid > 0)
            {
                UpdateGachaTypeStats(uid);
            }
            if (!_gachaLogService.HasVersionSchedule)
            {
                InAppToast.MainWindow?.Warning(null, Lang.GachaLogPage_VersionScheduleUnavailable);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Ensure version schedule");
        }
    }



    /// <summary>
    /// 页面卸载时的资源清理（对应 OnLoaded 的初始化）。
    /// <para>1. 注销所有 WeakReferenceMessenger 注册的消息处理器（UpdateGachaLogMessage、GachaLogImportedMessage 等）；</para>
    /// <para>2. 移除 Grid_GachaStats 的 PointerWheelChanged 事件订阅；</para>
    /// <para>3. 调用 ClearGachaCards 清理常驻卡片池（_gachaCardPool）、解绑所有拖拽手柄并清空面板子元素；</para>
    /// <para>4. 清空并置空 GachaItemStats（物品统计列表）和 GachaBanners（卡池筛选列表），释放对象引用。</para>
    /// </summary>
    protected override void OnUnloaded()
    {
        WeakReferenceMessenger.Default.UnregisterAll(this);
        Grid_GachaStats.PointerWheelChanged -= Grid_GachaStats_PointerWheelChanged;
        _gachaResourcesCancelSource?.Cancel();
        _gachaResourcesCancelSource = null;
        ClearGachaCards();
        if (GachaItemStats is not null)
        {
            GachaItemStats.Clear();
            GachaItemStats = null;
        }
        if (GachaBanners is not null)
        {
            GachaBanners.Clear();
            GachaBanners = null!;
        }
    }



    /// <summary>
    /// 初始化 GachaLogPage 的核心状态（在 OnLoaded 中调用一次）。
    /// <para>1. 调用 InitializeGachaBanners 初始化卡池筛选列表及默认/保存的勾选状态；</para>
    /// <para>2. 从服务加载当前游戏的所有 UID 列表；</para>
    /// <para>3. 尝试恢复上次在此页面选中的 UID（按游戏持久化），若不存在则选第一个；</para>
    /// <para>4. 若该游戏没有任何抽卡记录，则显示表情占位提示用户去获取数据。</para>
    /// </summary>
    private void Initialize()
    {
        try
        {
            InitializeGachaBanners();
            //获取上次选中的 UID，若无则默认第一个
            SelectUid = null;
            UidList = new(_gachaLogService.GetUids());
            var lastUid = AppConfig.GetLastUidInGachaLogPage(CurrentGameBiz.Game);
            if (UidList.Contains(lastUid))
            {
                SelectUid = lastUid;
            }
            else
            {
                SelectUid = UidList.FirstOrDefault();
            }
            if (UidList.Count == 0)
            {
                StackPanel_Emoji.Visibility = Visibility.Visible;
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Initialize");
        }
    }



    /// <summary>
    /// 卡池卡片区域的滚轮事件处理：让滚轮「只影响竖直方向」。
    /// <para>拖拽中：交给 <see cref="_dragReorder"/>.HandleWheel 横向滚动，便于把卡片拖到视口外的卡池处（仅 active drag 生效）。</para>
    /// <para>非拖拽：一律吞掉滚轮。落在某卡记录列表上的竖直滚轮已被该卡内部 ScrollViewer 处理、不会冒泡到此；
    /// 落在卡片间隙 / 等高短卡留白 / 列表滚到尽头处的滚轮在此被吞，阻止外层横向 <see cref="ScrollViewer_GachaStats"/>
    /// 把竖直滚轮转成横向滚动。横向翻看卡池请改用底部横向滚动条。</para>
    /// </summary>
    private void Grid_GachaStats_PointerWheelChanged(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        // 拖拽中：用滚轮横向滚动以便把卡片拖到视口外的卡池处。
        if (_dragReorder.HandleWheel(e))
        {
            return;
        }
        // 非拖拽：吞掉滚轮，阻止外层横向 ScrollViewer 把竖直滚轮转成横向滚动 → 滚轮只影响竖直方向。
        e.Handled = true;
    }



    /// <summary>
    /// 打开抽卡记录页时刷新当前游戏的抽卡维基数据（角色/物品信息 + 多语言名称）。
    /// <para>在 <see cref="OnLoaded"/> 末尾被 await 调用（async void，不阻塞页面其他初始化）。</para>
    /// <para>委托 <see cref="GachaItemNameService.RefreshGachaInfoForGameAsync"/>：后台联网获取该游戏<b>全部</b>角色/物品信息。
    /// 当前语言名称缓存未覆盖已知物品 Id 时重拉并回写记录；否则仅当出现新角色/新物品时才写入信息表与名称缓存。
    /// 因此首次使用会全量下载，日常打开页面虽会联网比对、但缓存齐全时通常无需写库。</para>
    /// <para>与「切换游戏」触发点共用同一协调方法，按游戏并发去重；任何异常仅记录日志，不影响页面加载。</para>
    /// </summary>
    private async Task EnsureWikiDataAsync()
    {
        try
        {
            // 打开抽卡页：联网获取全部角色/物品信息并比对；名称缓存不齐则重拉并回写，出现新物品时更新信息表。
            await AppConfig.GetService<GachaItemNameService>().RefreshGachaInfoForGameAsync(CurrentGameBiz);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Ensure wiki data {gameBiz}", CurrentGameBiz);
        }
    }




    /// <summary>打开右侧物品统计面板（SplitView 的 Pane）。由工具栏 "Pane" 按钮绑定。</summary>
    [RelayCommand]
    private void OpenItemStatsPane()
    {
        SplitView_Content.IsPaneOpen = true;
    }




    #region Gacha Stats



    /// <summary>是否启用原神抽卡物品统计视图（x:Load 标志）。</summary>
    public bool EnableGenshinGachaItemStats { get; set => SetProperty(ref field, value); }

    /// <summary>是否启用星穹铁道抽卡物品统计视图（x:Load 标志）。</summary>
    public bool EnableStarRailGachaItemStats { get; set => SetProperty(ref field, value); }

    /// <summary>是否启用绝区零抽卡物品统计视图（x:Load 标志）。</summary>
    public bool EnableZZZGachaItemStats { get; set => SetProperty(ref field, value); }

    /// <summary>卡池筛选列表（DropDownButton 弹出菜单的数据源）。每项绑定一个 CheckBox 控制显示/隐藏。</summary>
    public List<GachaBanner> GachaBanners { get; set => SetProperty(ref field, value); }

    /// <summary>当前 UID 的物品统计列表（右侧 SplitView.Pane 数据源），按抽到次数降序。</summary>
    public List<GachaLogItemEx>? GachaItemStats { get; set => SetProperty(ref field, value); }

    /// <summary>当前 UID 的各卡池统计原始数据（内存缓存）。</summary>
    private List<GachaTypeStats>? gachaTypeStats;

    /// <summary>连续获取抽卡记录失败计数，用于触发"删除缓存文件"提示。</summary>
    private int errorCount = 0;


    /// <summary>
    /// 初始化卡池筛选列表（GachaBanners）。
    /// <para>从 _gachaLogService.QueryGachaTypes 获取当前游戏所有卡池类型，包装成 GachaBanner；</para>
    /// <para>若无用户保存的勾选偏好（首次启动或该游戏从未在抽卡页配置过），默认勾选全部卡池；</para>
    /// <para>若用户此前有保存的筛选，则恢复之；针对版本更新新增的卡池（星铁联动、ZZZ 重映/回响），仅对有旧保存的用户做一次性追加勾选，避免错过新内容，同时持久化更新后的选择。</para>
    /// </summary>
    private void InitializeGachaBanners()
    {
        GachaBanners = _gachaLogService.QueryGachaTypes.Select(x => new GachaBanner(x)).ToList();
        string? banner = AppConfig.GetDisplayGachaBanners(CurrentGameBiz.Game);

        // banner 为 null 表示从未写入过（首次启动）；为 "" 表示用户明确清空过选择。
        bool hadExplicitSetting = banner is not null;

        if (hadExplicitSetting && !string.IsNullOrWhiteSpace(banner))
        {
            var saved = banner.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                              .Select(x => int.TryParse(x, out int v) ? v : int.MinValue)
                              .Where(x => x != int.MinValue)
                              .ToHashSet();
            foreach (GachaBanner b in GachaBanners)
            {
                b.IsSelected = saved.Contains(b.Value);
            }
        }
        // 否则：无保存或保存为空字符串 → 暂不勾选任何（留待下方默认全选或保持清空）。

        // 版本更新一次性追加：仅当用户之前已有保存的筛选时，才把新增卡池类型加入当前选择。
        // 全新用户走“无保存则默认全选”分支，新池自然包含在内。
        bool didPromote = false;
        if (CurrentGameBiz.Game is GameBiz.hkrpg && !AppConfig.GetValue(false, "SavedStarRailBannersAfterCollaborationStarting"))
        {
            if (hadExplicitSetting && !string.IsNullOrWhiteSpace(banner))
            {
                foreach (GachaBanner b in GachaBanners.Where(x => x.Value is 21 or 22))
                {
                    b.IsSelected = true;
                }
            }
            AppConfig.SetValue(true, "SavedStarRailBannersAfterCollaborationStarting");
            didPromote = true;
        }
        if (CurrentGameBiz.Game is GameBiz.nap && !AppConfig.GetValue(false, "SavedZZZBannersSinceVersion2.5"))
        {
            if (hadExplicitSetting && !string.IsNullOrWhiteSpace(banner))
            {
                foreach (GachaBanner b in GachaBanners.Where(x => x.Value is 102 or 103))
                {
                    b.IsSelected = true;
                }
            }
            AppConfig.SetValue(true, "SavedZZZBannersSinceVersion2.5");
            didPromote = true;
        }

        // 首次使用该游戏的抽卡记录页面（无显式保存的 banner 偏好）→ 默认选择全部卡池。
        // 这会让原神、星铁、绝区零在软件首次启动时都显示所有卡池统计卡片。
        if (!hadExplicitSetting)
        {
            foreach (GachaBanner b in GachaBanners)
            {
                b.IsSelected = true;
            }
        }

        // 持久化默认选择（首次）或升级后的追加选择（旧用户），让偏好在下次启动时被记住。
        if (!hadExplicitSetting || didPromote)
        {
            string value = string.Join(',', GachaBanners.Where(x => x.IsSelected).Select(x => x.Value));
            AppConfig.SetDisplayGachaBanners(CurrentGameBiz.Game, value);
        }

        UpdateGachaBannerFilterIndicator();
    }


    /// <summary>用户点击某个卡池复选框 → 实时提交筛选。</summary>
    private void GachaBannerCheckBox_Click(object sender, RoutedEventArgs e)
    {
        ApplyGachaBannerFilter();
    }


    /// <summary>提交卡池筛选：持久化所选卡池并刷新显示（实时生效）。</summary>
    private void ApplyGachaBannerFilter()
    {
        try
        {
            if (GachaBanners is null)
            {
                return;
            }
            string value = string.Join(',', GachaBanners.Where(x => x.IsSelected).Select(x => x.Value));
            AppConfig.SetDisplayGachaBanners(CurrentGameBiz.Game, value);
            if (CurrentGameBiz.Game is GameBiz.hkrpg)
            {
                AppConfig.SetValue(true, "SavedStarRailBannersAfterCollaborationStarting");
            }
            if (CurrentGameBiz.Game is GameBiz.nap)
            {
                AppConfig.SetValue(true, "SavedZZZBannersSinceVersion2.5");
            }
            UpdateDisplayGachaTypeStats(playEntranceAnimation: false);
            UpdateGachaBannerFilterIndicator();
        }
        catch { }
    }


    /// <summary>全选：显示全部卡池。</summary>
    private void GachaBannerSelectAll_Click(object sender, RoutedEventArgs e)
    {
        if (GachaBanners is null)
        {
            return;
        }
        foreach (GachaBanner b in GachaBanners)
        {
            b.IsSelected = true;
        }
        ApplyGachaBannerFilter();
    }


    /// <summary>清除：取消全部勾选（不显示任何卡池）。</summary>
    private void GachaBannerClear_Click(object sender, RoutedEventArgs e)
    {
        if (GachaBanners is null)
        {
            return;
        }
        foreach (GachaBanner b in GachaBanners)
        {
            b.IsSelected = false;
        }
        ApplyGachaBannerFilter();
    }


    /// <summary>反选：逐项翻转勾选状态。</summary>
    private void GachaBannerInvert_Click(object sender, RoutedEventArgs e)
    {
        if (GachaBanners is null)
        {
            return;
        }
        foreach (GachaBanner b in GachaBanners)
        {
            b.IsSelected = !b.IsSelected;
        }
        ApplyGachaBannerFilter();
    }


    /// <summary>筛选生效（非全选）时把筛选按钮图标点亮为强调色，提示「正在筛选」。</summary>
    private void UpdateGachaBannerFilterIndicator()
    {
        try
        {
            bool filtered = GachaBanners is { Count: > 0 } && GachaBanners.Any(x => !x.IsSelected);
            FontIcon_GachaBannerFilter.Foreground = filtered
                ? (Brush)Application.Current.Resources["AccentTextFillColorPrimaryBrush"]
                : (Brush)Application.Current.Resources["TextFillColorPrimaryBrush"];
        }
        catch { }
    }



    /// <summary>
    /// 根据选中的 uid 加载并更新抽卡统计数据。
    /// <para>uid 为空或 0：清空 gachaTypeStats、物品统计与卡片池，显示表情占位；</para>
    /// <para>否则调用服务 GetGachaTypeStats 获取各卡池统计与物品统计，然后触发显示刷新（含入场动画）并隐藏表情。</para>
    /// </summary>
    private void UpdateGachaTypeStats(long? uid)
    {
        try
        {
            if (uid is null or 0)
            {
                gachaTypeStats = null;
                _reconciledStatsSource = null;
                ClearGachaCards();
                GachaItemStats = null;
                StackPanel_Emoji.Visibility = Visibility.Visible;
            }
            else
            {
                (gachaTypeStats, GachaItemStats) = _gachaLogService.GetGachaTypeStats(uid.Value);
                UpdateDisplayGachaTypeStats(playEntranceAnimation: true);
                StackPanel_Emoji.Visibility = Visibility.Collapsed;
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "UpdateGachaTypeStats");
        }
    }


    /// <summary>
    /// 算出「当前应该画在页面上的卡池统计列表」——先按勾选筛选，再按用户拖拽保存的顺序排序。它只算列表，不碰 UI
    /// 获取当前筛选并排序后的卡池统计列表（与 <see cref="UpdateDisplayGachaTypeStats"/> 展示数据一致）。
    /// </summary>
    /// <returns>已选卡池的统计数据；无数据或未选卡池时返回空列表。</returns>
    private List<GachaTypeStats> GetDisplayedGachaTypeStats()
    {
        if (gachaTypeStats is null)
        {
            return [];
        }
        var stats = new List<GachaTypeStats>();
        if (GachaBanners is not null)
        {
            foreach (GachaBanner banner in GachaBanners)
            {
                if (banner.IsSelected
                    && gachaTypeStats.FirstOrDefault(x => x.GachaType == banner.Value) is GachaTypeStats s)
                {
                    stats.Add(s);
                }
            }
        }
        return ApplySavedCardOrder(stats);
    }


    /// <summary>
    /// 根据当前卡池筛选（GachaBanners 勾选状态）和用户拖拽保存的次序，刷新统计卡片的显示。
    /// <para>从 gachaTypeStats 中筛选已选卡池 → ApplySavedCardOrder 稳定排序 → ReconcileGachaCards。</para>
    /// <para>playEntranceAnimation 控制是否播放入场动画（数据刷新时为 true，筛选切换时通常为 false）。</para>
    /// </summary>
    private void UpdateDisplayGachaTypeStats(bool playEntranceAnimation = true)
    {
        if (gachaTypeStats is null)
        {
            return;
        }
        ReconcileGachaCards(GetDisplayedGachaTypeStats(), playEntranceAnimation);
        ShareGachaImageCommand.NotifyCanExecuteChanged();
    }


    /// <summary>
    /// 将当前所选卡池统计渲染为分享图并打开内置图片查看器；记录区按当前视图（列表 / 紧凑图标网格）绘制。
    /// 视频背景通过 AppBackground 捕获当前帧快照（官方视频移除 overlay），渲染器对整个大背景应用浅亚克力 + 卡片亚克力。
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanShareGachaImage))]
    private async Task ShareGachaImageAsync()
    {
        try
        {
            if (SelectUid is not long uid || uid == 0)
            {
                return;
            }
            var stats = GetDisplayedGachaTypeStats();
            if (stats.Count == 0)
            {
                return;
            }

            IsSharingGachaImage = true;

            // 获取当前背景文件路径；视频需捕获快照（返回临时 PNG），图片直接使用原路径。
            string? backgroundFile = BackgroundService.GetCachedBackgroundFile(CurrentGameId);
            if (backgroundFile is not null && BackgroundService.FileIsSupportedVideo(backgroundFile))
            {
                backgroundFile = AppBackground.Current is not null
                    ? await AppBackground.Current.CaptureCurrentBackgroundSnapshotAsync()
                    : null;
            }

            // 强调色须在 UI 线程读取；Win2D 离屏渲染放到后台线程，避免 Application.Current 跨线程 COM 异常。
            Color accentColor = GetShareImageAccentColor();
            GachaRecordViewMode viewMode = _recordViewMode;
            string file = await Task.Run(async () =>
                await GachaShareImageRenderer.RenderAndSaveAsync(stats, CurrentGameBiz, backgroundFile, uid, accentColor, viewMode));
            await new ImageViewWindow2().ShowWindowAsync(this.XamlRoot.ContentIslandEnvironment.AppWindowId, file, false);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Share gacha image");
            InAppToast.MainWindow?.Error(ex);
        }
        finally
        {
            IsSharingGachaImage = false;
        }
    }


    /// <summary>是否允许触发分享图生成。</summary>
    private bool CanShareGachaImage()
        => !IsSharingGachaImage
           && SelectUid is > 0
           && gachaTypeStats is { Count: > 0 }
           && GachaBanners?.Any(x => x.IsSelected) == true;


    /// <summary>在 UI 线程读取主题强调色，供离屏分享图渲染使用。</summary>
    private static Color GetShareImageAccentColor()
    {
        if (Application.Current.Resources["AccentFillColorDefaultBrush"] is SolidColorBrush brush)
        {
            return brush.Color;
        }
        return Color.FromArgb(0xFF, 0x4C, 0x8B, 0xF5);
    }


    /// <summary>把当前展示卡片的卡池次序持久化（拖拽换位提交后回调）。次序 = 面板里可见卡片的子元素顺序。</summary>
    private void SaveGachaCardOrder()
    {
        try
        {
            var order = new List<int>();
            foreach (UIElement child in StackPanel_GachaStats.Children)
            {
                if (child is IGachaStatsDragCard card
                    && child is FrameworkElement { Visibility: Visibility.Visible }
                    && card.WarpTypeStats is { } stats)
                {
                    order.Add(stats.GachaType);
                }
            }
            AppConfig.SetGachaCardOrder(CurrentGameBiz.Game, string.Join(',', order));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Save gacha card order");
        }
    }


    /// <summary>
    /// 按持久化的卡片次序对卡池统计稳定排序：已记录的卡池按记录次序在前，未记录的维持原有相对次序在后。
    /// </summary>
    private List<GachaTypeStats> ApplySavedCardOrder(List<GachaTypeStats> stats)
    {
        try
        {
            string? saved = AppConfig.GetGachaCardOrder(CurrentGameBiz.Game);
            if (string.IsNullOrWhiteSpace(saved))
            {
                return stats;
            }
            var order = saved.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                             .Select(x => int.TryParse(x, out int v) ? v : int.MinValue)
                             .Where(x => x != int.MinValue)
                             .ToList();
            if (order.Count == 0)
            {
                return stats;
            }
            // OrderBy 为稳定排序：键相同（均未记录 = int.MaxValue）的项维持原有相对次序。
            return stats.OrderBy(s =>
            {
                int i = order.IndexOf(s.GachaType);
                return i < 0 ? int.MaxValue : i;
            }).ToList();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Apply saved gacha card order");
            return stats;
        }
    }


    /// <summary>
    /// 抽卡统计卡片的默认宽度，也是按「每页卡池数」均分时的最小宽度：
    /// 紧凑视图每行 5 个图标、平均抽数一行左右两段文字都是按这个宽度排的，再窄会换行或叠字。
    /// </summary>
    private const double GachaStatsCardWidth = 262;


    /// <summary>一页展示的卡池数（当前游戏设置的本页副本）。</summary>
    private int _cardsPerPage = AppConfig.DefaultGachaCardsPerPage;


    /// <summary>卡片宽度更新已排进调度队列、尚未执行。</summary>
    private bool _cardWidthUpdateQueued;


    /// <summary>紧凑视图每行图标数（当前游戏设置的本页副本）；新建卡片时传给卡片。</summary>
    private int _compactColumns = AppConfig.DefaultGachaCompactColumns;


    /// <summary>
    /// 读出当前游戏的「每页卡池数」「紧凑视图每行图标数」，并让设置弹层里的两个下拉框选中对应项（未列出的值按默认值处理）。
    /// 先写字段再选中：选中触发的 SelectionChanged 因数值未变而被忽略。
    /// </summary>
    private void InitializeCardsPerPage()
    {
        ComboBoxItem cardsItem = FindLayoutComboBoxItem(ComboBox_CardsPerPage, AppConfig.GetGachaCardsPerPage(CurrentGameBiz.Game), AppConfig.DefaultGachaCardsPerPage);
        _cardsPerPage = int.Parse((string)cardsItem.Tag);
        ComboBox_CardsPerPage.SelectedItem = cardsItem;
        ComboBoxItem columnsItem = FindLayoutComboBoxItem(ComboBox_CompactColumns, AppConfig.GetGachaCompactColumns(CurrentGameBiz.Game), AppConfig.DefaultGachaCompactColumns);
        _compactColumns = int.Parse((string)columnsItem.Tag);
        ComboBox_CompactColumns.SelectedItem = columnsItem;
    }


    /// <summary>在布局下拉框里找 Tag 等于设置值的项；找不到（含早期测试版存下的 0 = 自动）时取默认值对应的项。</summary>
    /// <param name="comboBox">布局下拉框，各项 Tag 为数值字符串。</param>
    /// <param name="value">设置值。</param>
    /// <param name="defaultValue">默认值，须在下拉项里。</param>
    /// <returns>对应的下拉项。</returns>
    private static ComboBoxItem FindLayoutComboBoxItem(ComboBox comboBox, int value, int defaultValue)
    {
        ComboBoxItem[] items = comboBox.Items.OfType<ComboBoxItem>().ToArray();
        return items.FirstOrDefault(x => x.Tag as string == value.ToString())
               ?? items.First(x => x.Tag as string == defaultValue.ToString());
    }


    /// <summary>「紧凑视图每行图标数」下拉框：持久化；正处于紧凑视图时整卡重建（与切换视图同一路径），列表视图下等切到紧凑时再生效。</summary>
    /// <param name="sender">下拉框。</param>
    /// <param name="e">选择变更参数（未使用，以选中项的 Tag 为准）。</param>
    private void ComboBox_CompactColumns_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        try
        {
            if (ComboBox_CompactColumns.SelectedItem is not ComboBoxItem { Tag: string tag }
                || !int.TryParse(tag, out int columns)
                || columns == _compactColumns)
            {
                return;
            }
            _compactColumns = columns;
            AppConfig.SetGachaCompactColumns(CurrentGameBiz.Game, columns);
            if (_recordViewMode == GachaRecordViewMode.Compact)
            {
                RebuildGachaCardsForViewMode();
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Change gacha compact columns");
        }
    }


    /// <summary>「每页卡池数」下拉框：持久化并立即按新数目调整全部卡片宽度。</summary>
    /// <param name="sender">下拉框。</param>
    /// <param name="e">选择变更参数（未使用，以选中项的 Tag 为准）。</param>
    private void ComboBox_CardsPerPage_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        try
        {
            if (ComboBox_CardsPerPage.SelectedItem is not ComboBoxItem { Tag: string tag }
                || !int.TryParse(tag, out int count)
                || count == _cardsPerPage)
            {
                return;
            }
            _cardsPerPage = count;
            AppConfig.SetGachaCardsPerPage(CurrentGameBiz.Game, count);
            ApplyGachaCardWidth();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Change gacha cards per page");
        }
    }


    /// <summary>
    /// 按「每页卡池数」算卡片宽度：把视口宽度（扣除左右边距与卡片间距）均分，
    /// 按物理像素向下取整，免得布局取整后总宽多出一两个像素、冒出横向滚动条。不小于默认宽度，放不下时照旧横向滚动。
    /// </summary>
    /// <returns>卡片宽度（DIP）。</returns>
    private double GetGachaCardWidth()
    {
        int count = Math.Max(1, _cardsPerPage);
        Thickness margin = Grid_GachaStats.Margin;
        double available = ScrollViewer_GachaStats.ActualWidth - margin.Left - margin.Right - StackPanel_GachaStats.Spacing * (count - 1);
        if (available <= 0)
        {
            return GachaStatsCardWidth;
        }
        double scale = XamlRoot?.RasterizationScale ?? 1;
        double width = Math.Floor(available / count * scale) / scale;
        return Math.Max(GachaStatsCardWidth, width);
    }


    /// <summary>把当前卡片宽度应用到卡片池里的全部卡片（含筛掉隐藏的，重新勾选时宽度已经对了）。</summary>
    private void ApplyGachaCardWidth()
    {
        double width = GetGachaCardWidth();
        foreach (FrameworkElement card in _gachaCardPool.Values)
        {
            card.Width = width;
        }
    }


    /// <summary>卡片区宽度变化时按「每页卡池数」重算卡片宽度。</summary>
    /// <param name="sender">卡片区 ScrollViewer。</param>
    /// <param name="e">尺寸变化参数。</param>
    private void ScrollViewer_GachaStats_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (e.PreviousSize.Width == e.NewSize.Width || _cardWidthUpdateQueued)
        {
            return;
        }
        // 布局回调里同步改子元素尺寸会 fail-fast，推到本轮布局之后
        _cardWidthUpdateQueued = true;
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            _cardWidthUpdateQueued = false;
            ApplyGachaCardWidth();
        });
    }


    /// <summary>顶栏「更新」按钮当前是否收成纯图标。</summary>
    private bool _headerCompact;


    /// <summary>上次文字可见时量下的「更新」文字宽度（含与图标的间距），收起后据此还原展开时的宽度。</summary>
    private double _headerLabelsWidth;


    /// <summary>顶栏重排已排进调度队列、尚未执行。</summary>
    private bool _headerUpdateQueued;


    /// <summary>顶栏、左侧工具或右侧按钮组宽度变化（外语文案、资源胶囊出现、UID 列表变化）时重新判断是否收起按钮文字。</summary>
    /// <param name="sender">尺寸变化的元素。</param>
    /// <param name="e">尺寸变化参数（未使用）。</param>
    private void Header_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (_headerUpdateQueued)
        {
            return;
        }
        // 收起文字会改右侧宽度，不能在布局回调里同步改，推到本轮布局之后
        _headerUpdateQueued = true;
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            _headerUpdateQueued = false;
            UpdateHeaderCompact();
        });
    }


    /// <summary>
    /// 顶栏放不下时把「更新」收成纯图标（文字改为悬停提示），放得下时恢复；「设置」一直是纯图标。
    /// 一律按展开时的宽度判断（收起时用量下的文字宽度补回），收起后右侧变窄不会让判断翻回去、来回切换。
    /// </summary>
    private void UpdateHeaderCompact()
    {
        double available = Grid_Header.ActualWidth;
        if (available <= 0)
        {
            return;
        }
        if (!_headerCompact)
        {
            _headerLabelsWidth = TextBlock_UpdateRecordsLabel.ActualWidth + ((StackPanel)TextBlock_UpdateRecordsLabel.Parent).Spacing;
        }
        double rightWidth = StackPanel_HeaderRight.DesiredSize.Width + (_headerCompact ? _headerLabelsWidth : 0);
        double required = StackPanel_HeaderTools.DesiredSize.Width + Grid_Header.ColumnSpacing + rightWidth;
        bool compact = required > available;
        if (compact == _headerCompact)
        {
            return;
        }
        _headerCompact = compact;
        TextBlock_UpdateRecordsLabel.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        InstantTooltip.SetText(SplitButton_UpdateGachaLog, compact ? Lang.GachaLogPage_UpdateRecords : null);
    }


    /// <summary>
    /// 按「最终展示次序」对齐常驻卡片池与面板子元素：复用已有卡片，只切 Visibility、用 <see cref="UIElementCollection.Move(uint, uint)"/> 重排。
    /// <para>核心优化：_gachaCardPool 作为常驻池，纯筛选（卡池勾选变化）时零重建，仅通过 Visibility + Move 调整可见顺序；</para>
    /// <para>仅当 gachaTypeStats 引用变化（切 UID、数据刷新/导入后）时才调用 ClearGachaCards 彻底重建。</para>
    /// </summary>
    private void ReconcileGachaCards(List<GachaTypeStats> ordered, bool playEntranceAnimation = true)
    {
        Panel panel = StackPanel_GachaStats;

        if (!ReferenceEquals(gachaTypeStats, _reconciledStatsSource))
        {
            ClearGachaCards();
            _reconciledStatsSource = gachaTypeStats;
        }

        for (int i = 0; i < ordered.Count; i++)
        {
            //重要：开始和子页面交互
            FrameworkElement card = GetOrCreateGachaCard(ordered[i]);
            card.Visibility = Visibility.Visible;

            int current = panel.Children.IndexOf(card);
            if (current < 0)
            {
                // 插入时用 Math.Min 防止索引越界（极端情况下面板子元素数量可能少于 i）。
                panel.Children.Insert(Math.Min(i, panel.Children.Count), card);
            }
            else if (current != i)
            {
                panel.Children.Move((uint)current, (uint)i);
            }
        }

        // 隐藏未被选中的卡片。把不在 visible 中的卡片设为 Collapsed。
        var visible = new HashSet<int>();
        foreach (GachaTypeStats s in ordered)
        {
            visible.Add(s.GachaType);
        }
        foreach (KeyValuePair<int, FrameworkElement> kv in _gachaCardPool)
        {
            if (!visible.Contains(kv.Key))
            {
                kv.Value.Visibility = Visibility.Collapsed;
            }
        }

        // 按需播放入场动画。
        if (playEntranceAnimation && EntranceAnimation.AnimationsEnabled())
        {
            for (int i = 0; i < ordered.Count; i++)
            {
                if (_gachaCardPool.TryGetValue(ordered[i].GachaType, out FrameworkElement? card))
                {
                    EntranceAnimation.PlayItem(card, i);
                }
            }
        }
    }


    /// <summary>取池中卡片；没有则按当前游戏建对应类型卡片，赋数据/宽度、挂拖拽手柄后入池（尚未加入面板）。</summary>
    private FrameworkElement GetOrCreateGachaCard(GachaTypeStats stats)
    {
        if (_gachaCardPool.TryGetValue(stats.GachaType, out FrameworkElement? existing))
        {
            return existing;
        }
        IGachaStatsDragCard card;
        if (IsZZZGachaStatsCardVisible)
        {
            //创建卡片控件
            card = new ZZZGachaStatsCard();
        }
        else
        {
            card = new GachaStatsCard();
        }
        FrameworkElement element = (FrameworkElement)card;
        element.Width = GetGachaCardWidth();
        element.DataContext = stats;     // 供拖拽手柄识别其卡池数据
        card.RecordViewMode = _recordViewMode; // 须在加入可视化树前赋值：紧凑模式要在记录列表生成容器前换好面板与模板
        card.GroupByVersion = _groupByVersion; // 同上，且须早于 WarpTypeStats：卡片按它选模板与数据源
        card.CompactColumns = _compactColumns; // 紧凑视图的方块面板第一次测量时读取
        card.WarpTypeStats = stats;      // 须在加入可视化树前赋值，卡片内 OneTime x:Bind 才能取到
        _dragReorder.Attach(card.DragHandle);
        _gachaCardPool[stats.GachaType] = element;
        return element;
    }


    /// <summary>
    /// 标题栏视图切换回调：选中项变化时持久化新视图并重建卡片。
    /// <para>构造函数赋初值、Segmented 首次应用模板时回写选中项也会触发本事件，模式未变则直接忽略；
    /// 单选模式下 Ctrl+点击会取消选中（索引为 -1），此时恢复为当前模式。</para>
    /// </summary>
    /// <param name="sender">视图切换 Segmented。</param>
    /// <param name="e">选择变更参数（未使用，以 SelectedIndex 为准）。</param>
    private void Segmented_RecordViewMode_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        int index = Segmented_RecordViewMode.SelectedIndex;
        if (index < 0)
        {
            // 延后恢复，避免在选择变更回调里重入修改选中项。
            DispatcherQueue.TryEnqueue(() => Segmented_RecordViewMode.SelectedIndex = (int)_recordViewMode);
            return;
        }
        GachaRecordViewMode mode = index == (int)GachaRecordViewMode.Compact ? GachaRecordViewMode.Compact : GachaRecordViewMode.List;
        if (mode == _recordViewMode)
        {
            return;
        }
        _recordViewMode = mode;
        AppConfig.GachaRecordViewMode = mode;
        RebuildGachaCardsForViewMode();
    }


    /// <summary>
    /// 「按版本分组」开关按钮：持久化并重建卡片（与切换视图同一路径）。
    /// </summary>
    /// <param name="sender">开关按钮。</param>
    /// <param name="e">路由事件参数（未使用）。</param>
    private async void ToggleButton_GroupByVersion_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            bool value = ToggleButton_GroupByVersion.IsChecked == true;
            if (value == _groupByVersion)
            {
                return;
            }
            _groupByVersion = value;
            AppConfig.GachaGroupByVersion = value;
            if (value && !_gachaLogService.HasVersionSchedule)
            {
                // 本地还没有版本表：先拉一次，拿到后要重新计算统计才有分组
                await _gachaLogService.RefreshVersionScheduleAsync();
                if (!_gachaLogService.HasVersionSchedule)
                {
                    InAppToast.MainWindow?.Warning(null, Lang.GachaLogPage_VersionScheduleUnavailable);
                    return;
                }
                UpdateGachaTypeStats(SelectUid);
                return;
            }
            RebuildGachaCardsForViewMode();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Toggle group by version");
        }
    }


    /// <summary>
    /// 视图模式变化后重建全部卡片：清掉上次重建所基于的数据引用，让 <see cref="ReconcileGachaCards"/> 走与切换 UID 相同的整体重建路径，
    /// 新卡片在入树前按 <see cref="_recordViewMode"/> 配置记录区。
    /// </summary>
    /// <remarks>
    /// 不在运行中替换已有卡片的 ItemsPanel：本页有跨 DPI 布局崩溃的历史，整卡重建最稳。代价是 5★/4★ 选项卡与列表滚动位置复位。
    /// </remarks>
    private void RebuildGachaCardsForViewMode()
    {
        try
        {
            if (gachaTypeStats is null)
            {
                return;
            }
            _reconciledStatsSource = null;
            UpdateDisplayGachaTypeStats(playEntranceAnimation: true);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Rebuild gacha cards for view mode {mode}", _recordViewMode);
        }
    }


    /// <summary>清空卡片池与面板子元素（数据刷新/切 uid/离开页面）：解绑手柄并移除子元素，触发卡片 Unloaded 释放其内部绑定。</summary>
    private void ClearGachaCards()
    {
        foreach (FrameworkElement card in _gachaCardPool.Values)
        {
            if (card is IGachaStatsDragCard dragCard)
            {
                _dragReorder.Detach(dragCard.DragHandle);
            }
        }
        _gachaCardPool.Clear();
        StackPanel_GachaStats?.Children.Clear();
    }



    #endregion



    #region Get Gacha



    /// <summary>
    /// 更新抽卡记录（SplitButton 主命令）。
    /// <para><b>输入：</b><paramref name="param"/> — 可选参数：
    /// <c>"cache"</c> 使用已缓存的 URL 更新；<c>"all"</c> 更新全部记录；<c>null</c> 从游戏 Web 缓存获取最新 URL。</para>
    /// <para><b>副作用：</b>调用 <see cref="UpdateGachaLogInternalAsync"/> 执行网络请求；失败时通过 InAppToast 提示用户；连续失败达到阈值时建议删除缓存。</para>
    /// </summary>
    [RelayCommand]
    private async Task UpdateGachaLogAsync(string? param = null)
    {
        try
        {
            string? url = null;
            if (param is "cache")
            {
                if (SelectUid is null or 0)
                {
                    return;
                }
                url = _gachaLogService.GetGachaLogUrlByUid(SelectUid.Value);
                if (string.IsNullOrWhiteSpace(url))
                {
                    // 无法找到 uid {uid} 的已缓存 URL
                    InAppToast.MainWindow?.Warning(null, string.Format(Lang.GachaLogPage_CannotFindSavedURLOfUid, SelectUid));
                    return;
                }
            }
            else
            {
                var path = GameLauncherService.GetGameInstallPath(CurrentGameId);
                if (!Directory.Exists(path))
                {
                    // 游戏未安装
                    InAppToast.MainWindow?.Warning(null, Lang.GachaLogPage_GameNotInstalled);
                    return;
                }
                InfoBar? validatingBar = null;
                try
                {
                    // 多候选 URL 校验：优先使用仍有效的 authkey，减少误删缓存
                    validatingBar = new InfoBar
                    {
                        Severity = InfoBarSeverity.Informational,
                        Message = Lang.GachaLogPage_ValidatingGachaUrl,
                        Background = Application.Current.Resources["CustomAcrylicBrush"] as Brush,
                        IsOpen = true,
                    };
                    InAppToast.MainWindow?.Show(validatingBar);
                    url = await _gachaLogService.GetValidatedGachaLogUrlFromWebCacheAsync(CurrentGameBiz, path);
                }
                catch (GachaApiException ex) when (ex.IsAuthkeyExpired)
                {
                    errorCount++;
                    if (errorCount > 1 && IsGachaCacheFileExists())
                    {
                        errorCount = 0;
                        InAppToast.MainWindow?.ShowWithButton(InfoBarSeverity.Warning,
                                                              Lang.GachaLogPage_AlwaysFailedToGetGachaRecords,
                                                              Lang.GachaLogPage_RestartGameAfterDeletingTheCacheFolder,
                                                              Lang.GachaLogPage_DeleteCacheFolder,
                                                              () => _ = DeleteGachaCacheFolderAsync());
                    }
                    else
                    {
                        ShowGachaFeedback(MiHoYoApiErrorFeedbackFactory.Create(ex, MiHoYoApiContext.GachaLog));
                    }
                    return;
                }
                finally
                {
                    // 无论成功、无候选还是异常，都关掉校验条（含外层 catch 前漏关）
                    if (validatingBar is not null)
                    {
                        validatingBar.IsOpen = false;
                    }
                }
                if (string.IsNullOrWhiteSpace(url))
                {
                    // 无法找到 URL，请在游戏中打开抽卡记录页面
                    errorCount++;
                    if (errorCount > 2 && IsGachaCacheFileExists())
                    {
                        errorCount = 0;
                        InAppToast.MainWindow?.ShowWithButton(InfoBarSeverity.Warning,
                                                              Lang.GachaLogPage_AlwaysFailedToGetGachaRecords,
                                                              Lang.GachaLogPage_RestartGameAfterDeletingTheCacheFolder,
                                                              Lang.GachaLogPage_DeleteCacheFolder,
                                                              () => _ = DeleteGachaCacheFolderAsync());
                    }
                    else
                    {
                        InAppToast.MainWindow?.Warning(null, Lang.GachaLogPage_CannotFindURL);
                    }
                    return;
                }
            }
            await UpdateGachaLogInternalAsync(url, param is "all");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Update gacha log");
            InAppToast.MainWindow?.Error(ex);
        }
    }




    /// <summary>
    /// 执行实际的抽卡记录网络请求（带进度 InfoBar 和取消支持）。
    /// <para><b>输入：</b><paramref name="url"/> — 抽卡 API 完整 URL（含 authkey）；
    /// <paramref name="all"/> — 是否拉取全部记录（默认 false 仅拉取最新）。</para>
    /// <para><b>副作用：</b>通过 <see cref="_gachaLogService"/>.GetGachaLogAsync 拉取数据写入本地数据库；
    /// 成功后刷新 UID 列表与统计卡片；可取消（TaskCanceledException 仅记录日志）。
    /// 失败时关闭进度条并另弹错误反馈，避免「正在获取 UID」常驻。</para>
    /// </summary>
    private async Task UpdateGachaLogInternalAsync(string url, bool all = false)
    {
        InfoBar? progressInfoBar = null;
        // 成功或用户取消后短暂保留进度条（Success / 已取消文案）再自动关闭；失败则在 finally 关闭
        bool keepProgressInfoBar = false;
        try
        {
            // 有效 authkey 时按 UID 缓存 URL；近 6 个月无记录则返回 0 且不落库
            await _gachaLogService.GetUidFromGachaLogUrl(url);
            var cancelSource = new CancellationTokenSource();
            var button = new Button
            {
                // 取消
                Content = Lang.Common_Cancel,
                HorizontalAlignment = HorizontalAlignment.Right,
            };
            var infoBar = new InfoBar
            {
                Severity = InfoBarSeverity.Informational,
                Background = Application.Current.Resources["CustomAcrylicBrush"] as Brush,
                ActionButton = button,
            };
            button.Click += (_, _) =>
            {
                cancelSource.Cancel();
                // 操作已取消
                infoBar.Message = Lang.GachaLogPage_OperationCanceled;
                infoBar.ActionButton = null;
            };
            progressInfoBar = infoBar;
            InAppToast.MainWindow?.Show(infoBar);
            var progress = new Progress<string>((str) => infoBar.Message = str);
            var newUid = await _gachaLogService.GetGachaLogAsync(url, all, CurrentLanguage, progress, cancelSource.Token);
            // 近 6 个月无记录时服务返回 0，不要写成「Uid 0」
            infoBar.Title = newUid > 0 ? $"Uid {newUid}" : null;
            infoBar.Severity = InfoBarSeverity.Success;
            infoBar.ActionButton = null;
            keepProgressInfoBar = true;
            InAppToast.DismissAfter(infoBar);
            ApplyFetchedGachaUid(newUid);
        }
        catch (TaskCanceledException)
        {
            _logger.LogInformation("Get gacha log canceled");
            MarkProgressInfoBarCanceled(progressInfoBar);
            keepProgressInfoBar = true;
            InAppToast.DismissAfter(progressInfoBar);
        }
        catch (GachaApiException ex)
        {
            _logger.LogWarning("Request mihoyo api error: {error}", ex.Message);
            if (ex.IsAuthkeyExpired)
            {
                // authkey timeout
                // 请在游戏中打开抽卡记录页面后再重试
                errorCount++;
                if (errorCount > 1 && IsGachaCacheFileExists())
                {
                    errorCount = 0;
                    InAppToast.MainWindow?.ShowWithButton(InfoBarSeverity.Warning,
                                                          Lang.GachaLogPage_AlwaysFailedToGetGachaRecords,
                                                          Lang.GachaLogPage_RestartGameAfterDeletingTheCacheFolder,
                                                          Lang.GachaLogPage_DeleteCacheFolder,
                                                          () => _ = DeleteGachaCacheFolderAsync());
                }
                else
                {
                    ShowGachaFeedback(MiHoYoApiErrorFeedbackFactory.Create(ex, MiHoYoApiContext.GachaLog));
                }
            }
            else
            {
                ShowGachaFeedback(MiHoYoApiErrorFeedbackFactory.Create(ex, MiHoYoApiContext.GachaLog));
            }
        }
        catch (System.Net.Http.HttpRequestException ex)
        {
            _logger.LogWarning(ex, "Request gacha log HTTP error");
            ShowGachaFeedback(MiHoYoApiErrorFeedbackFactory.Create(ex, MiHoYoApiContext.GachaLog));
        }
        finally
        {
            if (!keepProgressInfoBar)
            {
                DismissProgressInfoBar(progressInfoBar);
            }
        }
    }


    /// <summary>
    /// 将拉取到的 UID 加入列表并选中。
    /// <para><paramref name="uid"/> ≤ 0 表示接口近 6 个月无记录，无法解析玩家 UID，不写入列表。</para>
    /// </summary>
    /// <param name="uid">本次拉取得到的 UID。</param>
    private void ApplyFetchedGachaUid(long uid)
    {
        if (uid <= 0)
        {
            return;
        }
        UidList ??= [];
        if (SelectUid == uid)
        {
            UpdateGachaTypeStats(uid);
            return;
        }
        if (!UidList.Contains(uid))
        {
            UidList.Add(uid);
        }
        SelectUid = uid;
    }


    /// <summary>
    /// 从米游社/HoYoLAB 同步抽卡记录。
    /// <list type="bullet">
    /// <item>绝区零：国服/国际服均走战绩 <c>gacha_record</c> 接口（ZZZGachaService）。</item>
    /// <item>原神：仅国服与 B 服；stoken 调 genAuthKey 后走 public-operation 抽卡接口。</item>
    /// <item>星铁：不提供此入口（社区无可用端到端 genAuthKey 实现）。</item>
    /// </list>
    /// <para><b>输入：</b><paramref name="param"/> — <c>"all"</c> 同步全部记录，否则仅增量。</para>
    /// </summary>
    [RelayCommand]
    private async Task SyncFromMiyousheAsync(string? param = null)
    {
        InfoBar? progressInfoBar = null;
        bool keepProgressInfoBar = false;
        GameRecordRole? role = null;
        GameBiz roleGameBiz = default;
        try
        {
            bool isZzz = CurrentGameBiz.Game == GameBiz.nap;
            bool isGenshinCn = CurrentGameBiz.Game == GameBiz.hk4e
                && (CurrentGameBiz.IsChinaServer() || CurrentGameBiz.IsBilibili());
            if (!isZzz && !isGenshinCn)
            {
                InAppToast.MainWindow?.Warning(null, Lang.GachaLogPage_OnlySupportZZZCNServer);
                return;
            }

            // B 服角色在米游社绑定表中仍记为 _cn
            roleGameBiz = CurrentGameBiz.Value switch
            {
                GameBiz.nap_bilibili => GameBiz.nap_cn,
                GameBiz.hk4e_bilibili => GameBiz.hk4e_cn,
                _ => CurrentGameBiz,
            };
            role = await PickGachaSyncRoleAsync(roleGameBiz);
            if (role is null)
            {
                return;
            }
            // 原神 genAuthKey 必须 stoken+mid（短信验证码登录会写入；纯 cookie_token 手动登录通常没有）
            if (isGenshinCn && !CookieHasSTokenAndMid(role.Cookie ?? ""))
            {
                InAppToast.MainWindow?.Warning(null, Lang.GachaLogPage_CurrentAccountMissingCookiePleaseReloginMiyoushe);
                WeakReferenceMessenger.Default.Send(new MainViewNavigateMessage(typeof(GameRecordPage)));
                return;
            }
            _gameRecordService.SetLastSelectGachaSyncRole(roleGameBiz, role);
            var cancelSource = new CancellationTokenSource();
            var infoBar = ShowCancelableProgressInfoBar(cancelSource);
            progressInfoBar = infoBar;
            IProgress<string> progress = new Progress<string>((str) => infoBar.Message = str);

            long uid;
            if (isZzz)
            {
                if (_gachaLogService is not ZZZGachaService zzzGachaService)
                {
                    throw new InvalidOperationException($"Current gacha service type is {_gachaLogService.GetType().Name}.");
                }
                uid = await zzzGachaService.GetGachaLogByGameRecordAsync(role, param is "all", CurrentLanguage, progress, cancelSource.Token);
            }
            else
            {
                // 原神：genAuthKey → 拼 URL → 复用现有 GetGachaLogAsync 分页逻辑
                progress.Report(Lang.GachaLogService_GettingUid);
                var authKey = await _gameRecordService.GenAuthKeyAsync(role, cancelSource.Token);
                string url = GameRecordService.BuildGachaLogUrlFromAuthKey(CurrentGameBiz, role, authKey, CurrentLanguage);
                uid = await _gachaLogService.GetGachaLogAsync(url, param is "all", CurrentLanguage, progress, cancelSource.Token);
                // 战绩角色已有真实 UID：无记录时仍缓存 URL，便于短时内增量更新
                long urlUid = uid > 0 ? uid : role.Uid;
                if (urlUid > 0)
                {
                    _gachaLogService.SaveGachaLogUrl(urlUid, url);
                }
            }

            // 接口无记录时 GetGachaLogAsync 返回 0，标题改用战绩角色 UID
            long displayUid = uid > 0 ? uid : role.Uid;
            infoBar.Title = displayUid > 0 ? $"Uid {displayUid}" : null;
            infoBar.Severity = InfoBarSeverity.Success;
            infoBar.ActionButton = null;
            keepProgressInfoBar = true;
            InAppToast.DismissAfter(infoBar);
            ApplyFetchedGachaUid(uid);
            // 本地已有该 UID 时刷新统计（增量 0 条也要更新当前页）
            if (uid <= 0 && role.Uid > 0 && SelectUid == role.Uid)
            {
                UpdateGachaTypeStats(role.Uid);
            }
        }
        catch (OperationCanceledException)
        {
            _logger.LogInformation("Sync gacha record from miyoushe canceled");
            MarkProgressInfoBarCanceled(progressInfoBar);
            keepProgressInfoBar = true;
            InAppToast.DismissAfter(progressInfoBar);
        }
        catch (miHoYoApiException ex)
        {
            _logger.LogWarning(ex, "Sync gacha record from miyoushe error ({retcode})", ex.ReturnCode);
            GameRecordPage.HandleMiHoYoApiException(ex, roleGameBiz, role);
        }
        catch (GachaApiException ex)
        {
            _logger.LogWarning(ex, "Sync gacha record from miyoushe gacha api error ({retcode})", ex.ReturnCode);
            ShowGachaFeedback(MiHoYoApiErrorFeedbackFactory.Create(ex, MiHoYoApiContext.GachaLog));
        }
        catch (NotSupportedException ex)
        {
            _logger.LogWarning(ex, "Sync gacha record from miyoushe is not supported");
            InAppToast.MainWindow?.Warning(null, ex.Message);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Sync gacha record from miyoushe");
            InAppToast.MainWindow?.Error(ex);
        }
        finally
        {
            // 失败（含 genAuthKey / getGachaLog 报错）必须关掉进度条，避免与错误 Toast 叠成常驻「正在获取 UID」
            if (!keepProgressInfoBar)
            {
                DismissProgressInfoBar(progressInfoBar);
            }
        }
    }


    /// <summary>
    /// 绝区零：先增量同步，再用米游社 / HoYoLAB 官方抽卡统计补全超出记录保留期的老记录
    /// （S 级按官方物品与时间写入，A/B 级只补数量），完成后按频段展示补全结果。
    /// </summary>
    [RelayCommand]
    private async Task FillFromOfficialStatsAsync()
    {
        InfoBar? progressInfoBar = null;
        bool keepProgressInfoBar = false;
        GameRecordRole? role = null;
        GameBiz roleGameBiz = default;
        try
        {
            if (CurrentGameBiz.Game != GameBiz.nap || _gachaLogService is not ZZZGachaService zzzGachaService)
            {
                return;
            }
            var confirmDialog = new ContentDialog
            {
                Title = CurrentGameBiz == GameBiz.nap_global ? Lang.GachaLogPage_FillFromHoYoLAB : Lang.GachaLogPage_FillFromMiyoushe,
                Content = new TextBlock
                {
                    Text = Lang.GachaLogPage_FillMissingRecordsConfirm,
                    TextWrapping = TextWrapping.Wrap,
                },
                PrimaryButtonText = Lang.Common_Confirm,
                SecondaryButtonText = Lang.Common_Cancel,
                DefaultButton = ContentDialogButton.Primary,
                XamlRoot = this.XamlRoot,
            };
            if (await confirmDialog.ShowAsync() is not ContentDialogResult.Primary)
            {
                return;
            }
            // B 服角色在米游社绑定表中仍记为 _cn
            roleGameBiz = CurrentGameBiz.Value == GameBiz.nap_bilibili ? GameBiz.nap_cn : CurrentGameBiz;
            role = await PickGachaSyncRoleAsync(roleGameBiz);
            if (role is null)
            {
                return;
            }
            _gameRecordService.SetLastSelectGachaSyncRole(roleGameBiz, role);
            var cancelSource = new CancellationTokenSource();
            var infoBar = ShowCancelableProgressInfoBar(cancelSource);
            progressInfoBar = infoBar;
            IProgress<string> progress = new Progress<string>((str) => infoBar.Message = str);

            ZZZGachaFillSummary summary = await zzzGachaService.FillMissingFromOfficialStatsAsync(role, CurrentLanguage, progress, cancelSource.Token);

            infoBar.Title = $"Uid {summary.Uid}";
            infoBar.Message = summary.Message;
            infoBar.Severity = summary.HasWarning ? InfoBarSeverity.Warning : InfoBarSeverity.Success;
            infoBar.ActionButton = null;
            keepProgressInfoBar = true;
            // 多个频段的结果要多留一会儿
            InAppToast.DismissAfter(infoBar, summary.HasWarning ? 15000 : 8000);
            ApplyFetchedGachaUid(summary.Uid);
        }
        catch (OperationCanceledException)
        {
            _logger.LogInformation("Fill gacha records from official stats canceled");
            MarkProgressInfoBarCanceled(progressInfoBar);
            keepProgressInfoBar = true;
            InAppToast.DismissAfter(progressInfoBar);
        }
        catch (miHoYoApiException ex)
        {
            _logger.LogWarning(ex, "Fill gacha records from official stats error ({retcode})", ex.ReturnCode);
            GameRecordPage.HandleMiHoYoApiException(ex, roleGameBiz, role);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Fill gacha records from official stats");
            InAppToast.MainWindow?.Error(ex);
        }
        finally
        {
            if (!keepProgressInfoBar)
            {
                DismissProgressInfoBar(progressInfoBar);
            }
        }
    }


    /// <summary>
    /// 取米游社 / HoYoLAB 同步用的战绩角色：没有角色时提示并跳到战绩页，多个时弹窗选择，Cookie 为空时提示。
    /// </summary>
    /// <param name="roleGameBiz">角色对应的 GameBiz（B 服已换成 _cn）。</param>
    /// <returns>选中的角色；无可用角色或用户取消返回 null。</returns>
    private async Task<GameRecordRole?> PickGachaSyncRoleAsync(GameBiz roleGameBiz)
    {
        var roles = _gameRecordService.GetGameRoles(roleGameBiz);
        if (roles.Count == 0)
        {
            InAppToast.MainWindow?.Warning(null, Lang.GachaLogPage_PleaseLoginMiyousheAndAddZZZRole);
            WeakReferenceMessenger.Default.Send(new MainViewNavigateMessage(typeof(GameRecordPage)));
            return null;
        }
        GameRecordRole? role = roles.Count == 1 ? roles[0] : await SelectMiyousheRoleAsync(roles, roleGameBiz);
        if (role is null)
        {
            return null;
        }
        if (string.IsNullOrWhiteSpace(role.Cookie))
        {
            InAppToast.MainWindow?.Warning(null, Lang.GachaLogPage_CurrentAccountMissingCookiePleaseReloginMiyoushe);
            return null;
        }
        return role;
    }


    /// <summary>
    /// 弹出带「取消」按钮的进度 InfoBar；点取消会触发 <paramref name="cancelSource"/> 并改为「操作已取消」。
    /// </summary>
    /// <param name="cancelSource">取消令牌源。</param>
    /// <returns>已显示的 InfoBar。</returns>
    private static InfoBar ShowCancelableProgressInfoBar(CancellationTokenSource cancelSource)
    {
        var button = new Button
        {
            // 取消
            Content = Lang.Common_Cancel,
            HorizontalAlignment = HorizontalAlignment.Right,
        };
        var infoBar = new InfoBar
        {
            Severity = InfoBarSeverity.Informational,
            Background = Application.Current.Resources["CustomAcrylicBrush"] as Brush,
            ActionButton = button,
        };
        button.Click += (_, _) =>
        {
            cancelSource.Cancel();
            // 操作已取消
            infoBar.Message = Lang.GachaLogPage_OperationCanceled;
            infoBar.ActionButton = null;
        };
        InAppToast.MainWindow?.Show(infoBar);
        return infoBar;
    }


    /// <summary>
    /// 关闭拉取进度 InfoBar（失败路径用），避免 duration=0 的进度条常驻。
    /// </summary>
    /// <param name="infoBar">进度条；为 null 时无操作。</param>
    private static void DismissProgressInfoBar(InfoBar? infoBar)
    {
        if (infoBar is null)
        {
            return;
        }
        try
        {
            infoBar.ActionButton = null;
            infoBar.IsOpen = false;
        }
        catch
        {
            // UI 已卸载时忽略
        }
    }


    /// <summary>
    /// 将进度 InfoBar 标为已取消（保留可见文案，去掉取消按钮）。
    /// </summary>
    /// <param name="infoBar">进度条；为 null 时无操作。</param>
    private static void MarkProgressInfoBarCanceled(InfoBar? infoBar)
    {
        if (infoBar is null)
        {
            return;
        }
        try
        {
            infoBar.Message = Lang.GachaLogPage_OperationCanceled;
            infoBar.ActionButton = null;
        }
        catch
        {
            // UI 已卸载时忽略
        }
    }


    /// <summary>
    /// 判断 Cookie 是否同时包含 genAuthKey 所需的 stoken 与 mid。
    /// </summary>
    /// <param name="cookie">角色 Cookie 原文。</param>
    /// <returns>两者均非空时为 true。</returns>
    private static bool CookieHasSTokenAndMid(string cookie)
    {
        bool hasStoken = false;
        bool hasMid = false;
        foreach (string part in cookie.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            int eq = part.IndexOf('=');
            if (eq <= 0)
            {
                continue;
            }
            string key = part[..eq].Trim();
            string value = part[(eq + 1)..].Trim();
            if (key.Equals("stoken", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(value))
            {
                hasStoken = true;
            }
            else if (key.Equals("mid", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(value))
            {
                hasMid = true;
            }
        }
        return hasStoken && hasMid;
    }



    /// <summary>
    /// 显示祈愿记录接口反馈。authkey 失效时仅展示错误信息，不再弹出「输入新链接」恢复按钮（可通过菜单「通过 URL 更新」手动处理）。
    /// </summary>
    /// <param name="feedback">已按祈愿记录场景分类的错误反馈。</param>
    private void ShowGachaFeedback(MiHoYoApiErrorFeedback feedback)
    {
        MiHoYoApiErrorFeedbackFactory.Show(feedback);
    }

    /// <summary>
    /// 弹出 ComboBox 对话框让用户选择米游社/HoYoLAB 角色。
    /// <para><b>输入：</b><paramref name="roles"/> — 游戏角色列表；<paramref name="roleGameBiz"/> — 角色对应的 GameBiz。</para>
    /// <para><b>返回值：</b>用户选中的 <see cref="GameRecordRole"/>，取消则返回 null。</para>
    /// </summary>
    private async Task<GameRecordRole?> SelectMiyousheRoleAsync(List<GameRecordRole> roles, GameBiz roleGameBiz)
    {
        var items = roles.Select(role => new MiyousheRoleItem(role)).ToList();
        MiyousheRoleItem? selectedItem = null;
        if (SelectUid is long currentUid && currentUid > 0)
        {
            selectedItem = items.FirstOrDefault(x => x.Role.Uid == currentUid);
        }
        var selectedRole = _gameRecordService.GetLastSelectGachaSyncRoleOrTheFirstOne(roleGameBiz);
        selectedItem ??= items.FirstOrDefault(x =>
            selectedRole is not null
            && x.Role.Uid == selectedRole.Uid);
        var comboBox = new ComboBox
        {
            MinWidth = 420,
            ItemsSource = items,
            DisplayMemberPath = nameof(MiyousheRoleItem.DisplayText),
            SelectedItem = selectedItem ?? items.FirstOrDefault(),
        };
        var panel = new StackPanel
        {
            Spacing = 8,
        };
        panel.Children.Add(new TextBlock
        {
            Text = Lang.GachaLogPage_SelectMiyousheRoleDescription,
            TextWrapping = TextWrapping.Wrap,
        });
        panel.Children.Add(comboBox);
        var dialog = new ContentDialog
        {
            Title = Lang.GachaLogPage_SelectMiyousheRole,
            Content = panel,
            PrimaryButtonText = Lang.Common_Confirm,
            SecondaryButtonText = Lang.Common_Cancel,
            DefaultButton = ContentDialogButton.Primary,
            IsPrimaryButtonEnabled = comboBox.SelectedItem is not null,
            XamlRoot = this.XamlRoot,
        };
        comboBox.SelectionChanged += (_, _) => dialog.IsPrimaryButtonEnabled = comboBox.SelectedItem is not null;
        if (await dialog.ShowAsync() is not ContentDialogResult.Primary)
        {
            return null;
        }
        if (comboBox.SelectedItem is not MiyousheRoleItem item)
        {
            InAppToast.MainWindow?.Warning(null, Lang.GachaLogPage_PleaseSelectMiyousheRole);
            return null;
        }
        return item.Role;
    }


    private sealed class MiyousheRoleItem
    {
        public GameRecordRole Role { get; }

        public string DisplayText { get; }

        public MiyousheRoleItem(GameRecordRole role)
        {
            Role = role;
            DisplayText = $"{role.Nickname} ({role.Uid}) | {role.RegionName}";
        }
    }



    /// <summary>
    /// 通过 URL 更新抽卡记录：弹出对话框，预填当前 UID 已保存的 URL（若有），可直接确认或粘贴新 URL 后拉取。
    /// <para><b>副作用：</b>弹出 ContentDialog；确认后调用 <see cref="UpdateGachaLogInternalAsync"/> 拉取数据。</para>
    /// </summary>
    [RelayCommand]
    private async Task InputUrlAsync()
    {
        try
        {
            var textbox = new TextBox { MinWidth = 400 };
            // 预填当前 UID 已保存的 URL，合并「更新保存的 URL」与「输入 URL」
            if (SelectUid is > 0)
            {
                var saved = _gachaLogService.GetGachaLogUrlByUid(SelectUid.Value);
                if (!string.IsNullOrWhiteSpace(saved))
                {
                    textbox.Text = saved;
                }
            }
            var dialog = new ContentDialog
            {
                // 通过 URL 更新
                Title = Lang.GachaLogPage_InputURL,
                Content = textbox,
                // 确认
                PrimaryButtonText = Lang.Common_Confirm,
                // 取消
                SecondaryButtonText = Lang.Common_Cancel,
                DefaultButton = ContentDialogButton.Primary,
                XamlRoot = this.XamlRoot,
            };
            var result = await dialog.ShowAsync();
            if (result == ContentDialogResult.Primary)
            {
                var url = textbox.Text;
                if (!string.IsNullOrWhiteSpace(url))
                {
                    await UpdateGachaLogInternalAsync(url);
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Input url");
            InAppToast.MainWindow?.Error(ex);
        }
    }




    /// <summary>打开云游戏抽卡窗口（通过云游戏方式获取抽卡 URL）。</summary>
    [RelayCommand]
    private void OpenCloudGameWindow()
    {
        try
        {
            new CloudGameGachaWindow { GameBiz = CurrentGameBiz }.Activate();
        }
        catch { }
    }



    #endregion



    #region Gacha Setting Panel


    /// <summary>
    /// 将当前 UID 的抽卡 URL 复制到剪贴板。
    /// <para><b>副作用：</b>复制成功后按钮图标短暂变为 ✓（1 秒后恢复）。</para>
    /// </summary>
    [RelayCommand]
    private async Task CopyUrlAsync()
    {
        try
        {
            if (SelectUid is null or 0)
            {
                return;
            }
            var url = _gachaLogService.GetGachaLogUrlByUid(SelectUid.Value);
            if (!string.IsNullOrWhiteSpace(url))
            {
                ClipboardHelper.SetText(url);
                FontIcon_CopyUrl.Glyph = "\uE8FB"; // accept
                await Task.Delay(1000);
                FontIcon_CopyUrl.Glyph = "\uE8C8";  // copy
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Copy url");
        }
    }



    /// <summary>
    /// 收到名称回写进度消息时（仅当前游戏）显示/更新进度提示条；完成后关闭并刷新统计以显示新语言名称。
    /// <para>进度消息来自 <see cref="GachaItemNameService"/>，可能在后台线程发出，故 UI 操作统一切回 DispatcherQueue。</para>
    /// </summary>
    private void OnGachaItemNameProgress(GachaItemNameProgressMessage message)
    {
        if (message.Game.Game != CurrentGameBiz.Game)
        {
            return;
        }
        // 直接控制页面内固定的 InfoBar（单实例），不经由 InAppToast 二次延迟入队，避免完成关闭与异步显示乱序导致进度条叠加。
        this.DispatcherQueue.TryEnqueue(() =>
        {
            try
            {
                if (message.Completed)
                {
                    InfoBar_NameProgress.IsOpen = false;
                    // 回写完成（或失败终止）后重读数据库，显示最新名称。
                    UpdateGachaTypeStats(SelectUid);
                    return;
                }
                if (message.Total <= 0)
                {
                    return;
                }
                // 下载映射阶段（Done==0）显示不确定态，回写阶段显示确定进度。
                if (message.Done == 0)
                {
                    ProgressBar_NameProgress.IsIndeterminate = true;
                    InfoBar_NameProgress.Message = null;
                }
                else
                {
                    ProgressBar_NameProgress.IsIndeterminate = false;
                    ProgressBar_NameProgress.Value = (double)message.Done / message.Total * 100;
                    InfoBar_NameProgress.Message = $"{message.Done} / {message.Total}";
                }
                InfoBar_NameProgress.IsOpen = true;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Show gacha item name progress");
            }
        });
    }



    /// <summary>
    /// 删除当前 UID 的全部抽卡记录。
    /// <para><b>副作用：</b>弹出确认对话框；确认后调用服务删除并显示 Toast，然后重新初始化页面。</para>
    /// </summary>
    [RelayCommand]
    private async Task DeleteUidAsync()
    {
        try
        {
            var uid = SelectUid;
            if (uid is null or 0)
            {
                return;
            }
            var dialog = new ContentDialog
            {
                // 警告
                Title = Lang.Common_Warning,
                // 即将删除 Uid {uid} 的所有抽卡记录，此操作不可恢复。
                Content = string.Format(Lang.GachaLogPage_DeleteGachaRecordsWarning, uid),
                // 删除
                PrimaryButtonText = Lang.Common_Delete,
                // 取消
                SecondaryButtonText = Lang.Common_Cancel,
                DefaultButton = ContentDialogButton.Secondary,
                XamlRoot = this.XamlRoot,
            };
            var result = await dialog.ShowAsync();
            if (result == ContentDialogResult.Primary)
            {
                var count = _gachaLogService.DeleteUid(uid.Value);
                // 已删除 Uid {uid} 的抽卡记录 {count} 条
                InAppToast.MainWindow?.Success(null, string.Format(Lang.GachaLogPage_DeletedGachaRecordsOfUid, count, uid));
                Initialize();
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Delete uid");
            InAppToast.MainWindow?.Error(ex);
        }
    }



    /// <summary>
    /// 按时间段删除抽卡记录。
    /// <para><b>副作用：</b>弹出 <see cref="DeleteGachaLogDialog"/> 让用户选择时间范围；删除后刷新统计。</para>
    /// </summary>
    [RelayCommand]
    private async Task DeleteUidByTimeAsync()
    {
        try
        {
            var dialog = new DeleteGachaLogDialog
            {
                CurrentGameBiz = this.CurrentGameBiz,
                DefaultUid = this.SelectUid,
                XamlRoot = this.XamlRoot,
            };
            var result = await dialog.ShowAsync();
            if (dialog.Deleted)
            {
                UpdateGachaTypeStats(dialog.SelectUid);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Delete uid");
        }
    }



    /// <summary>
    /// 一键删除游戏 webCaches（解决 authkey timeout）。游戏运行中拒绝删除；确认后递归删除并清理本地保存的 URL。
    /// 次要操作可仅在资源管理器中打开文件夹。
    /// </summary>
    [RelayCommand]
    private async Task DeleteGachaCacheFolderAsync()
    {
        try
        {
            var installPath = GameLauncherService.GetGameInstallPath(CurrentGameId);
            if (!Directory.Exists(installPath))
            {
                InAppToast.MainWindow?.Warning(null, Lang.GachaLogPage_GameNotInstalled);
                return;
            }

            var webCachesPath = GachaLogClient.GetWebCachesFolderPath(CurrentGameBiz, installPath);
            // 安全：路径必须落在安装目录下的 webCaches，防止误删
            string fullInstall = Path.GetFullPath(installPath);
            string fullCaches = Path.GetFullPath(webCachesPath);
            if (!fullCaches.StartsWith(fullInstall.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                || !fullCaches.EndsWith($"{Path.DirectorySeparatorChar}webCaches", StringComparison.OrdinalIgnoreCase))
            {
                _logger.LogError("Refuse to delete unexpected webCaches path: {Path}", fullCaches);
                return;
            }

            var dialog = new ContentDialog
            {
                Title = Lang.GachaLogPage_DeleteCacheFolderConfirmTitle,
                Content = Lang.GachaLogPage_DeleteCacheFolderConfirmContent,
                PrimaryButtonText = Lang.Common_Delete,
                SecondaryButtonText = Lang.GachaLogPage_OpenCacheFolder,
                CloseButtonText = Lang.Common_Cancel,
                DefaultButton = ContentDialogButton.Primary,
                XamlRoot = this.XamlRoot,
            };
            var result = await dialog.ShowAsync();
            if (result == ContentDialogResult.Secondary)
            {
                await OpenGachaCacheFolderInExplorerAsync(webCachesPath);
                return;
            }
            if (result is not ContentDialogResult.Primary)
            {
                return;
            }

            var process = await _gameLauncherService.GetGameProcessAsync(CurrentGameId);
            if (process is not null)
            {
                InAppToast.MainWindow?.Warning(null, Lang.GachaLogPage_CannotDeleteCacheWhileGameIsRunning);
                return;
            }

            if (!Directory.Exists(webCachesPath))
            {
                InAppToast.MainWindow?.Warning(null, Lang.GachaLogPage_CacheFolderNotFound);
                return;
            }

            Directory.Delete(webCachesPath, recursive: true);
            _gachaLogService.DeleteSavedGachaLogUrl(SelectUid);
            errorCount = 0;
            InAppToast.MainWindow?.Success(null, Lang.GachaLogPage_CacheFolderDeleted);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Delete gacha cache file");
            InAppToast.MainWindow?.Error(ex);
        }
    }



    /// <summary>
    /// 在资源管理器中打开并选中 webCaches 文件夹。
    /// </summary>
    /// <param name="webCachesPath">webCaches 完整路径。</param>
    private async Task OpenGachaCacheFolderInExplorerAsync(string webCachesPath)
    {
        if (!Directory.Exists(webCachesPath))
        {
            InAppToast.MainWindow?.Warning(null, Lang.GachaLogPage_CacheFolderNotFound);
            return;
        }
        var folder = await StorageFolder.GetFolderFromPathAsync(webCachesPath);
        var option = new FolderLauncherOptions();
        option.ItemsToSelect.Add(folder);
        await Launcher.LaunchFolderAsync(await folder.GetParentAsync(), option);
    }



    /// <summary>
    /// 检查游戏抽卡缓存文件是否存在。
    /// <para><b>返回值：</b><c>true</c> — 缓存文件存在；<c>false</c> — 不存在或检查过程异常。</para>
    /// </summary>
    private bool IsGachaCacheFileExists()
    {
        try
        {
            var installPath = GameLauncherService.GetGameInstallPath(CurrentGameId);
            if (Directory.Exists(installPath))
            {
                var path = GachaLogClient.GetGachaCacheFilePath(CurrentGameBiz, installPath);
                return File.Exists(path);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Check gacha cache file exists");
        }
        return false;
    }



    #endregion



    #region Import & Export



    /// <summary>
    /// 导出当前 UID 的抽卡记录到文件。
    /// <para><b>输入：</b><paramref name="format"/> — 导出格式（<c>"excel"</c> 或 <c>"json"</c>）。</para>
    /// <para><b>副作用：</b>弹出保存文件对话框让用户选择路径；导出完成后打开文件所在文件夹并选中。</para>
    /// </summary>
    [RelayCommand]
    private async Task ExportGachaLogAsync(string format)
    {
        try
        {
            if (SelectUid is null or 0)
            {
                InAppToast.MainWindow?.Warning(null, Lang.GachaLogPage_PleaseSelectUidFirst);
                return;
            }
            long uid = SelectUid.Value;
            var ext = format switch
            {
                "excel" => "xlsx",
                "json" => "json",
                _ => "json"
            };
            var suggestName = $"Moonward_Export_{CurrentGameBiz.Game}_{uid}_{DateTime.Now:yyyyMMddHHmmss}.{ext}";
            var file = await FileDialogHelper.OpenSaveFileDialogAsync(this.XamlRoot, suggestName, (ext, $".{ext}"));
            if (file is not null)
            {
                await _gachaLogService.ExportGachaLogAsync(uid, file, format);
                var storageFile = await StorageFile.GetFileFromPathAsync(file);
                var options = new FolderLauncherOptions();
                options.ItemsToSelect.Add(storageFile);
                await Launcher.LaunchFolderAsync(await storageFile.GetParentAsync(), options);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Export gacha log");
            // 不直接展示 Exception 类型名与英文 Message
            InAppToast.MainWindow?.Error(Lang.GachaLogPage_ExportFailed);
        }
    }




    /// <summary>
    /// 从 JSON 文件导入抽卡记录。
    /// <para><b>副作用：</b>弹出文件选择对话框；导入后刷新 UID 列表并切换到导入的 UID。</para>
    /// </summary>
    [RelayCommand]
    private async Task ImportGachaLogAsync()
    {
        try
        {
            var file = await FileDialogHelper.PickSingleFileAsync(this.XamlRoot, ("Json", ".json"));
            if (File.Exists(file))
            {
                var uid = _gachaLogService.ImportGachaLog(file);
                if (uid == 0)
                {
                    InAppToast.MainWindow?.Warning(null, Lang.GachaLogPage_ImportFailedInvalidFile);
                    return;
                }
                if (uid == SelectUid)
                {
                    UpdateGachaTypeStats(uid);
                }
                else if (UidList.Contains(uid))
                {
                    SelectUid = uid;
                }
                else
                {
                    UidList.Add(uid);
                    SelectUid = uid;
                }
                // 按 ItemId 把导入记录的名称回写为当前软件语言（缺失则联网下载映射），完成后进度处理器会再次刷新。
                _ = AppConfig.GetService<GachaItemNameService>().ApplyForGameAsync(CurrentGameBiz);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Import gacha log");
            InAppToast.MainWindow?.Error(Lang.GachaLogPage_ImportFailedInvalidFile);
        }
    }



    /// <summary>
    /// 打开 UIGF 导入导出窗口。
    /// </summary>
    /// <param name="parameter">
    /// 形如 <c>export|v4.0</c> / <c>import</c>：模式|版本（版本仅导出需要）。
    /// 导入为统一入口，选文件后按内容自动识别 UIGF v3.0 / SRGF / UIGF v4.0–v4.2。
    /// </param>
    [RelayCommand]
    private void OpenUIGF4Window(string? parameter)
    {
        // 默认：导出 v4.0（与导出菜单入口一致）
        UIGF4Version version = UIGF4Version.V40;
        bool openImport = false;
        if (!string.IsNullOrWhiteSpace(parameter))
        {
            string[] parts = parameter.Split('|', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 1 && parts[0].Equals("import", StringComparison.OrdinalIgnoreCase))
            {
                openImport = true;
                // 导入窗口若切到导出页，默认展示含千星奇域的完整列表
                version = UIGF4Version.V42;
            }
            // 第二段为版本（export|v4.1）；仅 "import" 时 parts[0] 不是版本号，TryParse 会失败并保留上面默认
            string verText = parts.Length >= 2 ? parts[1] : parts[0];
            if (UIGF4VersionExtensions.TryParse(verText) is UIGF4Version parsed)
            {
                version = parsed;
            }
        }
        new UIGF4GachaWindow(version, openImport).Activate();
    }



    /// <summary>
    /// 收到本地导入完成通知后刷新当前游戏的抽卡页面。
    /// 规则：仅处理属于当前游戏的 Uid；当前展示的 Uid 若在本次导入中则刷新它，否则切换到本次导入的第一位玩家。
    /// </summary>
    private void OnGachaLogImported(GachaLogImportedMessage message)
    {
        try
        {
            var uids = message.ImportedUids
                              .Where(x => x.Game == CurrentGameBiz.Game && x.Uid > 0)
                              .Select(x => x.Uid)
                              .Distinct()
                              .ToList();
            if (uids.Count == 0)
            {
                return;
            }
            UidList ??= [];
            foreach (long uid in uids)
            {
                if (!UidList.Contains(uid))
                {
                    UidList.Add(uid);
                }
            }
            // 当前展示的 Uid 也在本次导入中则刷新它，否则切到导入的第一位
            long target = SelectUid is long current && current != 0 && uids.Contains(current)
                ? current
                : uids[0];
            if (SelectUid == target)
            {
                UpdateGachaTypeStats(target);
            }
            else
            {
                SelectUid = target;
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "On gacha log imported");
        }
    }







    #endregion


}
