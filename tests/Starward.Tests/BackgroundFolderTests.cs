using Starward.Features.CustomGame;
using Starward.Features.Database;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;

namespace Starward.Tests;

/// <summary>
/// 自定义游戏的背景文件夹（<see cref="BackgroundFolder"/>）：筛选文件、随机顺序、上次显示的记录。
/// </summary>
public sealed class BackgroundFolderTests : IDisposable
{

    private readonly string _folder = Directory.CreateTempSubdirectory("moonward_bgfolder_").FullName;


    public void Dispose() => Directory.Delete(_folder, true);


    private string Create(string name)
    {
        string path = Path.Join(_folder, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "");
        return path;
    }


    [Fact]
    public void GetFiles_KeepsSupportedTypes_IgnoresCase()
    {
        string[] supported = ["a.bmp", "b.JPG", "c.jpeg", "d.Png", "e.webp", "f.avif", "g.jxl", "h.MP4", "i.mkv", "j.webm", "壁纸 #1 100%.png"];
        string[] others = ["Thumbs.db", "desktop.ini", "k.txt", "l.gif", "m.mp4.tmp", "png", "n"];
        List<string> expected = supported.Select(Create).ToList();
        foreach (string name in others)
        {
            Create(name);
        }

        Assert.Equal(expected.Order(), BackgroundFolder.GetFiles(_folder).Order());
    }


    [Fact]
    public void GetFiles_SkipsSubfoldersAndHiddenFiles()
    {
        string visible = Create("a.png");
        Create(@"sub\b.png");
        Directory.CreateDirectory(Path.Join(_folder, "folder.png"));
        File.SetAttributes(Create("c.png"), FileAttributes.Hidden);

        Assert.Equal([visible], BackgroundFolder.GetFiles(_folder));
    }


    [Theory]
    [InlineData("")]
    [InlineData(@"Z:\moonward\not\exist")]
    [InlineData(@"C:\moonward_not_exist_folder")]
    public void GetFiles_UnavailableFolder_ReturnsEmpty(string folder)
    {
        Assert.Empty(BackgroundFolder.GetFiles(folder));
    }


    [Fact]
    public void GetFiles_PathIsFile_ReturnsEmpty()
    {
        Assert.Empty(BackgroundFolder.GetFiles(Create("a.png")));
    }


    [Fact]
    public void Shuffle_KeepsAllFiles_LastShownGoesLast()
    {
        string[] files = Enumerable.Range(0, 20).Select(x => $@"D:\bg\{x}.png").ToArray();
        for (int i = 0; i < 50; i++)
        {
            List<string> result = BackgroundFolder.Shuffle(files, "7.PNG");
            Assert.Equal(files.Order(), result.Order());
            Assert.Equal(@"D:\bg\7.png", result[^1]);
        }
    }


    [Fact]
    public void Shuffle_EveryOtherFileCanComeFirst()
    {
        string[] files = [@"D:\bg\a.png", @"D:\bg\b.png", @"D:\bg\c.png"];
        HashSet<string> first = Enumerable.Range(0, 200).Select(_ => BackgroundFolder.Shuffle(files, "a.png")[0]).ToHashSet();
        Assert.Equal([@"D:\bg\b.png", @"D:\bg\c.png"], first.Order());
    }


    [Fact]
    public void Shuffle_OnlyLastShownLeft_StillReturnsIt()
    {
        Assert.Equal([@"D:\bg\a.png"], BackgroundFolder.Shuffle([@"D:\bg\a.png"], "a.png"));
        Assert.Empty(BackgroundFolder.Shuffle([], "a.png"));
    }


    [Theory]
    [InlineData("a.png")]
    [InlineData("link_0123456789abcdef_0123456789abcdef.png")]
    [InlineData(null)]
    public void Record_RoundTrips(string? fileName)
    {
        Assert.True(BackgroundFolder.TryParseRecord(BackgroundFolder.ToRecord(fileName), out string? parsed));
        Assert.Equal(fileName, parsed);
    }


    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("a.png")]
    [InlineData("folder.png")]
    [InlineData("link_0123456789abcdef_0123456789abcdef.png")]
    public void Record_OtherBackgrounds_AreNotFolder(string? record)
    {
        Assert.False(BackgroundFolder.TryParseRecord(record, out string? fileName));
        Assert.Null(fileName);
    }


    [Fact]
    public void Record_IsNotMistakenForLinkFile()
    {
        string key = BackgroundLinkFile.GetKey("https://a.com/1.png");
        string name = BackgroundLinkFile.GetFileName(key, "0123456789abcdef", ".png");
        Assert.True(BackgroundLinkFile.IsFileOf(name, key));
        Assert.False(BackgroundLinkFile.IsFileOf(BackgroundFolder.ToRecord(name), key));
    }


    [Fact]
    public void SettingKey_IsBackedUp()
    {
        Assert.True(BackupDataPolicy.IsSettingBackedUp("background_folder_custom_0123456789abcdef0123456789abcdef"));
    }

}
