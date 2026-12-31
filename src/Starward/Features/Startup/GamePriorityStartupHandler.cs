using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Starward.Features.GameLauncher;
using System;
using System.ComponentModel;
using System.Threading.Tasks;

namespace Starward.Features.Startup;

/// <summary>
/// 提高游戏优先级：启动游戏（或等待已启动的游戏），窗口出现后把优先级设为「高于正常」再退出，由启动游戏的流程拉起。
/// 对应命令行 <c>Moonward.exe game-priority --game {path} [--file {path} --arguments {arguments}]</c>。
/// </summary>
internal sealed class GamePriorityStartupHandler(ILogger<GamePriorityStartupHandler> logger) : IStartupHandler
{
    public bool CanHandle(StartupContext context) =>
        context.Args is [var verb, ..] && string.Equals(verb, StartupVerbs.GamePriority, StringComparison.OrdinalIgnoreCase);

    public async Task<StartupOutcome> HandleAsync(StartupContext context)
    {
        try
        {
            string? game = context.Configuration.GetValue<string>(GamePriorityBooster.GameArgument.TrimStart('-'));
            if (!string.IsNullOrWhiteSpace(game))
            {
                string? file = context.Configuration.GetValue<string>(GamePriorityBooster.FileArgument.TrimStart('-'));
                string? arguments = context.Configuration.GetValue<string>(GamePriorityBooster.ArgumentsArgument.TrimStart('-'));
                if (!string.IsNullOrWhiteSpace(file) && !TryLaunchGame(context, game, file, arguments))
                {
                    return StartupOutcome.Exit;
                }
                await GamePriorityBooster.RunAsync(game, logger);
            }
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Raise game priority");
        }
        return StartupOutcome.Exit;
    }


    /// <summary>
    /// 启动游戏。失败时把错误码作为本进程的退出码，由启动本进程的一方提示用户。
    /// </summary>
    /// <param name="context">本次启动的命令行上下文。</param>
    /// <param name="game">游戏 exe 的完整路径。</param>
    /// <param name="file">要启动的程序。</param>
    /// <param name="arguments">传给该程序的命令行参数。</param>
    /// <returns>是否启动成功。</returns>
    private bool TryLaunchGame(StartupContext context, string game, string file, string? arguments)
    {
        try
        {
            GamePriorityBooster.LaunchGame(game, file, arguments);
            return true;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Start game: {path}", game);
            context.ExitCode = ex is Win32Exception { NativeErrorCode: not 0 } win32 ? win32.NativeErrorCode : ex.HResult;
            return false;
        }
    }
}
