using Starward.Core;
using System;

namespace Starward.Features.GameSelector;

/// <summary>
/// 让游戏选择器切到指定游戏（点击系统通知打开主窗口时）。
/// </summary>
/// <param name="gameBiz">要切到的游戏区服，通常是战绩角色的区服（B 服角色也记为国服）。</param>
internal sealed class SelectGameBizMessage(GameBiz gameBiz)
{

    /// <summary>要切到的游戏区服。</summary>
    public GameBiz GameBiz { get; } = gameBiz;


    /// <summary>
    /// 决定实际要选中的区服：战绩角色没有 B 服之分，当前已选的是同一游戏的 B 服、而目标是国服时保持不变，
    /// 免得玩 B 服的用户点了通知被切到国服。
    /// </summary>
    /// <param name="current">当前选中的区服。</param>
    /// <param name="target">通知对应的区服。</param>
    /// <returns>应选中的区服。</returns>
    public static GameBiz ResolveTarget(GameBiz current, GameBiz target)
    {
        if (current.Game == target.Game && current.Server == "bilibili" && target.Server == "cn")
        {
            return current;
        }
        return target;
    }


    /// <summary>
    /// 决定从通知启动游戏的区服。在 <see cref="ResolveTarget"/> 的基础上，国服启动不了但 B 服可以时启动 B 服：
    /// 战绩角色不分两者，按国服启动只会提示找不到游戏。
    /// </summary>
    /// <param name="current">当前选中的区服。</param>
    /// <param name="target">通知对应的区服。</param>
    /// <param name="canLaunch">判断某个区服能否启动（已安装，或设置了自定义启动程序）。</param>
    /// <returns>应启动的区服。</returns>
    public static GameBiz ResolveLaunchTarget(GameBiz current, GameBiz target, Func<GameBiz, bool> canLaunch)
    {
        GameBiz resolved = ResolveTarget(current, target);
        GameBiz bilibili = $"{resolved.Game}_bilibili";
        return resolved.Server == "cn" && !canLaunch(resolved) && canLaunch(bilibili) ? bilibili : resolved;
    }

}
