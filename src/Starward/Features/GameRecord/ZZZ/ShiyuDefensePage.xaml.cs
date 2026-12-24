using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using Starward.Core;
using Starward.Core.GameRecord;
using Starward.Core.GameRecord.ZZZ.ShiyuDefense;
using Starward.Features.GameRecord.Share;
using Starward.Frameworks;
using Starward.Helpers;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;


namespace Starward.Features.GameRecord.ZZZ;

public sealed partial class ShiyuDefensePage : PageBase
{


    private readonly ILogger<ShiyuDefensePage> _logger = AppConfig.GetLogger<ShiyuDefensePage>();

    private readonly GameRecordService _gameRecordService = AppConfig.GetService<GameRecordService>();



    public ShiyuDefensePage()
    {
        this.InitializeComponent();
    }



    private GameRecordRole gameRole;


    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        if (e.Parameter is GameRecordRole role)
        {
            gameRole = role;
            RecordRefreshConfigButton_Auto.GameRole = role;
        }
    }



    protected override async void OnLoaded()
    {
        RecordRefreshConfigButton_Auto.WatchPage(this, InitializeShiyuDefenseInfoData);
        await Task.Delay(16);
        InitializeShiyuDefenseInfoData();
    }



    protected override void OnUnloaded()
    {
        CurrentShiyuDefense = null;
        CurrentShiyuDefenseV2 = null;
        ShiyuDefenseList = null!;
    }



    public List<ShiyuDefenseInfo> ShiyuDefenseList { get; set => SetProperty(ref field, value); }


    public ShiyuDefenseInfo? CurrentShiyuDefense
    {
        get;
        set
        {
            SetProperty(ref field, value);
            ShareRecordImageCommand.NotifyCanExecuteChanged();
        }
    }


    public ShiyuDefenseInfoV2? CurrentShiyuDefenseV2
    {
        get;
        set
        {
            SetProperty(ref field, value);
            ShareRecordImageCommand.NotifyCanExecuteChanged();
            OnPropertyChanged(nameof(HeaderMaxWidth));
        }
    }


    /// <summary>
    /// 标题行最大宽度：新版的卡片最宽 680 居中，标题行跟着对齐；旧版占满。
    /// 不用固定宽度：有些语言左侧「排名统计」按钮较宽，右侧不足 680，固定宽度会把刷新按钮裁掉一截。
    /// </summary>
    public double HeaderMaxWidth => CurrentShiyuDefenseV2 is null ? double.PositiveInfinity : 680;


    public bool IsSharingRecordImage
    {
        get;
        set
        {
            SetProperty(ref field, value);
            ShareRecordImageCommand.NotifyCanExecuteChanged();
        }
    }



    private void InitializeShiyuDefenseInfoData()
    {
        try
        {
            CurrentShiyuDefense = null;
            CurrentShiyuDefenseV2 = null;
            var list = _gameRecordService.GetShiyuDefenseInfoList(gameRole);
            if (list.Count != 0)
            {
                ShiyuDefenseList = list;
                ListView_ShiyuDefense.SelectedIndex = 0;
            }
            else
            {
                Image_Emoji.Visibility = Visibility.Visible;
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Init shiyu defense data ({gameBiz}, {uid}).", gameRole?.GameBiz, gameRole?.Uid);
        }
    }




    [RelayCommand]
    private async Task RefreshDataAsync()
    {
        try
        {
            if (gameRole is null)
            {
                return;
            }
            await _gameRecordService.RefreshShiyuDefenseInfoAsync(gameRole, 1);
            await _gameRecordService.RefreshShiyuDefenseInfoAsync(gameRole, 2);
            InitializeShiyuDefenseInfoData();
        }
        catch (miHoYoApiException ex)
        {
            _logger.LogError(ex, "Refresh shiyu defense data ({gameBiz}, {uid}).", gameRole?.GameBiz, gameRole?.Uid);
            GameRecordPage.HandleMiHoYoApiException(ex, preferredRole: gameRole);
        }
        catch (HttpRequestException ex)
        {
            _logger.LogError(ex, "Refresh shiyu defense data ({gameBiz}, {uid}).", gameRole?.GameBiz, gameRole?.Uid);
            GameRecordPage.HandleMiHoYoHttpException(ex);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Refresh shiyu defense data ({gameBiz}, {uid}).", gameRole?.GameBiz, gameRole?.Uid);
            InAppToast.MainWindow?.Error(ex);
        }
    }



    /// <summary>打开本账号的排名统计。</summary>
    [RelayCommand]
    private Task OpenRankStatsAsync() => ZZZRankStatsDialog.OpenAsync(gameRole, ZZZRankBoard.ShiyuDefense, XamlRoot);



    private void ListView_ShiyuDefense_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        try
        {
            if (e.AddedItems.FirstOrDefault() is ShiyuDefenseInfo info)
            {
                CurrentShiyuDefense = null;
                CurrentShiyuDefenseV2 = null;
                var detail = _gameRecordService.GetShiyuDefenseInfo(gameRole, info.ScheduleId);
                if (detail is ShiyuDefenseInfo infoV1)
                {
                    CurrentShiyuDefense = infoV1;
                }
                else if (detail is ShiyuDefenseInfoV2 infov2)
                {
                    CurrentShiyuDefenseV2 = infov2;
                }
                Image_Emoji.Visibility = (info?.HasData ?? false) ? Visibility.Collapsed : Visibility.Visible;
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Selection changed ({gameBiz}, {uid}).", gameRole?.GameBiz, gameRole?.Uid);
        }
    }


    public static string PerformancesTime(int second)
    {
        var ts = TimeSpan.FromSeconds(second);
        return $"{ts.Minutes}m {ts.Seconds:D2}s";
    }


    public static Visibility ElementWeaknessVisibility(int value, int weakOrResist)
    {
        return value == weakOrResist ? Visibility.Visible : Visibility.Collapsed;
    }



    public static Visibility V1VersionVisibility(string value)
    {
        return value is "v1" ? Visibility.Visible : Visibility.Collapsed;
    }


    public static Visibility V2VersionVisibility(string value)
    {
        return value is "v2" ? Visibility.Visible : Visibility.Collapsed;
    }


    public static string RankPercentText(int value) => ZZZRankStatistics.FormatRank(value);


    public static Visibility ChallengeTimeVisibility(DateTime dateTime)
    {
        return dateTime == DateTime.MinValue ? Visibility.Collapsed : Visibility.Visible;
    }


    public string GetFourthLayerChallengeTime(ShiyuDefenseInfoV2 info)
    {
        if (info is null)
        {
            return string.Empty;
        }
        var time = info.Brief?.ChallengeTime ?? default;
        if (time == DateTime.MinValue)
        {
            time = info.FourthLayerDetail?.ChallengeTime ?? default;
        }
        if (time == DateTime.MinValue)
        {
            return string.Empty;
        }
        return time.ToString("yyyy-MM-dd HH:mm:ss");
    }


    /// <summary>
    /// 第五防线挑战列表。中间节点为 null 时返回空列表，避免 x:Bind 跳过更新导致切期后残留上期数据。
    /// </summary>
    public static IList<ShiyuDefenseV2FifthLayerChallengeInfo> GetFifthLayerChallenges(ShiyuDefenseInfoV2? info)
    {
        return info?.FifthLayerDetail?.LayerChallenges ?? [];
    }


    /// <summary>
    /// 第四防线挑战列表。中间节点为 null 时返回空列表，避免 x:Bind 跳过更新导致 ItemsControl 残留上期数据。
    /// </summary>
    public static IList<ShiyuDefenseV2FourthLayerChallengeInfo> GetFourthLayerChallenges(ShiyuDefenseInfoV2? info)
    {
        return info?.FourthLayerDetail?.LayerChallenges ?? [];
    }


    /// <summary>将当前期式舆防卫战通关记录绘制为分享图（v1 / v2 与页面一致）。</summary>
    [RelayCommand(CanExecute = nameof(CanShareRecordImage))]
    private async Task ShareRecordImageAsync()
    {
        if (CurrentShiyuDefense is ShiyuDefenseInfo v1)
        {
            await GameRecordShareHelper.ShareAsync(
                this,
                gameRole,
                _logger,
                busy => IsSharingRecordImage = busy,
                (bg, accent) => ShiyuDefenseShareRenderer.RenderAndSaveAsync(v1, gameRole.Uid, bg, accent));
            return;
        }

        if (CurrentShiyuDefenseV2 is ShiyuDefenseInfoV2 v2)
        {
            await GameRecordShareHelper.ShareAsync(
                this,
                gameRole,
                _logger,
                busy => IsSharingRecordImage = busy,
                (bg, accent) => ShiyuDefenseShareRenderer.RenderAndSaveAsync(v2, gameRole.Uid, bg, accent));
        }
    }


    private bool CanShareRecordImage()
        => !IsSharingRecordImage && gameRole is not null && (CurrentShiyuDefense is not null || CurrentShiyuDefenseV2 is not null);

}
