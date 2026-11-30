using CommunityToolkit.Mvvm.ComponentModel;
using Starward.Core;
using Starward.Core.HoYoPlay;
using Starward.Features.CustomGame;
using System;
using System.IO;


namespace Starward.Features.GameSelector;

public partial class GameBizIcon : ObservableObject, IEquatable<GameBizIcon>
{


    public GameId GameId { get; set; }

    public GameBiz GameBiz { get; set; }


    public string GameIcon { get; set => SetProperty(ref field, value); }

    public string GameName { get; set => SetProperty(ref field, value); }

    public string ServerIcon { get; set => SetProperty(ref field, value); }

    public string ServerName { get; set => SetProperty(ref field, value); }

    public double MaskOpacity { get; set => SetProperty(ref field, value); } = 1.0;

    public bool IsPinned { get; set => SetProperty(ref field, value); }


    /// <summary>
    /// 用户自行添加的游戏：图标可换成用户选的图片，列表里还要多一个删除入口。
    /// </summary>
    public bool IsCustom => GameBiz.IsCustom;


    /// <summary>
    /// 非自定义游戏（决定图标用 <see cref="Controls.CachedImage"/> 还是本地 <see cref="Microsoft.UI.Xaml.Media.Imaging.BitmapImage"/>）。
    /// </summary>
    public bool IsNotCustom => !IsCustom;


    /// <summary>
    /// 自定义游戏的图标。本地文件直接给 <see cref="Microsoft.UI.Xaml.Media.Imaging.BitmapImage"/>，
    /// 与首页背景同一条加载路径；不要传 <c>AbsoluteUri</c>（中文路径会被转义成 %XX，WinUI 解不出来）。
    /// </summary>
    public Microsoft.UI.Xaml.Media.ImageSource? GameIconSource { get; private set => SetProperty(ref field, value); }


    private void UpdateGameIconSource()
    {
        if (!IsCustom)
        {
            GameIconSource = null;
            return;
        }
        string? path = CustomGameService.GetIconFilePath(CustomGameService.Get(GameBiz));
        if (string.IsNullOrWhiteSpace(path))
        {
            // 没有用户图标时退回内置手柄图标（ms-appx 走同一套 BitmapImage）
            path = Path.Combine(AppContext.BaseDirectory, "static", "custom_game.png");
            if (!File.Exists(path))
            {
                GameIconSource = null;
                return;
            }
        }
        try
        {
            GameIconSource = new Microsoft.UI.Xaml.Media.Imaging.BitmapImage(new Uri(path));
        }
        catch
        {
            GameIconSource = null;
        }
    }



    public bool IsSelected
    {
        get;
        set
        {
            field = value;
            MaskOpacity = value ? 0 : 1;
        }
    }



    public GameBizIcon(GameBiz gameBiz)
    {
        GameBiz = gameBiz;
        // 自定义游戏没有接口信息，GameId 由本地数据合成
        GameId = GameId.FromGameBiz(gameBiz) ?? CustomGameService.CreateGameId(gameBiz)!;
        GameIcon = GameBizToIcon(gameBiz);
        ServerIcon = GameBizToServerIcon(gameBiz);
        GameName = GameBizToName(gameBiz);
        ServerName = gameBiz.ToGameServerName();
        UpdateGameIconSource();
    }



    public GameBizIcon(GameInfo gameInfo)
    {
        GameId = gameInfo;
        GameBiz = gameInfo.GameBiz;
        GameIcon = gameInfo.Display.Icon.Url;
        ServerIcon = GameBizToServerIcon(gameInfo.GameBiz);
        GameName = gameInfo.Display.Name;
        ServerName = gameInfo.GameBiz.ToGameServerName();
    }



    public void UpdateInfo()
    {
        GameIcon = GameBizToIcon(GameBiz);
        ServerIcon = GameBizToServerIcon(GameBiz);
        GameName = GameBizToName(GameBiz);
        ServerName = GameBiz.ToGameServerName();
        UpdateGameIconSource();
    }


    public void UpdateInfo(GameInfo gameInfo)
    {
        GameIcon = gameInfo.Display.Icon.Url;
        ServerIcon = GameBizToServerIcon(gameInfo.GameBiz);
        GameName = gameInfo.Display.Name;
        ServerName = gameInfo.GameBiz.ToGameServerName();
    }



    private static string GameBizToIcon(GameBiz gameBiz)
    {
        if (gameBiz.IsCustom)
        {
            // 自定义游戏的实际图标走 GameIconSource（BitmapImage + 绝对路径）；
            // 这个字符串只作为「没有图标」时给其它绑定用的占位，指向内置手柄图标
            return "ms-appx:///static/custom_game.png";
        }
        return gameBiz.Game switch
        {
            GameBiz.bh3 => "ms-appx:///Assets/Image/icon_bh3.jpg",
            GameBiz.hk4e => "ms-appx:///Assets/Image/icon_ys.jpg",
            GameBiz.hkrpg => "ms-appx:///Assets/Image/icon_sr.jpg",
            GameBiz.nap => "ms-appx:///Assets/Image/icon_zzz.jpg",
            _ => "ms-appx:///Assets/Image/Transparent.png",
        };
    }


    private static string GameBizToName(GameBiz gameBiz)
    {
        if (gameBiz.IsCustom)
        {
            string name = CustomGameService.GetName(gameBiz);
            return string.IsNullOrWhiteSpace(name) ? gameBiz.CustomGameId : name;
        }
        return gameBiz.ToGameName();
    }


    private static string GameBizToServerIcon(GameBiz gameBiz)
    {
        return gameBiz.Server switch
        {
            "cn" => "ms-appx:///Assets/Image/gameicon_hyperion.png",
            "global" => "ms-appx:///Assets/Image/gameicon_hoyolab.png",
            "bilibili" => "ms-appx:///Assets/Image/gameicon_bilibili.png",
            _ => "ms-appx:///Assets/Image/Transparent.png",
        };
    }


    public bool Equals(GameBizIcon? other)
    {
        return ReferenceEquals(this, other) || GameBiz == other?.GameBiz;
    }

}
