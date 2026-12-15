using Starward.Features.CustomGame;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Xunit;

namespace Starward.Tests;

/// <summary>
/// 覆盖还原时并入「已移除的自定义游戏」（<see cref="CustomGameRestore.TryMergeRemoved"/>）：
/// 只补备份里有、本机没有的游戏，本机原有条目不动，同一 id 换了路径时以备份为准。
/// </summary>
public class CustomGameRestoreTests
{

    private static readonly string IdA = new('a', 32);
    private static readonly string IdB = new('b', 32);
    private static readonly string IdC = new('c', 32);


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
    public void BackupOnlyGame_IsRemembered_WithoutIcon()
    {
        bool changed = CustomGameRestore.TryMergeRemoved(Json(Game(IdA, @"C:\A\a.exe")), null, Json(Game(IdA, @"C:\A\a.exe"), Game(IdB, @"D:\B\b.exe", "b.png")), null, out string? merged);

        Assert.True(changed);
        CustomGameInfo removed = Assert.Single(Parse(merged!));
        Assert.Equal(IdB, removed.Id);
        Assert.Equal("Game " + IdB, removed.Name);
        Assert.Equal(@"D:\B\b.exe", removed.ExePath);
        // 图标文件不进备份，记下来也用不上
        Assert.Null(removed.IconFile);
    }


    [Fact]
    public void GamesStillInLocalList_AreSkipped()
    {
        string local = Json(Game(IdA, @"C:\A\a.exe"), Game(IdB, @"D:\B\b.exe"));
        bool changed = CustomGameRestore.TryMergeRemoved(local, null, Json(Game(IdA, @"E:\elsewhere\a.exe")), Json(Game(IdB, @"D:\B\b.exe")), out string? merged);

        Assert.False(changed);
        Assert.Null(merged);
    }


    [Fact]
    public void SameGameAlreadyRemovedLocally_IsUnchanged()
    {
        // 备份之后才在本机移除的游戏：两边记的是同一个 exe（大小写不同也算）
        string localRemoved = Json(Game(IdB, @"D:\B\b.exe"));
        bool changed = CustomGameRestore.TryMergeRemoved("[]", localRemoved, Json(Game(IdB, @"d:\b\B.EXE")), null, out string? merged);

        Assert.False(changed);
        Assert.Null(merged);
    }


    [Fact]
    public void LocalEntriesKept_BackupEntriesAppended_InOrder()
    {
        string localRemoved = Json(Game(IdA, @"C:\A\a.exe"));
        bool changed = CustomGameRestore.TryMergeRemoved(null, localRemoved, Json(Game(IdC, @"F:\C\c.exe")), Json(Game(IdB, @"D:\B\b.exe")), out string? merged);

        Assert.True(changed);
        // 本机原有的在前；备份里已移除的、仍在列表里的依次在后
        Assert.Equal([IdA, IdB, IdC], Parse(merged!).Select(x => x.Id));
    }


    [Fact]
    public void SameIdWithNewPath_TakesBackupAndMovesToEnd()
    {
        string localRemoved = Json(Game(IdB, @"D:\old\b.exe"), Game(IdA, @"C:\A\a.exe"));
        bool changed = CustomGameRestore.TryMergeRemoved(null, localRemoved, Json(Game(IdB, @"D:\new\b.exe")), null, out string? merged);

        Assert.True(changed);
        List<CustomGameInfo> list = Parse(merged!);
        Assert.Equal([IdA, IdB], list.Select(x => x.Id));
        Assert.Equal(@"D:\new\b.exe", list[^1].ExePath);
    }


    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("[]")]
    [InlineData("not json")]
    public void NothingUsableInBackup_IsUnchanged(string? backup)
    {
        Assert.False(CustomGameRestore.TryMergeRemoved(Json(Game(IdA, @"C:\A\a.exe")), null, backup, backup, out string? merged));
        Assert.Null(merged);
    }


    [Fact]
    public void CorruptLocalJson_IsTreatedAsEmpty()
    {
        bool changed = CustomGameRestore.TryMergeRemoved("{broken", "{broken", Json(Game(IdB, @"D:\B\b.exe")), null, out string? merged);

        Assert.True(changed);
        Assert.Equal(IdB, Assert.Single(Parse(merged!)).Id);
    }


    [Fact]
    public void EmptyId_IsIgnored()
    {
        Assert.False(CustomGameRestore.TryMergeRemoved(null, null, Json(Game("", @"D:\B\b.exe")), null, out _));
    }

}
