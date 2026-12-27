using Microsoft.Extensions.Logging;
using Starward.Features.Database;
using Starward.Helpers;
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Starward.Features.CloudBackup;

/// <summary>
/// 云备份：把手动备份再传一份到用户自己的 WebDAV 服务（坚果云、Nextcloud、NAS 等），还原时可以列出并下载。
/// </summary>
/// <remarks>
/// 只传 <see cref="DatabaseBackupService"/> 做好的备份，里面没有登录凭证，所以上传前不再加密。
/// WebDAV 密码存在 Windows 凭据里，不进数据库，也就不会进备份。
/// </remarks>
internal sealed class CloudBackupService
{

#if DEBUG
    private const string VaultResource = "Moonward_CloudBackup_Debug";
#else
    private const string VaultResource = "Moonward_CloudBackup";
#endif

    /// <summary>凭据里的检索键，与用户的账号名无关。</summary>
    private const string PasswordKey = "WebDAV";

    /// <summary>默认的云端文件夹。坚果云等服务不允许把文件直接放在根目录。</summary>
    public const string DefaultFolder = "Moonward";


    private readonly ILogger<CloudBackupService> _logger;

    /// <summary>上传依次进行：连点两次备份时，第二次等第一次传完。</summary>
    private readonly SemaphoreSlim _uploadLock = new(1, 1);


    public CloudBackupService(ILogger<CloudBackupService> logger)
    {
        _logger = logger;
    }


    private static string TempFolder => Path.Combine(Path.GetTempPath(), "Moonward", "CloudBackup");


    /// <summary>本次运行中最近一次上传失败的原因，成功后清空。离开设置页再回来时仍能看到。</summary>
    public Exception? LastUploadError { get; private set; }



    #region 设置



    /// <summary>
    /// 是否已经设置好：有服务器地址，密码也还在。
    /// </summary>
    public static bool IsConfigured => TryGetConfig(out _);


    /// <summary>
    /// 读取当前设置。
    /// </summary>
    /// <param name="config">当前设置。</param>
    /// <returns>没有设置、或密码已被清除时返回 false。</returns>
    public static bool TryGetConfig([NotNullWhen(true)] out CloudBackupConfig? config)
    {
        config = null;
        if (!WebDavClient.TryParseServer(AppConfig.CloudBackupServer, out Uri server)
            || AppConfig.CloudBackupUserName is not { Length: > 0 } userName
            || WindowsPasswordVaultStore.TryGetPassword(VaultResource, PasswordKey) is not { Length: > 0 } password)
        {
            return false;
        }
        config = new CloudBackupConfig(server, AppConfig.CloudBackupFolder ?? "", userName, password);
        return true;
    }


    /// <summary>
    /// 确认能连上并能写入，不改动已保存的设置。云端文件夹不存在时会创建。
    /// </summary>
    /// <param name="config">要测试的设置。</param>
    /// <param name="cancellationToken">取消。</param>
    /// <exception cref="WebDavException">连不上、账号不对或没有写入权限。</exception>
    public static async Task TestAsync(CloudBackupConfig config, CancellationToken cancellationToken = default)
    {
        using WebDavClient client = CreateClient(config);
        await client.CheckWritableAsync(cancellationToken).ConfigureAwait(false);
    }


    /// <summary>
    /// 保存设置，不检查能否连上。写凭据较慢，在后台线程调用。
    /// </summary>
    /// <param name="config">新的设置。</param>
    public void Save(CloudBackupConfig config)
    {
        bool sameTarget = AppConfig.CloudBackupServer == config.Server.AbsoluteUri
            && AppConfig.CloudBackupUserName == config.UserName
            && AppConfig.CloudBackupFolder == config.Folder;
        // 写入 Windows 凭据一次要一到数秒，没变就不写
        if (WindowsPasswordVaultStore.TryGetPassword(VaultResource, PasswordKey) != config.Password)
        {
            WindowsPasswordVaultStore.Save(VaultResource, PasswordKey, config.Password);
        }
        AppConfig.CloudBackupServer = config.Server.AbsoluteUri;
        AppConfig.CloudBackupUserName = config.UserName;
        AppConfig.CloudBackupFolder = config.Folder;
        if (!sameTarget)
        {
            // 上传时间说的是原来那个位置
            AppConfig.CloudBackupLastUploadTime = null;
        }
        LastUploadError = null;
        _logger.LogInformation("Cloud backup configured: {host}", config.Server.Host);
    }


    /// <summary>
    /// 停用云备份：清除本机保存的地址、账号与密码。已经传上去的备份不动。改凭据较慢，在后台线程调用。
    /// </summary>
    public void TurnOff()
    {
        AppConfig.CloudBackupServer = null;
        AppConfig.CloudBackupUserName = null;
        AppConfig.CloudBackupFolder = null;
        AppConfig.CloudBackupLastUploadTime = null;
        RemoveCredentials();
        LastUploadError = null;
        _logger.LogInformation("Cloud backup turned off");
    }


    /// <summary>
    /// 删除 Windows 凭据里的 WebDAV 密码。
    /// </summary>
    public static void RemoveCredentials()
    {
        WindowsPasswordVaultStore.RemoveAll(VaultResource);
    }



    #endregion




    #region 上传与下载



    /// <summary>
    /// 上传一份本机的备份，并清理本机以前上传的、超出保留份数的备份。
    /// </summary>
    /// <param name="file">本机的备份文件。</param>
    /// <param name="time">备份时间，写进云端的文件名。</param>
    /// <param name="cancellationToken">取消。</param>
    /// <exception cref="WebDavException">没有设置好，或上传失败。</exception>
    public async Task UploadAsync(string file, DateTime time, CancellationToken cancellationToken = default)
    {
        await _uploadLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!TryGetConfig(out CloudBackupConfig? config))
            {
                throw new WebDavException(WebDavErrorKind.Unauthorized);
            }
            using WebDavClient client = CreateClient(config);
            await client.EnsureFolderAsync(cancellationToken).ConfigureAwait(false);
            string name = CloudBackupNaming.GetFileName(time, Environment.MachineName);
            long size;
            using (FileStream stream = File.OpenRead(file))
            {
                size = stream.Length;
                await client.UploadAsync(name, stream, cancellationToken).ConfigureAwait(false);
            }
            // 再列一次，确认传上去的是完整的
            List<WebDavFile> files = await client.ListAsync(cancellationToken).ConfigureAwait(false) ?? [];
            WebDavFile? uploaded = files.FirstOrDefault(x => x.Name == name);
            if (uploaded is null || (uploaded.Size is long uploadedSize && uploadedSize != size))
            {
                throw new WebDavException(WebDavErrorKind.Failed, $"{name}: {uploaded?.Size?.ToString() ?? "-"} / {size}");
            }
            await PruneAsync(client, files, cancellationToken).ConfigureAwait(false);

            AppConfig.CloudBackupLastUploadTime = DateTimeOffset.Now;
            LastUploadError = null;
            _logger.LogInformation("Uploaded backup {name} ({size} bytes)", name, size);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Upload backup to cloud");
            LastUploadError = ex;
            throw;
        }
        finally
        {
            _uploadLock.Release();
        }
    }


    /// <summary>
    /// 是否正在上传。
    /// </summary>
    public bool IsUploading => _uploadLock.CurrentCount == 0;


    /// <summary>
    /// 等正在进行的上传结束，不论成功还是失败。退出程序会中断上传，重启前调用。
    /// </summary>
    /// <param name="cancellationToken">不再等待，不影响上传。</param>
    public async Task WaitForUploadAsync(CancellationToken cancellationToken = default)
    {
        await _uploadLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        _uploadLock.Release();
    }


    /// <summary>
    /// 清理本机以前上传的旧备份。失败不影响这次上传，下次再清。
    /// </summary>
    private async Task PruneAsync(WebDavClient client, List<WebDavFile> files, CancellationToken cancellationToken)
    {
        foreach (string name in CloudBackupNaming.GetFilesToPrune(files, Environment.MachineName))
        {
            try
            {
                await client.DeleteAsync(name, cancellationToken).ConfigureAwait(false);
            }
            catch (WebDavException ex)
            {
                _logger.LogWarning(ex, "Delete old cloud backup {name}", name);
                return;
            }
        }
    }


    /// <summary>
    /// 列出云端的备份，新的在前。
    /// </summary>
    /// <param name="cancellationToken">取消。</param>
    /// <returns>云端备份；没有设置云备份或文件夹还没建时为空。</returns>
    /// <exception cref="WebDavException">读取失败。</exception>
    public async Task<List<CloudBackupFile>> ListAsync(CancellationToken cancellationToken = default)
    {
        if (!TryGetConfig(out CloudBackupConfig? config))
        {
            return [];
        }
        using WebDavClient client = CreateClient(config);
        List<WebDavFile> files = await client.ListAsync(cancellationToken).ConfigureAwait(false) ?? [];
        return files.Select(x => CloudBackupNaming.TryParse(x, out CloudBackupFile backup) ? backup : null)
                    .OfType<CloudBackupFile>()
                    .OrderByDescending(x => x.Time)
                    .ToList();
    }


    /// <summary>
    /// 把云端的备份下载到临时目录。
    /// </summary>
    /// <param name="file">云端备份。</param>
    /// <param name="cancellationToken">取消。</param>
    /// <returns>下载好的文件，用完调用 <see cref="DeleteTempFile"/>。</returns>
    /// <exception cref="WebDavException">下载失败。</exception>
    public async Task<string> DownloadAsync(CloudBackupFile file, CancellationToken cancellationToken = default)
    {
        if (!TryGetConfig(out CloudBackupConfig? config))
        {
            throw new WebDavException(WebDavErrorKind.Unauthorized);
        }
        // 扩展名决定按压缩包还是数据库文件处理，要保留
        string target = CreateTempFilePath(Path.GetExtension(file.Name));
        try
        {
            using WebDavClient client = CreateClient(config);
            using FileStream stream = File.Create(target);
            await client.DownloadAsync(file.Name, stream, cancellationToken).ConfigureAwait(false);
            return target;
        }
        catch
        {
            DeleteTempFile(target);
            throw;
        }
    }


    private static WebDavClient CreateClient(CloudBackupConfig config)
    {
        return new WebDavClient(config.Server, config.Folder, config.UserName, config.Password, $"Moonward/{AppConfig.AppVersion}");
    }


    private static string CreateTempFilePath(string extension)
    {
        Directory.CreateDirectory(TempFolder);
        return Path.Combine(TempFolder, $"{Guid.CreateVersion7():N}{extension}");
    }


    /// <summary>
    /// 删除临时文件，失败时忽略。
    /// </summary>
    /// <param name="file">文件路径。</param>
    public static void DeleteTempFile(string? file)
    {
        if (string.IsNullOrEmpty(file))
        {
            return;
        }
        try
        {
            File.Delete(file);
        }
        catch { }
    }



    #endregion



    /// <summary>
    /// 失败原因的说明文字。
    /// </summary>
    /// <param name="ex">异常。</param>
    /// <returns>给用户看的说明。</returns>
    public static string GetErrorMessage(Exception ex)
    {
        return ex is not WebDavException dav ? ex.Message : dav.Kind switch
        {
            WebDavErrorKind.Unauthorized => Lang.CloudBackup_Error_Unauthorized,
            WebDavErrorKind.Forbidden => Lang.CloudBackup_Error_Forbidden,
            WebDavErrorKind.NotFound => Lang.CloudBackup_Error_NotFound,
            WebDavErrorKind.TooManyRequests => Lang.CloudBackup_Error_TooManyRequests,
            WebDavErrorKind.StorageFull => Lang.CloudBackup_Error_StorageFull,
            WebDavErrorKind.NotWebDav => Lang.CloudBackup_Error_NotWebDav,
            WebDavErrorKind.Redirected => string.Format(Lang.CloudBackup_Error_Redirected, dav.Message),
            WebDavErrorKind.SecureConnection => Lang.CloudBackup_Error_SecureConnection,
            WebDavErrorKind.ConnectFailed => Lang.CloudBackup_Error_ConnectFailed,
            WebDavErrorKind.Timeout => Lang.CloudBackup_Error_Timeout,
            _ => string.Format(Lang.CloudBackup_Error_Failed, dav.Message),
        };
    }

}



/// <summary>
/// 云备份的设置。
/// </summary>
/// <param name="Server">WebDAV 服务器地址。</param>
/// <param name="Folder">服务器上的文件夹。</param>
/// <param name="UserName">账号。</param>
/// <param name="Password">密码或应用密码。</param>
internal sealed record CloudBackupConfig(Uri Server, string Folder, string UserName, string Password)
{
    /// <summary>默认的 ToString 会带出密码，避免误写进日志。</summary>
    public override string ToString() => Server.Host;
}
