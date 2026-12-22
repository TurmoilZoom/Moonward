using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using Starward.AnimatedVisuals;
using Starward.Controls;
using Starward.Core;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Starward.Features.GameLauncher;

/// <summary>
/// 首页右侧功能栏各功能项的元信息：哪些区服支持、显示名称与图标。供首页和自定义功能栏对话框共用。
/// </summary>
internal static class RightToolbarItemCatalog
{

    /// <summary>
    /// 某个游戏的全部区服。
    /// </summary>
    /// <param name="game">游戏（不分区服），如 <c>hk4e</c>。</param>
    /// <returns>该游戏的区服列表。</returns>
    public static IEnumerable<GameBiz> GetServers(string game)
    {
        return GameBiz.AllGameBizs.Where(x => x.Game == game);
    }


    /// <summary>
    /// 某个区服是否有这个功能。与各按钮自己的显示条件一致，但不含登录状态。
    /// </summary>
    /// <param name="biz">区服。</param>
    /// <param name="item">功能项。</param>
    /// <returns>支持时为 <see langword="true"/>。</returns>
    public static bool IsSupported(GameBiz biz, RightToolbarItem item)
    {
        GameFeatureConfig feature = GameFeatureConfig.FromGameBiz(biz);
        return item switch
        {
            RightToolbarItem.CloudGame => feature.SupportCloudGame,
            RightToolbarItem.DailyNote => feature.SupportDailyNote,
            RightToolbarItem.TimeNode => feature.SupportTimeNode,
            RightToolbarItem.MapTool => feature.SupportMapTool,
            RightToolbarItem.RedeemCode => feature.SupportRedeemCode,
            RightToolbarItem.SignIn => feature.SupportSignIn,
            _ => false,
        };
    }


    /// <summary>
    /// 该游戏至少有一个区服支持这个功能。
    /// </summary>
    /// <param name="game">游戏（不分区服）。</param>
    /// <param name="item">功能项。</param>
    /// <returns>有区服支持时为 <see langword="true"/>。</returns>
    public static bool IsSupportedByGame(string game, RightToolbarItem item)
    {
        return GetServers(game).Any(x => IsSupported(x, item));
    }


    /// <summary>
    /// 只有部分区服支持时的说明，如「仅国服 / B服」；全部区服都支持时为 null。
    /// </summary>
    /// <param name="game">游戏（不分区服）。</param>
    /// <param name="item">功能项。</param>
    /// <returns>说明文字或 null。</returns>
    public static string? GetServerLimitText(string game, RightToolbarItem item)
    {
        List<GameBiz> servers = GetServers(game).ToList();
        List<GameBiz> supported = servers.Where(x => IsSupported(x, item)).ToList();
        if (supported.Count == 0 || supported.Count == servers.Count)
        {
            return null;
        }
        return string.Format(Lang.RightToolbarCustomize_ServerLimited, string.Join(" / ", supported.Select(x => x.ToGameServerName())));
    }


    /// <summary>
    /// 功能项名称，与首页按钮的悬停提示一致。
    /// </summary>
    /// <param name="item">功能项。</param>
    /// <returns>本地化名称。</returns>
    public static string GetTitle(RightToolbarItem item)
    {
        return item switch
        {
            RightToolbarItem.CloudGame => Lang.CloudGameButton_CloudGame,
            RightToolbarItem.DailyNote => Lang.DailyNoteButton_Title,
            RightToolbarItem.TimeNode => Lang.TimeNodeButton_Title,
            RightToolbarItem.MapTool => Lang.MapToolButton_Title,
            RightToolbarItem.RedeemCode => Lang.RedeemCodeButton_Title,
            RightToolbarItem.SignIn => Lang.SignInButton_Title,
            _ => item.ToString(),
        };
    }


    /// <summary>
    /// 为自定义功能栏创建缩小的预览，保持与首页相同的图标和悬停行为。
    /// </summary>
    /// <param name="item">功能项。</param>
    /// <param name="game">所属游戏，星布谷地签到使用专属图片。</param>
    /// <param name="hoverTarget">接收指针事件的整行。</param>
    /// <returns>放入 32×32 预览格的图标。</returns>
    public static FrameworkElement CreateIcon(RightToolbarItem item, string game, UIElement hoverTarget)
    {
        if (item == RightToolbarItem.SignIn && game == GameBiz.hyg)
        {
            return new Image
            {
                Width = 22,
                Height = 22,
                Source = new BitmapImage
                {
                    DecodePixelHeight = 22,
                    DecodePixelType = DecodePixelType.Logical,
                    UriSource = new Uri("ms-appx:///static/hyg_signin.png"),
                },
            };
        }
        var player = new AnimatedVisualPlayer { Width = 26, Height = 26 };
        InitializePlayer(player, item, hoverTarget);
        return player;
    }


    /// <summary>
    /// 初始化工具栏图标。按钮和预览行各在构造时调用一次，重排或重新加载时不重复挂接事件。
    /// </summary>
    /// <param name="player">与宿主同生命周期的播放器。</param>
    /// <param name="item">功能项。</param>
    /// <param name="hoverTarget">整个按钮或预览行，图标本身不参与命中测试。</param>
    /// <exception cref="ArgumentOutOfRangeException">未定义图标的功能项。</exception>
    public static void InitializePlayer(AnimatedVisualPlayer player, RightToolbarItem item, UIElement hoverTarget)
    {
        player.AutoPlay = false;
        player.IsHitTestVisible = false;
        player.Stretch = Microsoft.UI.Xaml.Media.Stretch.Uniform;
        player.Source = item switch
        {
            RightToolbarItem.CloudGame => new ToolbarCloudGame(),
            RightToolbarItem.DailyNote => new ToolbarDailyNote(),
            RightToolbarItem.TimeNode => new ToolbarTimeNode(),
            RightToolbarItem.MapTool => new ToolbarMapTool(),
            RightToolbarItem.RedeemCode => new ToolbarRedeemCode(),
            RightToolbarItem.SignIn => new ToolbarSignIn(),
            _ => throw new ArgumentOutOfRangeException(nameof(item)),
        };
        player.Loaded += static (sender, _) => ((AnimatedVisualPlayer)sender).SetProgress(0);
        player.Unloaded += static (sender, _) => ((AnimatedVisualPlayer)sender).Stop();
        hoverTarget.PointerEntered += (_, _) =>
        {
            // 星布谷地签到隐藏了播放器，此时只显示专属图片。
            if (player.Visibility == Visibility.Visible && !player.IsPlaying && EntranceAnimation.AnimationsEnabled())
            {
                _ = player.PlayAsync(fromProgress: 0, toProgress: 1, looped: false);
            }
        };
        hoverTarget.PointerExited += (_, _) =>
        {
            player.Stop();
            player.SetProgress(0);
        };
    }


}
