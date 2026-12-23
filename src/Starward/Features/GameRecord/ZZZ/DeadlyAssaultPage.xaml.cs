using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using Starward.Core;
using Starward.Core.GameRecord;
using Starward.Core.GameRecord.ZZZ.DeadlyAssault;
using Starward.Features.GameRecord.Share;
using Starward.Frameworks;
using Starward.Helpers;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;


namespace Starward.Features.GameRecord.ZZZ;

public sealed partial class DeadlyAssaultPage : PageBase
{


    private readonly ILogger<DeadlyAssaultPage> _logger = AppConfig.GetLogger<DeadlyAssaultPage>();

    private readonly GameRecordService _gameRecordService = AppConfig.GetService<GameRecordService>();



    public DeadlyAssaultPage()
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
        RecordRefreshConfigButton_Auto.WatchPage(this, InitializeDeadlyAssaultInfoData);
        await Task.Delay(16);
        InitializeDeadlyAssaultInfoData();
    }



    protected override void OnUnloaded()
    {
        CurrentDeadlyAssault = null;
        DeadlyAssaultList = null!;
    }



    public List<DeadlyAssaultInfo> DeadlyAssaultList { get; set => SetProperty(ref field, value); }


    public DeadlyAssaultInfo? CurrentDeadlyAssault
    {
        get;
        set
        {
            SetProperty(ref field, value);
            ShareRecordImageCommand.NotifyCanExecuteChanged();
        }
    }


    public bool IsSharingRecordImage
    {
        get;
        set
        {
            SetProperty(ref field, value);
            ShareRecordImageCommand.NotifyCanExecuteChanged();
        }
    }



    private void InitializeDeadlyAssaultInfoData()
    {
        try
        {
            CurrentDeadlyAssault = null;
            var list = _gameRecordService.GetDeadlyAssaultInfoList(gameRole);
            if (list.Count != 0)
            {
                DeadlyAssaultList = list;
                ListView_DeadlyAssault.SelectedIndex = 0;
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
            await _gameRecordService.RefreshDeadlyAssaultInfoAsync(gameRole, 1);
            await _gameRecordService.RefreshDeadlyAssaultInfoAsync(gameRole, 2);
            InitializeDeadlyAssaultInfoData();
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
    private Task OpenRankStatsAsync() => ZZZRankStatsDialog.OpenAsync(gameRole, ZZZRankBoard.DeadlyAssault, XamlRoot);



    private void ListView_DeadlyAssault_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        try
        {
            if (e.AddedItems.FirstOrDefault() is DeadlyAssaultInfo info)
            {
                CurrentDeadlyAssault = _gameRecordService.GetDeadlyAssaultInfo(gameRole, info.ZoneId);
                Image_Emoji.Visibility = (CurrentDeadlyAssault?.HasData ?? false) ? Visibility.Collapsed : Visibility.Visible;
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Selection changed ({gameBiz}, {uid}).", gameRole?.GameBiz, gameRole?.Uid);
        }
    }



    public static string RankPercentText(int value) => ZZZRankStatistics.FormatRank(value);


    /// <summary>
    /// 总分展示：有满分时显示「得分 / 满分」。
    /// </summary>
    public static string TotalScoreText(int score, int maxScore)
    {
        return maxScore > 0 ? $"{score} / {maxScore}" : score.ToString();
    }


    /// <summary>
    /// 绝境节点。列表为 null 时返回空列表，避免切期后残留上期阵容。
    /// </summary>
    public static IList<DeadlyAssaultNode> GetHardList(DeadlyAssaultInfo? info)
    {
        return info?.HardList ?? [];
    }


    /// <summary>
    /// 常规节点。列表为 null 时返回空列表，避免切期后残留上期阵容。
    /// </summary>
    public static IList<DeadlyAssaultNode> GetAllNodes(DeadlyAssaultInfo? info)
    {
        return info?.AllNodes ?? [];
    }


    /// <summary>将当前期危局强袭战通关记录绘制为分享图。</summary>
    [RelayCommand(CanExecute = nameof(CanShareRecordImage))]
    private async Task ShareRecordImageAsync()
    {
        if (CurrentDeadlyAssault is null)
        {
            return;
        }

        DeadlyAssaultInfo info = CurrentDeadlyAssault;
        await GameRecordShareHelper.ShareAsync(
            this,
            gameRole,
            _logger,
            busy => IsSharingRecordImage = busy,
            (bg, accent) => DeadlyAssaultShareRenderer.RenderAndSaveAsync(info, gameRole.Uid, bg, accent));
    }


    private bool CanShareRecordImage()
        => !IsSharingRecordImage && CurrentDeadlyAssault is not null && gameRole is not null;

}
