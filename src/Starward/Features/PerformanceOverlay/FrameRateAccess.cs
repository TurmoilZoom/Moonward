using Microsoft.Extensions.Logging;
using Starward.Features.Startup;
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Threading.Tasks;

namespace Starward.Features.PerformanceOverlay;

/// <summary>能不能读取帧率。</summary>
internal enum FrameRateAccessState
{
    /// <summary>没有权限，要先授权。</summary>
    NotGranted,
    /// <summary>已经授权，重新登录 Windows 后生效。</summary>
    SignOutRequired,
    /// <summary>可以读取。</summary>
    Granted,
}


/// <summary>
/// 读取帧率的权限。系统只让管理员和「Performance Log Users」组的成员使用事件跟踪，
/// 所以把当前账户加入这个组，以后不用管理员权限也能读取。
/// </summary>
internal static unsafe partial class FrameRateAccess
{

    private const uint NERR_Success = 0;

    /// <summary>已经是组的成员。</summary>
    private const uint ERROR_MEMBER_IN_ALIAS = 1378;

    private const int ERROR_CANCELLED = 0x000004C7;

    private const int MAX_PREFERRED_LENGTH = -1;

    private static readonly SecurityIdentifier Group = new("S-1-5-32-559");

    private static readonly Lazy<bool> _isGranted = new(CheckToken);


    /// <summary>本进程能不能读取帧率。组的成员身份在登录时确定，运行期间不会变。</summary>
    public static bool IsGranted => _isGranted.Value;


    /// <summary>组在本机的名称，随 Windows 的语言不同。</summary>
    public static string GroupName { get; } = GetGroupName();


    /// <summary>当前的授权状态。</summary>
    public static FrameRateAccessState GetState()
    {
        if (IsGranted)
        {
            return FrameRateAccessState.Granted;
        }
        using WindowsIdentity identity = WindowsIdentity.GetCurrent();
        return identity.User is SecurityIdentifier user && IsMember(user) ? FrameRateAccessState.SignOutRequired : FrameRateAccessState.NotGranted;
    }


    /// <summary>
    /// 弹出 UAC，把当前账户加入组。
    /// </summary>
    /// <returns>用户取消 UAC 时为 false。</returns>
    /// <exception cref="InvalidOperationException">没有加入成功。</exception>
    public static async Task<bool> RequestAsync()
    {
        using WindowsIdentity identity = WindowsIdentity.GetCurrent();
        SecurityIdentifier user = identity.User!;
        try
        {
            // UAC 里可能填的是别的管理员账户，所以要写明加入哪个账户
            using Process? process = Process.Start(new ProcessStartInfo
            {
                FileName = AppConfig.MoonwardExecutePath,
                Verb = "runas",
                UseShellExecute = true,
                Arguments = $"{StartupVerbs.FrameRateAccess} {user.Value} {AppConfig.GetDataFolderArgument()}",
            });
            if (process is not null)
            {
                await process.WaitForExitAsync();
            }
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == ERROR_CANCELLED)
        {
            return false;
        }
        if (!IsMember(user))
        {
            throw new InvalidOperationException($"The account was not added to {GroupName}.");
        }
        return true;
    }


    /// <summary>
    /// 把账户加入组，在提权的进程里调用。
    /// </summary>
    /// <param name="sid">账户的 SID。</param>
    /// <exception cref="ArgumentException">不是正确的 SID。</exception>
    /// <exception cref="Win32Exception">没有加入成功。</exception>
    public static void AddMember(string sid)
    {
        var user = new SecurityIdentifier(sid);
        byte[] bytes = new byte[user.BinaryLength];
        user.GetBinaryForm(bytes, 0);
        fixed (byte* pointer = bytes)
        {
            // LOCALGROUP_MEMBERS_INFO_0 只有一个 SID 指针
            nint member = (nint)pointer;
            uint error = NetLocalGroupAddMembers(null, GroupName, 0, &member, 1);
            if (error is not (NERR_Success or ERROR_MEMBER_IN_ALIAS))
            {
                throw new Win32Exception((int)error);
            }
        }
    }


    private static string GetGroupName()
    {
        try
        {
            return Group.Translate(typeof(NTAccount)).Value.Split('\\')[^1];
        }
        catch (IdentityNotMappedException)
        {
            // 精简过的系统可能没有这个组，这时授权会失败，但设置页要能打开
            return "Performance Log Users";
        }
    }


    private static bool CheckToken()
    {
        using WindowsIdentity identity = WindowsIdentity.GetCurrent();
        var principal = new WindowsPrincipal(identity);
        return principal.IsInRole(WindowsBuiltInRole.Administrator) || principal.IsInRole(Group);
    }


    private static bool IsMember(SecurityIdentifier user)
    {
        nint buffer = 0;
        try
        {
            uint error = NetLocalGroupGetMembers(null, GroupName, 0, out buffer, MAX_PREFERRED_LENGTH, out int count, out _, 0);
            if (error != NERR_Success)
            {
                AppConfig.GetLogger<FrameRateReader>().LogWarning("Failed to get members of {group}: {error}", GroupName, error);
                return false;
            }
            for (int i = 0; i < count; i++)
            {
                if (new SecurityIdentifier(((nint*)buffer)[i]) == user)
                {
                    return true;
                }
            }
            return false;
        }
        finally
        {
            if (buffer != 0)
            {
                NetApiBufferFree(buffer);
            }
        }
    }


    [LibraryImport("netapi32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint NetLocalGroupAddMembers(string? serverName, string groupName, uint level, nint* members, uint totalEntries);

    [LibraryImport("netapi32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint NetLocalGroupGetMembers(string? serverName, string groupName, uint level, out nint buffer, int preferredMaxLength, out int entriesRead, out int totalEntries, nint resumeHandle);

    [LibraryImport("netapi32.dll")]
    private static partial uint NetApiBufferFree(nint buffer);

}
