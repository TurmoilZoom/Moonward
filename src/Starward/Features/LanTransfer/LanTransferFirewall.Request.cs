using Starward.Features.Startup;
using System.ComponentModel;
using System.Diagnostics;
using System.Threading.Tasks;

namespace Starward.Features.LanTransfer;

internal static partial class LanTransferFirewall
{

    private const int ERROR_CANCELLED = 1223;


    /// <summary>
    /// 弹出 UAC，允许其他电脑连接本机。有没有成功要再检查一次才知道。
    /// </summary>
    /// <returns>用户取消 UAC 时为 <see langword="false"/>。</returns>
    public static async Task<bool> RequestAsync()
    {
        try
        {
            using Process? process = Process.Start(new ProcessStartInfo
            {
                FileName = AppConfig.MoonwardExecutePath,
                Verb = "runas",
                UseShellExecute = true,
                Arguments = $"{StartupVerbs.FirewallAccess} {AppConfig.GetDataFolderArgument()}",
            });
            if (process is not null)
            {
                await process.WaitForExitAsync();
            }
            return true;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == ERROR_CANCELLED)
        {
            return false;
        }
    }

}
