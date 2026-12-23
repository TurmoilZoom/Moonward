using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Starward.Core.GameRecord;
using Starward.Core.GameRecord.ZZZ;
using Starward.Core.GameRecord.ZZZ.ShiyuDefense;
using Starward.Features.PlayTime;
using Starward.Helpers;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Windows.UI;

namespace Starward.Features.GameRecord.ZZZ;

/// <summary>
/// 带全服排名的绝区零战绩板块。
/// </summary>
public enum ZZZRankBoard
{
    DeadlyAssault,
    ShiyuDefense,
}


/// <summary>概要卡片。</summary>
public sealed class ZZZRankStatCard
{
    public string Title { get; set; } = "";
    public string Value { get; set; } = "";
    public string SubText { get; set; } = "";
    public double Width { get; set; }
}


/// <summary>「常用队伍」的一行。</summary>
public sealed class ZZZTeamUsageView
{
    public List<ZZZAvatar> Avatars { get; set; } = [];
    public string? BuddyIcon { get; set; }
    public string CountText { get; set; } = "";
    public string BestScoreText { get; set; } = "";
}


/// <summary>「常用代理人」的一格。</summary>
public sealed class ZZZAgentUsageView
{
    public ZZZAvatar Avatar { get; set; } = null!;
    public string UsageText { get; set; } = "";
    public string TooltipText { get; set; } = "";
}


/// <summary>
/// 危局强袭战、式舆防卫战的排名统计：排名与总分曲线、概要数字、常用队伍与代理人。只读本地库，不联网。
/// </summary>
[INotifyPropertyChanged]
public sealed partial class ZZZRankStatsDialog : ContentDialog
{

    /// <summary>概要卡片一行的总宽与间距，与 XAML 中的对话框宽度、StackPanel 间距一致。</summary>
    private const double StatCardsWidth = 960, StatCardSpacing = 8;

    private const int MaxTeamCount = 10;

    /// <summary>「常用代理人」一行放得下的数量。</summary>
    private const int MaxAgentCount = 10;


    private readonly ILogger<ZZZRankStatsDialog> _logger = AppConfig.GetLogger<ZZZRankStatsDialog>();

    private readonly GameRecordService _gameRecordService = AppConfig.GetService<GameRecordService>();

    /// <summary>有排名的期数，由旧到新。</summary>
    private List<ZZZRankPeriod> _periods = [];


    private readonly GameRecordRole _gameRole;

    private readonly ZZZRankBoard _board;


    private ZZZRankStatsDialog(GameRecordRole gameRole, ZZZRankBoard board)
    {
        _gameRole = gameRole;
        _board = board;
        InitializeComponent();
        Loaded += ZZZRankStatsDialog_Loaded;
        Unloaded += ZZZRankStatsDialog_Unloaded;
    }


    public string BoardName => _board is ZZZRankBoard.DeadlyAssault ? Lang.HoyolabToolboxPage_DeadlyAssault : Lang.HoyolabToolboxPage_ShiyuDefense;


    /// <summary>绝境那条线的颜色。强调色随壁纸变化，可能与它相近，所以数据点另外画成空心。</summary>
    public Brush HardModeBrush { get; } = new SolidColorBrush(Color.FromArgb(0xFF, 0xE7, 0x66, 0x24));


    public List<ZZZRankStatCard>? StatCards { get; set => SetProperty(ref field, value); }


    public List<ZZZTeamUsageView>? Teams { get; set => SetProperty(ref field, value); }


    public List<ZZZAgentUsageView>? Agents { get; set => SetProperty(ref field, value); }


    /// <summary>有阵容详情。米游社当期可能只给排名和总分。</summary>
    public bool HasLineup { get; set => SetProperty(ref field, value); }



    private async void ZZZRankStatsDialog_Loaded(object sender, RoutedEventArgs e)
    {
        try
        {
            _periods = await Task.Run(LoadPeriods);
            if (_periods.Count == 0)
            {
                StackPanel_Empty.Visibility = Visibility.Visible;
                return;
            }
            UpdateStatCards();
            UpdateLineup();
            Grid_Content.Visibility = Visibility.Visible;
            UpdateChart();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Load rank stats ({board}, {gameBiz}, {uid}).", _board, _gameRole.GameBiz, _gameRole.Uid);
            StackPanel_Empty.Visibility = Visibility.Visible;
        }
    }


    private void ZZZRankStatsDialog_Unloaded(object sender, RoutedEventArgs e)
    {
        Loaded -= ZZZRankStatsDialog_Loaded;
        Unloaded -= ZZZRankStatsDialog_Unloaded;
        LineChart_Main.SetData(null);
        StatCards = null;
        Teams = null;
        Agents = null;
    }


    /// <summary>
    /// 从本地库读出全部有排名的期数，由旧到新。
    /// </summary>
    private List<ZZZRankPeriod> LoadPeriods()
    {
        IEnumerable<ZZZRankPeriod> periods = _board switch
        {
            ZZZRankBoard.DeadlyAssault => _gameRecordService.GetDeadlyAssaultInfoList(_gameRole)
                .Select(x => _gameRecordService.GetDeadlyAssaultInfo(_gameRole, x.ZoneId))
                .Where(x => x is not null)
                .Select(x => ZZZRankStatistics.FromDeadlyAssault(x!)),
            _ => _gameRecordService.GetShiyuDefenseInfoList(_gameRole)
                .Where(x => x.Version is "v2")
                .Select(x => _gameRecordService.GetShiyuDefenseInfo(_gameRole, x.ScheduleId))
                .OfType<ShiyuDefenseInfoV2>()
                .Select(ZZZRankStatistics.FromShiyuDefense),
        };
        return [.. periods.Where(x => x.RankPercent > 0).OrderBy(x => x.StartTime)];
    }


    private void UpdateStatCards()
    {
        ZZZRankPeriod best = _periods.MinBy(x => x.RankPercent)!;
        ZZZRankPeriod highest = _periods.MaxBy(x => x.Score)!;
        ZZZRankPeriod? bestHard = _periods.Where(x => x.HardRankPercent > 0).MinBy(x => x.HardRankPercent);
        var cards = new List<ZZZRankStatCard>
        {
            new() { Title = Lang.ZZZRankStats_BestRank, Value = ZZZRankStatistics.FormatRank(best.RankPercent), SubText = FormatPeriod(best) },
            new()
            {
                Title = Lang.ZZZRankStats_AverageRank,
                Value = ZZZRankStatistics.FormatRank((int)Math.Round(_periods.Average(x => x.RankPercent))),
                SubText = string.Format(Lang.ZZZRankStats_PeriodCount, _periods.Count),
            },
            new()
            {
                Title = Lang.ZZZRankStats_LatestRank,
                Value = ZZZRankStatistics.FormatRank(_periods[^1].RankPercent),
                SubText = _periods.Count > 1
                    ? string.Format(Lang.ZZZRankStats_PreviousRank, ZZZRankStatistics.FormatRank(_periods[^2].RankPercent))
                    : FormatPeriod(_periods[^1]),
            },
        };
        if (bestHard is not null)
        {
            cards.Add(new ZZZRankStatCard { Title = Lang.ZZZRankStats_BestHardRank, Value = ZZZRankStatistics.FormatRank(bestHard.HardRankPercent), SubText = FormatPeriod(bestHard) });
        }
        cards.Add(new ZZZRankStatCard { Title = Lang.ZZZRankStats_HighestScore, Value = FormatScore(highest.Score), SubText = FormatPeriod(highest) });
        foreach (ZZZRankStatCard card in cards)
        {
            card.Width = (StatCardsWidth - StatCardSpacing * (cards.Count - 1)) / cards.Count;
        }
        StatCards = cards;
    }


    private void UpdateLineup()
    {
        // 出场率只按有阵容详情的期数算，否则缺详情的期数会把它拉低
        int lineupCount = _periods.Count(x => x.Battles.Count > 0);
        HasLineup = lineupCount > 0;
        Teams = ZZZRankStatistics.GetTeams(_periods, MaxTeamCount).ConvertAll(x => new ZZZTeamUsageView
        {
            Avatars = x.Avatars,
            BuddyIcon = x.Buddy?.RectangleUrl,
            CountText = string.Format(Lang.ZZZRankStats_UsedTimes, x.BattleCount),
            BestScoreText = x.BestScore > 0 ? string.Format(Lang.ZZZRankStats_TeamBestScore, FormatScore(x.BestScore)) : "",
        });
        Agents = ZZZRankStatistics.GetAgents(_periods, MaxAgentCount).ConvertAll(x => new ZZZAgentUsageView
        {
            Avatar = x.Avatar,
            UsageText = $"{100.0 * x.PeriodCount / lineupCount:0}%",
            TooltipText = string.Format(Lang.ZZZRankStats_AgentUsageTip, x.PeriodCount, lineupCount),
        });
    }


    private void Segmented_Metric_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        UpdateChart();
    }


    private void UpdateChart()
    {
        // 选择器初始化时也会触发一次，此时还没有数据
        if (_periods.Count == 0)
        {
            return;
        }
        bool showScore = Segmented_Metric.SelectedIndex == 1;
        bool showHard = !showScore && _periods.Any(x => x.HardRankPercent > 0);
        StackPanel_Legend.Visibility = showHard ? Visibility.Visible : Visibility.Collapsed;

        var series = new List<LineChartSeries>
        {
            new()
            {
                Stroke = ChartHelpers.GetResource<Brush>("AccentFillColorDefaultBrush"),
                Values = _periods.ConvertAll(x => (double?)(showScore ? x.Score : x.RankPercent / 100.0)),
            },
        };
        if (showHard)
        {
            series.Add(new LineChartSeries
            {
                Stroke = HardModeBrush,
                IsHollow = true,
                Values = _periods.ConvertAll(x => x.HardRankPercent > 0 ? x.HardRankPercent / 100.0 : (double?)null),
            });
        }
        double max = series.SelectMany(x => x.Values).Max()!.Value;
        LineChart_Main.SetData(new LineChartData
        {
            Dates = _periods.ConvertAll(x => x.StartTime),
            Tooltips = _periods.ConvertAll(GetTooltip),
            Series = series,
            // 排名从 0% 起，顶端就是全服第一；总分每期都在高位，从 0 起会压成一条平线
            Axis = LineChartMath.CreateAxis(showScore ? _periods.Min(x => x.Score) : 0, max),
            IsInverted = !showScore,
            FormatAxisLabel = showScore ? x => x.ToString("N0", CultureInfo.CurrentCulture) : x => $"{x:0.##}%",
        });
    }


    private string GetTooltip(ZZZRankPeriod period)
    {
        var lines = new List<string>
        {
            $"{period.StartTime:yyyy/MM/dd} - {period.EndTime:yyyy/MM/dd}",
            $"{Lang.DeadlyAssaultPage_GlobalTopPercent}  {ZZZRankStatistics.FormatRank(period.RankPercent)}",
        };
        if (period.HardRankPercent > 0)
        {
            lines.Add($"{Lang.DeadlyAssaultPage_GlobalTopPercent} ({Lang.DeadlyAssaultPage_HardMode})  {ZZZRankStatistics.FormatRank(period.HardRankPercent)}");
        }
        lines.Add($"{Lang.DeadlyAssaultPage_TotalScore.Trim()}  {FormatScore(period.Score)}");
        return string.Join('\n', lines);
    }


    /// <summary>用开始日期指代一期，与页面左侧列表一致。</summary>
    private static string FormatPeriod(ZZZRankPeriod period) => period.StartTime.ToString("yyyy-MM-dd");


    private static string FormatScore(int score) => score.ToString("N0", CultureInfo.CurrentCulture);


    [RelayCommand]
    private void Close()
    {
        Hide();
    }


    /// <summary>
    /// 打开排名统计对话框。
    /// </summary>
    /// <param name="role">当前账号，为 null 时不打开</param>
    /// <param name="board">统计哪个板块</param>
    /// <param name="xamlRoot">所在页面的 XamlRoot</param>
    public static async Task OpenAsync(GameRecordRole? role, ZZZRankBoard board, XamlRoot xamlRoot)
    {
        if (role is null)
        {
            return;
        }
        try
        {
            await new ZZZRankStatsDialog(role, board) { XamlRoot = xamlRoot }.ShowAsync();
        }
        catch (Exception ex)
        {
            AppConfig.GetLogger<ZZZRankStatsDialog>().LogError(ex, "Open rank stats dialog ({board}).", board);
            InAppToast.MainWindow?.Error(ex);
        }
    }


}
