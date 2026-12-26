using Microsoft.Extensions.Logging;
using Starward.Features.PerformanceOverlay;
using System;
using System.Threading.Tasks;

namespace Starward.Features.Startup;

/// <summary>
/// 授权读取帧率：以管理员权限把指定账户加入系统的「Performance Log Users」组后退出，由设置页启动。
/// 对应命令行 <c>Moonward.exe framerate-access {sid}</c>。
/// </summary>
internal sealed class FrameRateAccessStartupHandler(ILogger<FrameRateAccessStartupHandler> logger) : IStartupHandler
{
    public bool CanHandle(StartupContext context) =>
        context.Args is [var verb, ..] && string.Equals(verb, StartupVerbs.FrameRateAccess, StringComparison.OrdinalIgnoreCase);

    public Task<StartupOutcome> HandleAsync(StartupContext context)
    {
        try
        {
            FrameRateAccess.AddMember(context.Args[1]);
            logger.LogInformation("Account added to {group}.", FrameRateAccess.GroupName);
        }
        catch (Exception ex)
        {
            // 启动它的进程会自己检查有没有加入成功
            logger.LogError(ex, "Add account to performance log users group");
        }
        return Task.FromResult(StartupOutcome.Exit);
    }
}
