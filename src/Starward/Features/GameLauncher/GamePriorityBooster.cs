using Microsoft.Extensions.Logging;
using Starward.Features.Startup;
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;

namespace Starward.Features.GameLauncher;

/// <summary>
/// 把游戏的进程优先级提高到「高于正常」，后台程序占满 CPU 时游戏仍能优先运行。
/// <para>
/// 做法与 Collapse Launcher 相同：等游戏窗口出现，再等 20 秒，只设置一次。
/// 不能在启动时就指定优先级：2026-12-31 实测绝区零启动约 47 秒后会变回「正常」；
/// 2027-01-01 实测窗口出现 20 秒后再设置，之后一直保持。
/// </para>
/// <para>
/// 游戏以管理员权限运行，普通权限的进程改不了它的优先级，所以由单独的提权进程来做，
/// 对应命令行见 <see cref="StartupVerbs.GamePriority"/>。
/// </para>
/// </summary>
internal static class GamePriorityBooster
{

    /// <summary>游戏 exe 的完整路径。</summary>
    public const string GameArgument = "--game";

    /// <summary>要启动的程序：游戏本身，或用 CMD 启动时的 cmd.exe；没有这一项时只等待已经启动的游戏。</summary>
    public const string FileArgument = "--file";

    /// <summary>传给 <see cref="FileArgument"/> 的命令行参数。</summary>
    public const string ArgumentsArgument = "--arguments";


    /// <summary>「高于正常」对应的基本优先级。</summary>
    private const int AboveNormalBasePriority = 10;

    /// <summary>设置失败后最多再试几次。</summary>
    private const int MaxRetryCount = 5;

    /// <summary>窗口出现后等多久再设置。</summary>
    private static readonly TimeSpan BoostDelay = TimeSpan.FromSeconds(20);

    private static readonly TimeSpan RetryInterval = TimeSpan.FromSeconds(10);

    /// <summary>连续这么久找不到游戏进程就放弃。</summary>
    private static readonly TimeSpan ProcessTimeout = TimeSpan.FromMinutes(1);

    /// <summary>游戏进程在、但一直没有窗口时最多等多久。</summary>
    private static readonly TimeSpan WindowTimeout = TimeSpan.FromMinutes(10);


    /// <summary>
    /// 弹出 UAC，由提权的进程启动游戏，之后也由它提高优先级，这样只需确认一次。
    /// </summary>
    /// <param name="gamePath">游戏 exe 的完整路径。</param>
    /// <param name="file">要启动的程序：游戏本身，或用 CMD 启动时的 cmd.exe。</param>
    /// <param name="arguments">传给该程序的命令行参数。</param>
    /// <returns>提权的进程，设置完优先级后自行退出；游戏没能启动时立即退出，退出码为错误码。</returns>
    /// <exception cref="Win32Exception">用户取消了 UAC，或进程启动失败。</exception>
    public static Process? StartGame(string gamePath, string file, string? arguments)
    {
        ProcessStartInfo info = CreateStartInfo(gamePath);
        info.UseShellExecute = true;
        info.Verb = "runas";
        info.ArgumentList.Add(FileArgument);
        info.ArgumentList.Add(file);
        if (!string.IsNullOrWhiteSpace(arguments))
        {
            info.ArgumentList.Add(ArgumentsArgument);
            info.ArgumentList.Add(arguments);
        }
        return Process.Start(info);
    }


    /// <summary>
    /// 为已经启动的游戏提高优先级，不提权。用于自定义游戏：它们不一定要管理员权限，由提权的进程启动会让它们也变成管理员权限。
    /// </summary>
    /// <param name="gamePath">游戏 exe 的完整路径。</param>
    /// <exception cref="Win32Exception">进程启动失败。</exception>
    public static void Attach(string gamePath)
    {
        ProcessStartInfo info = CreateStartInfo(gamePath);
        info.CreateNoWindow = true;
        using Process? process = Process.Start(info);
    }


    private static ProcessStartInfo CreateStartInfo(string gamePath)
    {
        var info = new ProcessStartInfo { FileName = AppConfig.MoonwardExecutePath };
        info.ArgumentList.Add(StartupVerbs.GamePriority);
        if (!string.IsNullOrWhiteSpace(AppConfig.UserDataFolder))
        {
            info.ArgumentList.Add("--data-folder");
            info.ArgumentList.Add(AppConfig.UserDataFolder);
        }
        info.ArgumentList.Add(GameArgument);
        info.ArgumentList.Add(gamePath);
        return info;
    }


    /// <summary>
    /// 启动游戏。在 <see cref="StartGame"/> 拉起的提权进程里调用。
    /// </summary>
    /// <param name="gamePath">游戏 exe 的完整路径。</param>
    /// <param name="file">要启动的程序：游戏本身，或用 CMD 启动时的 cmd.exe。</param>
    /// <param name="arguments">传给该程序的命令行参数。</param>
    /// <exception cref="Win32Exception">启动失败。</exception>
    public static void LaunchGame(string gamePath, string file, string? arguments)
    {
        using Process? started = Process.Start(new ProcessStartInfo
        {
            FileName = file,
            Arguments = arguments,
            UseShellExecute = true,
            WorkingDirectory = Path.GetDirectoryName(gamePath),
        });
    }


    /// <summary>
    /// 等游戏窗口出现后提高优先级。在 <see cref="StartGame"/> / <see cref="Attach"/> 拉起的进程里调用。
    /// </summary>
    /// <param name="gamePath">游戏 exe 的完整路径。</param>
    /// <param name="logger">日志。</param>
    /// <exception cref="Win32Exception">重试后仍无法设置优先级。</exception>
    public static async Task RunAsync(string gamePath, ILogger logger)
    {
        if (await WaitForGameWindowAsync(gamePath) is not int pid)
        {
            logger.LogWarning("Game window not found, priority is not changed: {path}", gamePath);
            return;
        }
        logger.LogInformation("Game window found ({pid}), raise priority in {delay} s", pid, BoostDelay.TotalSeconds);
        await Task.Delay(BoostDelay);
        for (int i = 0; ; i++)
        {
            try
            {
                using Process process = Process.GetProcessById(pid);
                if (process.BasePriority > AboveNormalBasePriority)
                {
                    // 用户自己用别的办法设得更高，不往下调
                    logger.LogInformation("Game priority is already higher ({pid}, {priority})", pid, process.BasePriority);
                    return;
                }
                process.PriorityClass = ProcessPriorityClass.AboveNormal;
                logger.LogInformation("Game priority raised ({pid})", pid);
                return;
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
            {
                logger.LogInformation("Game exited before its priority was raised ({pid})", pid);
                return;
            }
            catch (Win32Exception ex) when (i < MaxRetryCount)
            {
                logger.LogWarning("Raise game priority ({pid}): {message}", pid, ex.Message);
                await Task.Delay(RetryInterval);
            }
        }
    }


    /// <summary>
    /// 等游戏窗口出现。
    /// </summary>
    /// <param name="gamePath">游戏 exe 的完整路径。</param>
    /// <returns>游戏进程的 PID；没等到时返回 <see langword="null"/>。</returns>
    private static async Task<int?> WaitForGameWindowAsync(string gamePath)
    {
        var sw = Stopwatch.StartNew();
        TimeSpan lastSeen = TimeSpan.Zero;
        while (sw.Elapsed < WindowTimeout && sw.Elapsed - lastSeen < ProcessTimeout)
        {
            // 启动前已确认没有同名进程在运行，按名字找即可
            foreach (Process process in GameLauncherService.GetGameProcessesByExeName(gamePath))
            {
                using (process)
                {
                    lastSeen = sw.Elapsed;
                    if (process.MainWindowHandle != 0)
                    {
                        return process.Id;
                    }
                }
            }
            await Task.Delay(500);
        }
        return null;
    }

}
