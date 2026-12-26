using Starward.Features.GameLauncher;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Starward.Tests;

/// <summary>
/// 常用命令行参数预设：按游戏生成的分组、命令行字符串的解析与组合、互斥关系。
/// </summary>
public class GameCommandLineArgumentTests
{

    private static GameCommandLineArgumentOption Get(List<GameCommandLineArgumentOption> options, string id) => options.Single(x => x.Id == id);


    /// <summary>解析后再组合，返回新的命令行字符串。</summary>
    private static string RoundTrip(string biz, string argument)
    {
        var options = GameCommandLineArgumentHelper.CreateOptions(biz);
        string custom = GameCommandLineArgumentHelper.ApplyFromArgumentString(options, argument);
        return GameCommandLineArgumentHelper.BuildArgumentString(options, custom);
    }


    [Theory]
    [InlineData("hk4e_cn", "BetterGI")]
    [InlineData("nap_cn", "OneDragon")]
    [InlineData("hkrpg_cn", "StarRailOneDragon,March7th")]
    [InlineData("hyg_cn", "MaaPetit")]
    [InlineData("hyg_global", "MaaPetit")]
    [InlineData("bh3_cn", "")]
    public void OnlyToolsOfCurrentGame(string biz, string expected)
    {
        var categories = GameCommandLineArgumentHelper.CreateOptions(biz)
            .Select(x => x.Category).Where(GameCommandLineArgumentHelper.IsToolCategory).Distinct();
        Assert.Equal(expected, string.Join(',', categories));
    }


    [Theory]
    [InlineData("hk4e_cn")]
    [InlineData("nap_cn")]
    [InlineData("hkrpg_cn")]
    [InlineData("hyg_cn")]
    [InlineData("bh3_cn")]
    public void EveryOptionHasUniqueIdAndTitle(string biz)
    {
        var options = GameCommandLineArgumentHelper.CreateOptions(biz);
        Assert.Equal(options.Count, options.Select(x => x.Id).Distinct().Count());
        // 漏写 Title 分支时会原样返回 Id
        Assert.All(options, x => Assert.NotEqual(x.Id, x.Title));
        Assert.All(options, x => Assert.False(string.IsNullOrWhiteSpace(x.Title)));
    }


    [Fact]
    public void StarRailOneDragonHasNoSleepOptions()
    {
        var options = GameCommandLineArgumentHelper.CreateOptions("hkrpg_cn");
        Assert.DoesNotContain(options, x => x.Key is "--hibernate" or "--sleep");
    }


    [Theory]
    // MaaPetit
    [InlineData("hyg_cn", "--autostart", "--autostart")]
    [InlineData("hyg_cn", "--autostart -i 日常 -q", "--autostart -i 日常 -q")]
    [InlineData("hyg_cn", "--autostart --instance \"日常 任务\" --quit-after-run", "--autostart -i \"日常 任务\" -q")]
    [InlineData("hyg_cn", "-popupwindow --autostart", "--autostart -popupwindow")]
    // 一条龙
    [InlineData("nap_cn", "-o -c --hibernate -i 1,2", "-o -c --hibernate -i 1,2")]
    [InlineData("nap_cn", "-o --sleep", "-o --sleep")]
    [InlineData("nap_cn", "-o -s", "-o -s")]
    [InlineData("hkrpg_cn", "--onedragon --shutdown 30 --instance 1", "-o -s 30 -i 1")]
    // 三月七
    [InlineData("hkrpg_cn", "unknowable", "unknowable")]
    [InlineData("hkrpg_cn", "preset_sync -popupwindow", "preset_sync -popupwindow")]
    // 原有预设
    [InlineData("hk4e_cn", "startOneDragon", "startOneDragon")]
    [InlineData("hk4e_cn", "startOneDragon 默认配置", "startOneDragon 默认配置")]
    [InlineData("hk4e_cn", "startOneDragon \"我的 配置\"", "startOneDragon \"我的 配置\"")]
    [InlineData("hk4e_cn", "--startGroups 切换队伍 \"关闭 游戏\" -popupwindow", "--startGroups 切换队伍 \"关闭 游戏\" -popupwindow")]
    [InlineData("hk4e_cn", "-screen-width 2560 -screen-height 1440 -screen-fullscreen 0 -foo bar", "-screen-fullscreen 0 -screen-width 2560 -screen-height 1440 -foo bar")]
    public void ParseAndBuild(string biz, string argument, string expected)
    {
        string built = RoundTrip(biz, argument);
        Assert.Equal(expected, built);
        // 再来一遍结果不变，保存后重新打开面板不会把参数改掉
        Assert.Equal(expected, RoundTrip(biz, built));
    }


    [Fact]
    public void NameWithSpaceIsQuotedOnlyInCommandLine()
    {
        var options = GameCommandLineArgumentHelper.CreateOptions("hyg_cn");
        var instance = Get(options, "maapetit_instance");
        Assert.True(instance.ShowWideValueEditor);

        instance.IsSelected = true;
        instance.Value = "日常 任务";
        Assert.Equal("-i \"日常 任务\"", instance.ToArgumentFragment());
        Assert.Equal("-i \"日常 任务\"", instance.TokenPreview);

        GameCommandLineArgumentHelper.ApplyFromArgumentString(options, "-i \"日常 任务\"");
        Assert.Equal("日常 任务", instance.Value);

        // 用户自己写了引号就保持原样
        instance.Value = "\"日常 任务\"";
        Assert.Equal("-i \"日常 任务\"", instance.ToArgumentFragment());
    }


    [Fact]
    public void RequiredNameLeftEmptyIsNotWritten()
    {
        var options = GameCommandLineArgumentHelper.CreateOptions("hyg_cn");
        Get(options, "maapetit_autostart").IsSelected = true;
        Get(options, "maapetit_instance").IsSelected = true;
        Get(options, "maapetit_quit").IsSelected = true;
        // 只写 -i 不带名称时，MaaPetit 会把后面的 -q 一起丢掉
        Assert.Equal("--autostart -q", GameCommandLineArgumentHelper.BuildArgumentString(options, null));
    }


    [Fact]
    public void MissingValueDoesNotSwallowNextOption()
    {
        var options = GameCommandLineArgumentHelper.CreateOptions("hyg_cn");
        GameCommandLineArgumentHelper.ApplyFromArgumentString(options, "--autostart -i -q");
        Assert.True(Get(options, "maapetit_quit").IsSelected);
        Assert.False(Get(options, "maapetit_instance").IsSelected);
    }


    [Fact]
    public void ExclusiveRules()
    {
        var hkrpg = GameCommandLineArgumentHelper.CreateOptions("hkrpg_cn");
        // 不同工具之间互斥；同一工具里可组合的不互斥；工具与 Unity 参数不互斥
        Assert.True(GameCommandLineArgumentHelper.AreMutuallyExclusive(Get(hkrpg, "onedragon_run"), Get(hkrpg, "m7a_main")));
        Assert.True(GameCommandLineArgumentHelper.AreMutuallyExclusive(Get(hkrpg, "m7a_daily"), Get(hkrpg, "m7a_main")));
        Assert.False(GameCommandLineArgumentHelper.AreMutuallyExclusive(Get(hkrpg, "onedragon_run"), Get(hkrpg, "onedragon_close_game")));
        Assert.False(GameCommandLineArgumentHelper.AreMutuallyExclusive(Get(hkrpg, "onedragon_run"), Get(hkrpg, "popupwindow")));
        Assert.False(GameCommandLineArgumentHelper.AreMutuallyExclusive(Get(hkrpg, "screen_width"), Get(hkrpg, "popupwindow")));

        var nap = GameCommandLineArgumentHelper.CreateOptions("nap_cn");
        Assert.True(GameCommandLineArgumentHelper.AreMutuallyExclusive(Get(nap, "onedragon_shutdown"), Get(nap, "onedragon_sleep")));
        Assert.True(GameCommandLineArgumentHelper.AreMutuallyExclusive(Get(nap, "onedragon_hibernate"), Get(nap, "onedragon_sleep")));
        Assert.False(GameCommandLineArgumentHelper.AreMutuallyExclusive(Get(nap, "onedragon_run"), Get(nap, "onedragon_sleep")));
    }

}
