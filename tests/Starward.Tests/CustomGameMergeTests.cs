using Starward.Features.CustomGame;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Xunit;

namespace Starward.Tests;

/// <summary>
/// 合并其他设备或备份的时长时对照自定义游戏（<see cref="CustomGameMerge.Plan"/>）：
/// 同 id 不处理；同一个 exe 对应到本机的 id（含本机移除过的）；本机没有的记进「已移除」，只看完整路径不看文件名。
/// </summary>
public class CustomGameMergeTests
{

    private static readonly string IdA = new('a', 32);
    private static readonly string IdB = new('b', 32);
    private static readonly string IdC = new('c', 32);
    private static readonly string IdR = new('9', 32);


    private static string Json(params CustomGameInfo[] games)
    {
        return JsonSerializer.Serialize(games.ToList(), CustomGameJsonContext.Default.ListCustomGameInfo);
    }


    private static List<CustomGameInfo> Parse(string json)
    {
        return JsonSerializer.Deserialize(json, CustomGameJsonContext.Default.ListCustomGameInfo)!;
    }


    private static CustomGameInfo Game(string id, string exe, string? icon = null)
    {
        return new CustomGameInfo { Id = id, Name = "Game " + id, ExePath = exe, IconFile = icon };
    }


    [Fact]
    public void SameExe_DifferentId_MapsToLocalGame()
    {
        CustomGameMergePlan plan = CustomGameMerge.Plan(Json(Game(IdA, @"D:\Games\X\x.exe")), null, Json(Game(IdR, @"d:\games\x\X.EXE")), null);

        Assert.Equal(IdA, Assert.Single(plan.IdMap, x => x.Key == IdR).Value);
        Assert.Equal([("custom_" + IdR, "custom_" + IdA)], plan.GameBizMap);
        Assert.Null(plan.RemovedCustomGames);
    }


    [Fact]
    public void SameExe_RemovedLocally_MapsToRemovedId()
    {
        // 本机移除过同一个 exe：对方的时长并到那个 id 下，重新添加时一起接回
        string localRemoved = Json(Game(IdB, @"D:\Games\X\x.exe"), Game(IdC, @"D:\Games\X\x.exe"));
        CustomGameMergePlan plan = CustomGameMerge.Plan("[]", localRemoved, Json(Game(IdR, @"D:\Games\X\x.exe")), null);

        // 与添加时按路径找回一样取最后一条
        Assert.Equal(IdC, plan.IdMap[IdR]);
        Assert.Null(plan.RemovedCustomGames);
    }


    [Fact]
    public void ActiveGameIsPreferredOverRemovedEntry()
    {
        string localRemoved = Json(Game(IdB, @"D:\Games\X\x.exe"));
        CustomGameMergePlan plan = CustomGameMerge.Plan(Json(Game(IdA, @"D:\Games\X\x.exe")), localRemoved, Json(Game(IdR, @"D:\Games\X\x.exe")), null);

        Assert.Equal(IdA, plan.IdMap[IdR]);
    }


    [Fact]
    public void SameFileNameInOtherFolder_IsNotMerged()
    {
        CustomGameMergePlan plan = CustomGameMerge.Plan(Json(Game(IdA, @"D:\Games\X\launcher.exe")), null, Json(Game(IdR, @"E:\Other\launcher.exe")), null);

        Assert.Empty(plan.IdMap);
        Assert.Equal(IdR, Assert.Single(Parse(plan.RemovedCustomGames!)).Id);
    }


    [Fact]
    public void PathIsNormalized()
    {
        CustomGameMergePlan plan = CustomGameMerge.Plan(Json(Game(IdA, @"D:\Games\X\x.exe")), null, Json(Game(IdR, @"D:\Games\Y\..\X\x.exe ")), null);

        Assert.Equal(IdA, plan.IdMap[IdR]);
    }


    [Fact]
    public void SameId_IsTheSameGame_EvenWithAnotherPath()
    {
        // 两边的数据同源（例如从对方的备份还原过），id 一致就是同一个游戏，路径改过也不动
        CustomGameMergePlan plan = CustomGameMerge.Plan(Json(Game(IdA, @"C:\A\a.exe")), null, Json(Game(IdA, @"E:\elsewhere\a.exe")), null);

        Assert.Empty(plan.IdMap);
        Assert.Null(plan.RemovedCustomGames);
    }


    [Fact]
    public void UnknownGame_IsRemembered_WithoutIcon()
    {
        CustomGameMergePlan plan = CustomGameMerge.Plan(Json(Game(IdA, @"C:\A\a.exe")), null, Json(Game(IdA, @"C:\A\a.exe"), Game(IdB, @"D:\B\b.exe", "b.png")), null);

        Assert.Empty(plan.IdMap);
        CustomGameInfo removed = Assert.Single(Parse(plan.RemovedCustomGames!));
        Assert.Equal(IdB, removed.Id);
        Assert.Equal("Game " + IdB, removed.Name);
        Assert.Equal(@"D:\B\b.exe", removed.ExePath);
        // 图标文件不跟着走
        Assert.Null(removed.IconFile);
    }


    [Fact]
    public void LocalEntriesKept_OtherEntriesAppended_InOrder()
    {
        string localRemoved = Json(Game(IdA, @"C:\A\a.exe"));
        CustomGameMergePlan plan = CustomGameMerge.Plan(null, localRemoved, Json(Game(IdC, @"F:\C\c.exe")), Json(Game(IdB, @"D:\B\b.exe")));

        // 本机原有的在前；对方已移除的、仍在列表里的依次在后
        Assert.Equal([IdA, IdB, IdC], Parse(plan.RemovedCustomGames!).Select(x => x.Id));
    }


    [Fact]
    public void SameIdWithNewPath_TakesOtherAndMovesToEnd()
    {
        string localRemoved = Json(Game(IdB, @"D:\old\b.exe"), Game(IdA, @"C:\A\a.exe"));
        CustomGameMergePlan plan = CustomGameMerge.Plan(null, localRemoved, Json(Game(IdB, @"D:\new\b.exe")), null);

        List<CustomGameInfo> list = Parse(plan.RemovedCustomGames!);
        Assert.Equal([IdA, IdB], list.Select(x => x.Id));
        Assert.Equal(@"D:\new\b.exe", list[^1].ExePath);
    }


    [Fact]
    public void OtherRemovedAndActiveWithSameExe_EndUpUnderOneId()
    {
        // 对方移除后又重新添加了同一个 exe（没接回），两个 id 的时长在本机合到一起
        CustomGameMergePlan plan = CustomGameMerge.Plan("[]", null, Json(Game(IdC, @"D:\B\b.exe")), Json(Game(IdB, @"D:\B\b.exe")));

        Assert.Equal(IdB, Assert.Single(Parse(plan.RemovedCustomGames!)).Id);
        Assert.Equal(IdB, plan.IdMap[IdC]);
    }


    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("[]")]
    [InlineData("not json")]
    public void NothingUsableFromOther_ChangesNothing(string? other)
    {
        CustomGameMergePlan plan = CustomGameMerge.Plan(Json(Game(IdA, @"C:\A\a.exe")), null, other, other);

        Assert.Empty(plan.IdMap);
        Assert.Null(plan.RemovedCustomGames);
    }


    [Fact]
    public void CorruptLocalJson_IsTreatedAsEmpty()
    {
        CustomGameMergePlan plan = CustomGameMerge.Plan("{broken", "{broken", Json(Game(IdB, @"D:\B\b.exe")), null);

        Assert.Equal(IdB, Assert.Single(Parse(plan.RemovedCustomGames!)).Id);
    }


    [Fact]
    public void EmptyIdOrPath_IsIgnoredOrNotMatched()
    {
        Assert.Null(CustomGameMerge.Plan(null, null, Json(Game("", @"D:\B\b.exe")), null).RemovedCustomGames);
        // 空路径不和任何游戏对上
        CustomGameMergePlan plan = CustomGameMerge.Plan(Json(Game(IdA, "")), null, Json(Game(IdR, "")), null);
        Assert.Empty(plan.IdMap);
    }

}
