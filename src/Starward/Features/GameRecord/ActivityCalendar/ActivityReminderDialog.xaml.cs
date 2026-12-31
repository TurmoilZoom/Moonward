using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Data;
using Starward.Controls;
using Starward.Core.GameRecord;
using Starward.Features.GameRecord.DailyNote.Notify;
using Starward.Features.Notification;
using Starward.Language;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace Starward.Features.GameRecord.ActivityCalendar;

/// <summary>按游戏账号配置活动结束提醒。切换账号时保留编辑结果，关闭时统一提交。</summary>
[INotifyPropertyChanged]
public sealed partial class ActivityReminderDialog : ContentDialog
{
    private readonly ActivityReminderService _service = AppConfig.GetService<ActivityReminderService>();
    private readonly ListViewSlidingIndicator _indicator;
    private readonly Dictionary<DailyNoteNotifyRoleView, ActivityReminderOptions> _options = [];
    private readonly HashSet<DailyNoteNotifyRoleView> _changed = [];
    private bool _loading = true;

    /// <summary>按账号分组的列表数据源，只登录了一个账号时为 null；持有引用，列表只用到它的 View。</summary>
    private CollectionViewSource? _groupedRoles;


    /// <summary>创建与实时便笺一致的账号选择列表和通知状态栏。</summary>
    public ActivityReminderDialog()
    {
        InitializeComponent();
        _indicator = new ListViewSlidingIndicator(ListView_Roles, Grid_RoleIndicatorHost, Grid_RoleIndicatorFollower, Border_RoleIndicator);
        Loaded += Dialog_Loaded;
        Closing += Dialog_Closing;
    }


    /// <summary>从当前日历进入时优先选中的角色。</summary>
    public GameRecordRole? InitialRole { get; set; }

    public ObservableCollection<DailyNoteNotifyRoleView> Roles { get; } = [];

    public DailyNoteNotifyRoleView? SelectedRole { get; set => SetProperty(ref field, value); }

    public double MaximumDays => ActivityReminderOptions.MaximumDays;

    /// <summary>有游戏在运行时不弹出通知，与实时便笺设置里的是同一个开关，立即保存。后台会在一分钟内发现变化，不用唤醒。</summary>
    public bool SilentWhenGameRunning
    {
        get => AppConfig.DailyNoteNotifySilentWhenGameRunning;
        set
        {
            if (AppConfig.DailyNoteNotifySilentWhenGameRunning != value)
            {
                AppConfig.DailyNoteNotifySilentWhenGameRunning = value;
                OnPropertyChanged();
            }
        }
    }

    public string WarningText { get; set => SetProperty(ref field, value); } = "";

    public Visibility WarningVisibility { get; set => SetProperty(ref field, value); } = Visibility.Collapsed;

    public Visibility HintVisibility { get; set => SetProperty(ref field, value); } = Visibility.Visible;


    /// <summary>只读取本地账号和设置，打开窗口时不查询通知权限。</summary>
    /// <param name="sender">当前窗口。</param>
    /// <param name="e">加载事件。</param>
    private void Dialog_Loaded(object sender, RoutedEventArgs e)
    {
        Loaded -= Dialog_Loaded;
        try
        {
            foreach (var role in _service.GetRoles().OrderBy(x => x.GameBiz, StringComparer.Ordinal).ThenBy(x => x.Uid))
            {
                var options = ActivityReminderStore.Load(role);
                var account = new DailyNoteNotifyRoleView(role, options.Enabled);
                _options.Add(account, options);
                Roles.Add(account);
            }
            _groupedRoles = DailyNoteNotifyAccountGroup.CreateViewSource(AppConfig.GetService<GameRecordService>().GetAccountDirectory(), Roles);
            ListView_Roles.ItemsSource = _groupedRoles is null ? Roles : _groupedRoles.View;
            var initial = Roles.FirstOrDefault(r => r.IsSameRole(InitialRole)) ?? ListView_Roles.Items.OfType<DailyNoteNotifyRoleView>().FirstOrDefault();
            if (initial is not null)
            {
                ListView_Roles.SelectedItem = initial;
                ListView_Roles.ScrollIntoView(initial);
            }
            else
            {
                UpdateStatus(Lang.ActivityReminder_RoleUnavailable);
            }
        }
        catch (Exception ex)
        {
            AppConfig.GetLogger<ActivityReminderDialog>().LogError(ex, "Load activity reminder accounts");
            UpdateStatus(Lang.ActivityReminder_RoleUnavailable);
        }
    }


    /// <summary>切换右侧账号，回填过程中不触发保存或通知检查。</summary>
    /// <param name="sender">账号列表。</param>
    /// <param name="e">选择变化。</param>
    private void ListView_Roles_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ListView_Roles.SelectedItem is not DailyNoteNotifyRoleView role)
        {
            return;
        }
        _loading = true;
        try
        {
            SelectedRole = role;
            var options = _options[role];
            EventsDays.Value = options.EventDays;
            ChallengesDays.Value = options.ChallengeDays;
            OtherDays.Value = options.OtherDays;
            DailyCheck.IsChecked = options.Daily;
            OtherPanel.Visibility = OtherDays.Visibility = SupportedCategories(role).HasFlag(ActivityReminderCategory.Other)
                ? Visibility.Visible : Visibility.Collapsed;
            ShowCategories(role, options.Categories);
            OptionsPanel.Visibility = Visibility.Visible;
        }
        finally
        {
            _loading = false;
        }
    }


    /// <summary>该账号所属游戏能订阅的类别，全选以此为准。</summary>
    /// <param name="role">账号项。</param>
    /// <returns>可用类别。</returns>
    private static ActivityReminderCategory SupportedCategories(DailyNoteNotifyRoleView role)
        => ActivityReminderRules.SupportedCategories(role.Role.GameBiz);


    /// <summary>只修改类别的选择状态，保留用户填写的天数和每日偏好。</summary>
    /// <param name="role">当前账号。</param>
    /// <param name="categories">选中的类别。</param>
    private void ShowCategories(DailyNoteNotifyRoleView role, ActivityReminderCategory categories)
    {
        SelectAll.IsChecked = categories == ActivityReminderCategory.None ? false
            : categories == SupportedCategories(role) ? true : null;
        EventsCheck.IsChecked = EventsDays.IsEnabled = categories.HasFlag(ActivityReminderCategory.Events);
        ChallengesCheck.IsChecked = ChallengesDays.IsEnabled = categories.HasFlag(ActivityReminderCategory.Challenges);
        OtherCheck.IsChecked = OtherDays.IsEnabled = categories.HasFlag(ActivityReminderCategory.Other);
        DailyCheck.IsEnabled = categories != ActivityReminderCategory.None;
    }


    /// <summary>半选时点击全选会补齐其余类别，再点一次全部关闭。</summary>
    /// <param name="sender">全选控件。</param>
    /// <param name="e">点击事件。</param>
    private void SelectAll_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedRole is { } role)
        {
            var all = SupportedCategories(role);
            ChangeCategories(_options[role].Categories == all ? ActivityReminderCategory.None : all);
        }
    }


    /// <summary>单独切换某类提醒。</summary>
    /// <param name="sender">类别复选框。</param>
    /// <param name="e">点击事件。</param>
    private void Category_Click(object sender, RoutedEventArgs e)
    {
        var categories = ActivityReminderCategory.None;
        if (EventsCheck.IsChecked == true) categories |= ActivityReminderCategory.Events;
        if (ChallengesCheck.IsChecked == true) categories |= ActivityReminderCategory.Challenges;
        if (OtherCheck.IsChecked == true) categories |= ActivityReminderCategory.Other;
        ChangeCategories(categories);
    }


    /// <summary>更新账号铃铛与全选状态，只有新增勾选时才检查系统通知。</summary>
    /// <param name="categories">本账号的新选择。</param>
    private void ChangeCategories(ActivityReminderCategory categories)
    {
        if (SelectedRole is not { } role)
        {
            return;
        }
        var before = _options[role];
        _options[role] = before with { Categories = categories };
        _changed.Add(role);
        role.HasReminder = _options[role].Enabled;
        ShowCategories(role, categories);
        if ((categories & ~before.Categories) != 0)
        {
            SystemNotificationFeedback.Check(sendTest: false, UpdateStatus);
        }
        else if (!role.HasReminder)
        {
            UpdateStatus(null);
        }
    }


    /// <summary>提前量按整数天计算，输入框清空时恢复上一次有效值。</summary>
    /// <param name="sender">当前类别的天数输入框。</param>
    /// <param name="e">天数变化。</param>
    private void Days_ValueChanged(NumberBox sender, NumberBoxValueChangedEventArgs e)
    {
        if (_loading || SelectedRole is not { } role)
        {
            return;
        }
        var options = _options[role];
        int previous = sender == EventsDays ? options.EventDays : sender == ChallengesDays ? options.ChallengeDays : options.OtherDays;
        int days = double.IsFinite(e.NewValue)
            ? (int)Math.Clamp(Math.Round(e.NewValue, MidpointRounding.AwayFromZero), 1, MaximumDays)
            : previous;
        if (days != e.NewValue)
        {
            sender.Value = days;
        }
        if (days == previous)
        {
            return;
        }
        _options[role] = sender == EventsDays ? options with { EventDays = days }
            : sender == ChallengesDays ? options with { ChallengeDays = days }
            : options with { OtherDays = days };
        _changed.Add(role);
    }


    /// <summary>每日复查开关只作用于所选账号。</summary>
    /// <param name="sender">每日提醒复选框。</param>
    /// <param name="e">点击事件。</param>
    private void Daily_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedRole is { } role)
        {
            _options[role] = _options[role] with { Daily = DailyCheck.IsChecked == true };
            _changed.Add(role);
        }
    }


    /// <summary>最后才唤醒后台，避免连选几个类别时先后发出多条通知。</summary>
    /// <param name="sender">当前窗口。</param>
    /// <param name="args">关闭事件。</param>
    private void Dialog_Closing(ContentDialog sender, ContentDialogClosingEventArgs args)
    {
        foreach (var role in _changed)
        {
            if (ActivityReminderStore.Load(role.Role) != _options[role])
            {
                ActivityReminderStore.Save(role.Role, _options[role]);
                _service.NotifyConfigChanged(role.Role);
            }
        }
    }


    /// <summary>复用系统通知测试，不消耗实际的活动提醒。</summary>
    [RelayCommand]
    private void SendTestNotification() => SystemNotificationFeedback.Check(sendTest: true, UpdateStatus);


    /// <summary>打开系统通知设置，失败时在底栏提示如何手动打开。</summary>
    /// <param name="sender">设置链接。</param>
    /// <param name="e">点击事件。</param>
    private async void OpenSystemSettings_Click(object sender, RoutedEventArgs e)
    {
        if (!await SystemNotificationFeedback.TryOpenSettingsAsync() && IsLoaded)
        {
            UpdateStatus(Lang.SystemNotificationSetting_OpenFailed);
        }
    }


    /// <summary>在底栏显示检查结果。</summary>
    /// <param name="message">警告内容，空时显示运行条件。</param>
    private void UpdateStatus(string? message)
    {
        WarningText = message ?? "";
        WarningVisibility = message is null ? Visibility.Collapsed : Visibility.Visible;
        HintVisibility = message is null ? Visibility.Visible : Visibility.Collapsed;
    }


    /// <summary>关闭配置窗口。</summary>
    [RelayCommand]
    private void Close() => Hide();
}
