using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.WinUI.Controls;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Navigation;
using Starward.Controls;
using Starward.Core;
using Starward.Core.GameRecord;
using Starward.Core.GameRecord.ZZZ.ActivityCalendar;
using Starward.Frameworks;
using Starward.Helpers;
using Starward.Language;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;


namespace Starward.Features.GameRecord.ActivityCalendar;

/// <summary>
/// 米游社 / HoYoLAB 工具箱「活动日历」：当期卡池、限时活动与常驻挑战（原神、星穹铁道、绝区零）。数据实时请求，不落库。
/// </summary>
public sealed partial class ActivityCalendarPage : PageBase
{


    private readonly ILogger<ActivityCalendarPage> _logger = AppConfig.GetLogger<ActivityCalendarPage>();

    private readonly GameRecordService _gameRecordService = AppConfig.GetService<GameRecordService>();


    private GameRecordRole? gameRole;

    private readonly ActivityReminderService _reminders = AppConfig.GetService<ActivityReminderService>();
    private ActivityReminderOptions _options;
    private Guid? _batch;
    private bool _scrolledToReminder;

    /// <summary>没有选中角色时不能写入提醒偏好。</summary>
    public bool CanNotify => gameRole is not null;

    /// <summary>任一类提醒开启时显示正常铃铛。</summary>
    public string ReminderGlyph => _options.Enabled ? "\uEA8F" : "\uE7ED";

    public ActivityCalendarPage()
    {
        this.InitializeComponent();
    }



    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        if (e.Parameter is ActivityCalendarSelection selection)
        {
            gameRole = selection.Role;
            _batch = selection.Batch;
        }
        else
        {
            gameRole = e.Parameter as GameRecordRole;
        }
        _options = gameRole is null ? default : ActivityReminderStore.Load(gameRole);
        string emoji = new GameBiz(gameRole?.GameBiz).Game switch
        {
            GameBiz.hk4e => "ms-appx:///Assets/Image/UI_EmotionIcon5.png",
            GameBiz.nap => "ms-appx:///Assets/Image/pamu.db6c2c7b.png",
            _ => "ms-appx:///Assets/Image/20008.png",
        };
        Image_EmojiPicture.Source = new BitmapImage(new Uri(emoji));
    }



    /// <summary>打开跨游戏的提醒配置，关闭后只更新当前日历对应的账号。</summary>
    /// <returns>对话框关闭且页面状态已同步。</returns>
    [RelayCommand]
    private async Task OpenReminderSettingsAsync()
    {
        if (gameRole is not { } role)
        {
            return;
        }
        try
        {
            await new ActivityReminderDialog { InitialRole = role, XamlRoot = XamlRoot }.ShowAsync();
            if (!IsLoaded || gameRole != role)
            {
                return;
            }
            bool showChallenges = _options.DaysFor(ActivityReminderCategory.Challenges) > 0;
            _options = ActivityReminderStore.Load(role);
            OnPropertyChanged(nameof(ReminderGlyph));
            if (new GameBiz(role.GameBiz).Game == GameBiz.nap && showChallenges != (_options.DaysFor(ActivityReminderCategory.Challenges) > 0))
            {
                await LoadAsync();
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Open activity reminder dialog");
        }
    }


    /// <summary>通知入口仅滚到第一个命中的活动，所有命中行短暂描边。</summary>
    private async void ReminderHighlight_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is not Border { Visibility: Visibility.Visible } border)
        {
            return;
        }
        if (!_scrolledToReminder)
        {
            _scrolledToReminder = true;
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
            {
                if (border.IsLoaded)
                {
                    border.StartBringIntoView(new BringIntoViewOptions
                    {
                        VerticalAlignmentRatio = 0.3,
                        AnimationDesired = EntranceAnimation.AnimationsEnabled(),
                    });
                }
            });
        }
        await Task.Delay(TimeSpan.FromSeconds(5));
        if (border.IsLoaded)
        {
            border.Visibility = Visibility.Collapsed;
        }
    }


    protected override async void OnLoaded()
    {
        await Task.Delay(16);
        await LoadAsync();
    }



    protected override void OnUnloaded()
    {
        CurrentView = null;
        CurrentPools = null;
    }



    public ActivityCalendarView? CurrentView { get; set => SetProperty(ref field, value); }


    /// <summary>分段切换当前选中分组的卡池。</summary>
    public List<ActivityCalendarPoolView>? CurrentPools { get; set => SetProperty(ref field, value); }


    public Visibility PoolsVisibility { get; set => SetProperty(ref field, value); } = Visibility.Collapsed;


    public Visibility ActivitiesVisibility { get; set => SetProperty(ref field, value); } = Visibility.Collapsed;


    public Visibility ChallengesVisibility { get; set => SetProperty(ref field, value); } = Visibility.Collapsed;


    public bool IsLoading { get; set => SetProperty(ref field, value); }


    /// <summary>页头「更新于 HH:mm」；还没取到数据时为空。</summary>
    public string UpdatedText { get; set => SetProperty(ref field, value); } = "";



    [RelayCommand]
    private async Task RefreshDataAsync()
    {
        await LoadAsync();
    }



    /// <summary>
    /// 按角色所属游戏请求活动日历并刷新页面；请求失败时保留已显示的数据。
    /// </summary>
    private async Task LoadAsync()
    {
        if (gameRole is null || IsLoading)
        {
            if (gameRole is null)
            {
                Image_Emoji.Visibility = Visibility.Visible;
            }
            return;
        }
        try
        {
            IsLoading = true;
            Image_Emoji.Visibility = Visibility.Collapsed;
            ActivityCalendarView? view = await FetchAsync(gameRole);
            if (!IsLoaded)
            {
                // 请求期间已离开本页
                return;
            }
            ApplyView(view);
        }
        catch (Exception ex)
        {
            HandleException(ex);
            if (CurrentView is null)
            {
                Image_Emoji.Visibility = Visibility.Visible;
            }
        }
        finally
        {
            IsLoading = false;
        }
    }



    /// <summary>
    /// 请求接口并映射成页面数据。绝区零的活动与调频是两个接口，按顺序请求（共用一套登录失效恢复逻辑，不并发）。
    /// </summary>
    /// <param name="role">当前角色。</param>
    /// <returns>页面数据；不支持的游戏返回 null。</returns>
    private async Task<ActivityCalendarView?> FetchAsync(GameRecordRole role)
    {
        string game = new GameBiz(role.GameBiz).Game;
        if (game == GameBiz.hk4e)
        {
            var data = await _gameRecordService.GetGenshinActivityCalendarAsync(role);
            return ActivityCalendarViewBuilder.FromGenshin(data, DateTimeOffset.UtcNow);
        }
        if (game == GameBiz.hkrpg)
        {
            var data = await _gameRecordService.GetStarRailActivityCalendarAsync(role);
            return ActivityCalendarViewBuilder.FromStarRail(data, DateTimeOffset.UtcNow);
        }
        if (game == GameBiz.nap)
        {
            bool showChallenges = _options.DaysFor(ActivityReminderCategory.Challenges) > 0 || _batch is not null && ActivityReminderStore.Read(role.GameBiz, role.Uid)
                .Any(x => x.Batch == _batch && (x.Key.StartsWith("shiyu:", StringComparison.Ordinal) || x.Key.StartsWith("assault:", StringComparison.Ordinal)));
            // 进入通知指向的页面时，调频或活动接口单独失败不应挡住另一部分的进度。
            ZZZActivityCalendar activity = new();
            ZZZGachaCalendar gacha = new();
            Exception? error = null;
            try
            {
                activity = await _gameRecordService.GetZZZActivityCalendarAsync(role);
            }
            catch (Exception ex) when (_batch is not null && showChallenges)
            {
                error = ex;
            }
            try
            {
                gacha = await _gameRecordService.GetZZZGachaCalendarAsync(role);
            }
            catch (Exception ex) when (_batch is not null)
            {
                error ??= ex;
            }
            var result = ActivityCalendarViewBuilder.FromZZZ(activity, gacha, DateTimeOffset.UtcNow);
            if (showChallenges)
            {
                var (challenges, challengeError) = await _reminders.GetZZZChallengesAsync(role);
                error ??= challengeError;
                result.Challenges = ActivityCalendarViewBuilder.ZZZChallenges(challenges, DateTimeOffset.UtcNow);
            }
            if (error is not null)
            {
                HandleException(error);
            }
            return result;
        }
        return null;
    }



    /// <summary>
    /// 显示页面数据，重建卡池分组并尽量保留原来选中的分组。
    /// </summary>
    /// <param name="view">页面数据；null 或为空时显示无数据。</param>
    private void ApplyView(ActivityCalendarView? view)
    {
        int previousTab = Segmented_PoolTabs.SelectedIndex;
        if (view is null || view.IsEmpty)
        {
            CurrentView = null;
            CurrentPools = null;
            Segmented_PoolTabs.Items.Clear();
            Image_Emoji.Visibility = Visibility.Visible;
            return;
        }
        if (_batch is { } batch && gameRole is { } role)
        {
            var keys = ActivityReminderStore.Read(role.GameBiz, role.Uid).Where(x => x.Batch == batch).Select(x => x.Key).ToHashSet();
            foreach (var item in view.Activities.Concat(view.Challenges))
            {
                item.Highlight = item.StatusKind == ActivityCalendarStatusKind.InProgress && keys.Contains(item.ReminderKey);
            }
            _batch = null;
        }
        CurrentView = view;
        UpdatedText = string.Format(Lang.ActivityCalendarPage_UpdatedAt, DateTime.Now.ToString("HH:mm", CultureInfo.CurrentCulture));
        PoolsVisibility = view.PoolTabs.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        ActivitiesVisibility = view.Activities.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        ChallengesVisibility = view.Challenges.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        Segmented_PoolTabs.Items.Clear();
        foreach (var tab in view.PoolTabs)
        {
            Segmented_PoolTabs.Items.Add(new SegmentedItem { Content = tab.Title });
        }
        // 只有一组时不必显示切换
        Segmented_PoolTabs.Visibility = view.PoolTabs.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        int index = previousTab >= 0 && previousTab < view.PoolTabs.Count ? previousTab : 0;
        if (view.PoolTabs.Count > 0)
        {
            Segmented_PoolTabs.SelectedIndex = index;
            // 清空再加项后 SelectedIndex 可能没变，不触发 SelectionChanged，这里直接赋值
            CurrentPools = view.PoolTabs[index].Pools;
        }
        else
        {
            CurrentPools = null;
        }
    }



    private void Segmented_PoolTabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (CurrentView is not { } view)
        {
            return;
        }
        int index = Segmented_PoolTabs.SelectedIndex;
        if (index >= 0 && index < view.PoolTabs.Count)
        {
            CurrentPools = view.PoolTabs[index].Pools;
        }
    }



    /// <summary>
    /// 按异常类型统一提示（米哈游接口错误走战绩语义，可引导重新登录 / 验证账号）。
    /// </summary>
    /// <param name="ex">请求或解析时的异常。</param>
    private void HandleException(Exception ex)
    {
        _logger.LogError(ex, "Load activity calendar ({gameBiz}, {uid}).", gameRole?.GameBiz, gameRole?.Uid);
        switch (ex)
        {
            case miHoYoApiException apiException:
                GameRecordPage.HandleMiHoYoApiException(apiException, preferredRole: gameRole);
                break;
            case HttpRequestException httpException:
                GameRecordPage.HandleMiHoYoHttpException(httpException);
                break;
            default:
                InAppToast.MainWindow?.Error(ex);
                break;
        }
    }


}


/// <summary>从提醒导航到角色日历时传递已选择的角色和通知批次。</summary>
internal sealed record ActivityCalendarSelection(GameRecordRole Role, Guid Batch);
