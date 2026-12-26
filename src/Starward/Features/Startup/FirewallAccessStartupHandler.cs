using Microsoft.Extensions.Logging;
using Starward.Features.LanTransfer;
using System;
using System.Threading.Tasks;

namespace Starward.Features.Startup;

/// <summary>
/// 允许局域网里的电脑连接本程序：以管理员权限添加防火墙规则后退出，由局域网传输的发送页启动。
/// 对应命令行 <c>Moonward.exe firewall-access</c>。
/// </summary>
internal sealed class FirewallAccessStartupHandler(ILogger<FirewallAccessStartupHandler> logger) : IStartupHandler
{
    public bool CanHandle(StartupContext context) =>
        context.Args is [var verb, ..] && string.Equals(verb, StartupVerbs.FirewallAccess, StringComparison.OrdinalIgnoreCase);

    public async Task<StartupOutcome> HandleAsync(StartupContext context)
    {
        try
        {
            await Task.Run(LanTransferFirewall.Allow);
            logger.LogInformation("Firewall rule {name} added.", LanTransferFirewall.RuleName);
        }
        catch (Exception ex)
        {
            // 启动它的进程会自己再检查一次
            logger.LogError(ex, "Add firewall rule");
        }
        return StartupOutcome.Exit;
    }
}
