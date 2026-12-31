using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Starward.Core;
using Starward.Core.HoYoPlay;
using Starward.Core.MiyoLive;
using Starward.Features.GameLauncher;
using Starward.Features.Notification;
using Starward.Features.Setting;
using Starward.Helpers;
using Starward.Language;
using System;
using System.Collections.ObjectModel;
using System.Threading;
using System.Threading.Tasks;

namespace Starward.Features.RedeemCode;

/// <summary>
/// 游戏启动页右侧「兑换码」入口：图标按钮 + Flyout 展示前瞻直播码（可复制）。
/// </summary>
[INotifyPropertyChanged]
public sealed partial class RedeemCodeButton : UserControl
{

    private readonly ILogger<RedeemCodeButton> _logger = AppConfig.GetLogger<RedeemCodeButton>();

    private readonly RedeemCodeService _redeemCodeService = AppConfig.GetService<RedeemCodeService>();

    private CancellationTokenSource? _loadCts;

    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _refreshTimer;


    public RedeemCodeButton()
    {
        this.InitializeComponent();
        RightToolbarItemCatalog.InitializePlayer(Lottie_RedeemCode, RightToolbarItem.RedeemCode, Button_RedeemCode);
        this.Visibility = Visibility.Collapsed;
    }


    /// <summary>
    /// 语言切换后刷新 x:Bind 文案。
    /// </summary>
    private void OnLanguageChanged(object _, LanguageChangedMessage __)
    {
        this.Bindings.Update();
        UpdateEmptyMessage();
        if (string.IsNullOrEmpty(ActivityTitle))
        {
            DisplayTitle = Lang.RedeemCodeButton_Title;
        }
        OnPropertyChanged(nameof(NotifyTooltip));
    }


    /// <summary>
    /// 当前启动页所选游戏。
    /// </summary>
    public GameId? CurrentGameId
    {
        get; set
        {
            if (SetProperty(ref field, value))
            {
                OnPropertyChanged(nameof(NotifyGlyph));
                OnPropertyChanged(nameof(NotifyTooltip));
                if (IsLoaded)
                {
                    InitializeForCurrentGame();
                }
            }
        }
    }


    /// <summary>
    /// 当前游戏的兑换码通知方式（按游戏，国服与 B 服共用）。不提供「合并」的游戏存着 Merged 时按逐条显示（两者对一个码没有区别）。
    /// </summary>
    private RedeemCodeNotifyMode NotifyMode
    {
        get
        {
            if (CurrentGameId is not { } id)
            {
                return RedeemCodeNotifyMode.Off;
            }
            RedeemCodeNotifyMode mode = AppConfig.GetRedeemCodeNotifyMode(id.GameBiz.Game);
            return mode is RedeemCodeNotifyMode.Merged && !SupportsMergedNotify ? RedeemCodeNotifyMode.EachCode : mode;
        }
    }


    /// <summary>
    /// 当前游戏是否提供「放齐后合并通知」：每期预设多于一个码（<see cref="MiyoLiveGameConfig.ExpectedCodeCount"/>）才有意义，绝区零只有一个码就不显示。
    /// </summary>
    private bool SupportsMergedNotify => CurrentGameId is { } id && (MiyoLiveActivityConfig.FromGameBiz(id.GameBiz)?.ExpectedCodeCount ?? 1) > 1;


    /// <summary>通知铃铛图标：不通知时为划掉的铃铛。</summary>
    public string NotifyGlyph => NotifyMode is RedeemCodeNotifyMode.Off ? "" : "";


    /// <summary>通知铃铛的悬停提示，带上当前选项（如「兑换码通知 · 不通知」）。</summary>
    public string NotifyTooltip => $"{Lang.RedeemCodeButton_Notify} · {GetNotifyModeText(NotifyMode)}";


    /// <summary>
    /// 通知方式对应的菜单文字。
    /// </summary>
    /// <param name="mode">通知方式。</param>
    /// <returns>本地化后的选项文字。</returns>
    private static string GetNotifyModeText(RedeemCodeNotifyMode mode) => mode switch
    {
        RedeemCodeNotifyMode.EachCode => Lang.RedeemCodeButton_NotifyEach,
        RedeemCodeNotifyMode.Merged => Lang.RedeemCodeButton_NotifyMerged,
        _ => Lang.RedeemCodeButton_NotifyOff,
    };


    /// <summary>
    /// 通知菜单打开时按当前设置勾选对应项；每期只有一个码的游戏收起「合并」项。
    /// </summary>
    private void MenuFlyout_Notify_Opening(object sender, object e)
    {
        RedeemCodeNotifyMode mode = NotifyMode;
        RadioMenuFlyoutItem_NotifyMerged.Visibility = SupportsMergedNotify ? Visibility.Visible : Visibility.Collapsed;
        RadioMenuFlyoutItem_NotifyOff.IsChecked = mode is RedeemCodeNotifyMode.Off;
        RadioMenuFlyoutItem_NotifyEach.IsChecked = mode is RedeemCodeNotifyMode.EachCode;
        RadioMenuFlyoutItem_NotifyMerged.IsChecked = mode is RedeemCodeNotifyMode.Merged;
    }


    /// <summary>
    /// 选中通知方式：保存当前游戏的设置、唤醒后台通知服务，并刷新铃铛图标与提示。菜单项的 Tag 是 <see cref="RedeemCodeNotifyMode"/> 的取值。
    /// </summary>
    private void RadioMenuFlyoutItem_Notify_Click(object sender, RoutedEventArgs e)
    {
        if (CurrentGameId is not { } id
            || sender is not FrameworkElement { Tag: string tag }
            || !int.TryParse(tag, out int value)
            || !Enum.IsDefined((RedeemCodeNotifyMode)value))
        {
            return;
        }
        string game = id.GameBiz.Game;
        var mode = (RedeemCodeNotifyMode)value;
        RedeemCodeNotifyMode previous = AppConfig.GetRedeemCodeNotifyMode(game);
        if (mode == previous)
        {
            return;
        }
        AppConfig.SetRedeemCodeNotifyMode(game, mode);
        AppConfig.GetService<RedeemCodeNotifyService>().NotifyConfigChanged(game);
        OnPropertyChanged(nameof(NotifyGlyph));
        OnPropertyChanged(nameof(NotifyTooltip));
        if (previous is RedeemCodeNotifyMode.Off)
        {
            SystemNotificationFeedback.CheckFromMenu(Button_RedeemCode.Flyout);
        }
    }


    /// <summary>单独测试 Windows 通知，不改变兑换码通知方式。</summary>
    private void MenuFlyoutItem_SendTestNotification_Click(object sender, RoutedEventArgs e)
    {
        SystemNotificationFeedback.CheckFromMenu(Button_RedeemCode.Flyout, sendTest: true);
    }


    public ObservableCollection<RedeemCodeItemView> Codes { get; } = new();


    public bool HasCodes { get; set => SetProperty(ref field, value); }


    public bool IsLoading { get; set => SetProperty(ref field, value); }


    /// <summary>Flyout 标题（活动名或默认「兑换码」）。</summary>
    public string DisplayTitle { get; set => SetProperty(ref field, value); } = Lang.RedeemCodeButton_Title;


    /// <summary>空态 / 未开始文案。</summary>
    public string EmptyMessage { get; set => SetProperty(ref field, value); } = Lang.RedeemCode_Empty;


    public bool ShowEmptyMessage { get; set => SetProperty(ref field, value); }


    private string? ActivityTitle { get; set; }

    private bool _notStarted;

    private bool _loadFailed;


    private void Button_RedeemCode_Loaded(object sender, RoutedEventArgs e)
    {
        // 只在加载期间订阅：页面换掉（如切换游戏）后旧按钮的原生对象会被释放，而构造函数里的订阅要等 GC 才失效，
        // 期间切换语言会在已释放的对象上刷新绑定，抛 ObjectDisposedException，并中断这次发送
        if (!WeakReferenceMessenger.Default.IsRegistered<LanguageChangedMessage>(this))
        {
            WeakReferenceMessenger.Default.Register<LanguageChangedMessage>(this, OnLanguageChanged);
        }
        InitializeForCurrentGame();
    }


    private void Button_RedeemCode_Unloaded(object sender, RoutedEventArgs e)
    {
        WeakReferenceMessenger.Default.Unregister<LanguageChangedMessage>(this);
        StopRefreshTimer();
        CancelLoad();
        Codes.Clear();
        HasCodes = false;
        ShowEmptyMessage = false;
        _notStarted = false;
        _loadFailed = false;
    }


    private void InitializeForCurrentGame()
    {
        if (CurrentGameId is null || !GameFeatureConfig.FromGameId(CurrentGameId).SupportRedeemCode)
        {
            this.Visibility = Visibility.Collapsed;
            StopRefreshTimer();
            return;
        }
        this.Visibility = Visibility.Visible;
    }


    private async void Flyout_RedeemCode_Opened(object sender, object e)
    {
        // 定时器必须在 await 之前起：弹层若在加载期间被关闭，Closed 会先于续体执行，
        // 那时 StopRefreshTimer 停不到还没创建的定时器，续体再起一个就成了关不掉的后台轮询
        StartRefreshTimer();
        await LoadSnapshotAsync(forceRefresh: false);
    }


    private void Flyout_RedeemCode_Closed(object sender, object e)
    {
        StopRefreshTimer();
        CancelLoad();
    }


    private async Task LoadSnapshotAsync(bool forceRefresh)
    {
        if (CurrentGameId is null)
        {
            return;
        }

        CancelLoad();
        var cts = new CancellationTokenSource();
        _loadCts = cts;
        CancellationToken ct = cts.Token;

        IsLoading = true;
        try
        {
            RedeemCodeSnapshot snapshot = await _redeemCodeService.GetSnapshotAsync(CurrentGameId.GameBiz, forceRefresh, ct);
            if (ct.IsCancellationRequested)
            {
                return;
            }

            ApplySnapshot(snapshot);
        }
        catch (OperationCanceledException)
        {
            // ignore
        }
        catch (Exception ex)
        {
            // 本功能仅展示：API / 网络失败不显示红字，只记日志并提示「加载失败」
            _logger.LogWarning(ex, "Load redeem code failed (biz {Biz})", CurrentGameId.GameBiz.Value);
            ShowLoadFailed();
        }
        finally
        {
            // 只有被新一次加载取代时才不复位（进度环交给新加载）；其余情况含取消都要复位，
            // 否则 IsLoading 会一直是 true，挡住 60 秒定时刷新里的 !IsLoading 判断
            if (_loadCts is null || ReferenceEquals(_loadCts, cts))
            {
                IsLoading = false;
            }
        }
    }


    private void ApplySnapshot(RedeemCodeSnapshot snapshot)
    {
        if (snapshot.LoadFailed)
        {
            ShowLoadFailed();
            return;
        }

        ActivityTitle = snapshot.Title;
        DisplayTitle = string.IsNullOrWhiteSpace(snapshot.Title) ? Lang.RedeemCodeButton_Title : snapshot.Title!;
        _notStarted = snapshot.NotStarted;
        _loadFailed = false;

        Codes.Clear();
        foreach (RedeemCodeItem item in snapshot.Codes)
        {
            Codes.Add(RedeemCodeItemView.FromModel(item));
        }

        HasCodes = Codes.Count > 0;
        UpdateEmptyMessage();
    }


    /// <summary>
    /// 标记本次加载失败：已有码时保留列表，只在没有内容时提示「加载失败」。
    /// </summary>
    private void ShowLoadFailed()
    {
        _notStarted = false;
        _loadFailed = true;
        HasCodes = Codes.Count > 0;
        UpdateEmptyMessage();
    }


    private void UpdateEmptyMessage()
    {
        if (HasCodes)
        {
            ShowEmptyMessage = false;
            return;
        }

        ShowEmptyMessage = true;
        EmptyMessage = _loadFailed ? Lang.RedeemCode_LoadFailed
                     : _notStarted ? Lang.RedeemCode_NotStarted
                     : Lang.RedeemCode_Empty;
    }


    private void StartRefreshTimer()
    {
        StopRefreshTimer();
        // 直播掉码：打开期间约每 60s 静默刷新
        var queue = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
        _refreshTimer = queue.CreateTimer();
        _refreshTimer.Interval = TimeSpan.FromSeconds(60);
        _refreshTimer.IsRepeating = true;
        _refreshTimer.Tick += async (_, _) =>
        {
            if (!IsLoading)
            {
                await LoadSnapshotAsync(forceRefresh: true);
            }
        };
        _refreshTimer.Start();
    }


    private void StopRefreshTimer()
    {
        if (_refreshTimer is not null)
        {
            _refreshTimer.Stop();
            _refreshTimer = null;
        }
    }


    private void CancelLoad()
    {
        try
        {
            _loadCts?.Cancel();
            _loadCts?.Dispose();
        }
        catch
        {
            // ignore
        }
        _loadCts = null;
    }


    private void Item_Border_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is Border border)
        {
            PointerCursor.SetCursorShape(border, InputSystemCursorShape.Hand);
        }
    }


    private void Item_Border_PointerEntered(object sender, PointerRoutedEventArgs e)
    {
        if (sender is not Border border)
        {
            return;
        }
        if (Application.Current.Resources.TryGetValue("AccentFillColorDefaultBrush", out object? accentObj) && accentObj is Brush accent)
        {
            border.BorderBrush = accent;
        }
        if (Application.Current.Resources.TryGetValue("CardBackgroundFillColorSecondaryBrush", out object? bgObj) && bgObj is Brush bg)
        {
            border.Background = bg;
        }
    }


    private void Item_Border_PointerExited(object sender, PointerRoutedEventArgs e)
    {
        if (sender is not Border border)
        {
            return;
        }
        if (Application.Current.Resources.TryGetValue("CardStrokeColorDefaultBrush", out object? strokeObj) && strokeObj is Brush stroke)
        {
            border.BorderBrush = stroke;
        }
        if (Application.Current.Resources.TryGetValue("CardBackgroundFillColorDefaultBrush", out object? bgObj) && bgObj is Brush bg)
        {
            border.Background = bg;
        }
    }


    private async void Item_Tapped(object sender, TappedRoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: RedeemCodeItemView item } || string.IsNullOrWhiteSpace(item.Code))
        {
            return;
        }

        ClipboardHelper.SetText(item.Code);
        // 右侧图标：复制 → 对勾约 1 秒（对齐抽卡页复制 URL 反馈）
        item.IsCopied = true;
        try
        {
            await Task.Delay(1000);
        }
        catch
        {
            // ignore
        }
        item.IsCopied = false;
    }

}
