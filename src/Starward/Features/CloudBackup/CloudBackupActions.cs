using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Starward.Core;
using Starward.Features.Database;
using Starward.Features.Gacha;
using Starward.Features.Setting;
using Starward.Helpers;
using System;
using System.Threading.Tasks;

namespace Starward.Features.CloudBackup;

/// <summary>
/// 抽卡页「更新 → WebDAV」菜单里的上传与下载。还没设置云备份时都先打开设置。
/// </summary>
internal static class CloudBackupActions
{

    /// <summary>结果提示保留的时间，内容比一般提示长。</summary>
    private const int ResultDuration = 8000;


    /// <summary>
    /// 确认云备份已经设置好，没有时打开设置对话框。
    /// </summary>
    /// <param name="xamlRoot">打开设置对话框用。</param>
    /// <returns>已经设置好为 true；用户没设置就关掉了对话框为 false。</returns>
    private static async Task<bool> EnsureConfiguredAsync(XamlRoot xamlRoot)
    {
        if (await Task.Run(() => CloudBackupService.IsConfigured))
        {
            return true;
        }
        await new CloudBackupDialog { XamlRoot = xamlRoot }.ShowAsync();
        return await Task.Run(() => CloudBackupService.IsConfigured);
    }


    /// <summary>
    /// 做一份手动备份并上传，进度和结果显示在主窗口的提示条里。
    /// </summary>
    /// <param name="xamlRoot">打开设置对话框用。</param>
    public static async Task UploadAsync(XamlRoot xamlRoot)
    {
        InfoBar? infoBar = null;
        try
        {
            if (!await EnsureConfiguredAsync(xamlRoot))
            {
                return;
            }
            infoBar = new InfoBar
            {
                Severity = InfoBarSeverity.Informational,
                Background = Application.Current.Resources["CustomAcrylicBrush"] as Brush,
                Message = Lang.CloudBackup_Uploading,
            };
            InAppToast.MainWindow?.Show(infoBar);
            // 数据没变化时沿用上次的备份文件，照样上传
            ManualBackupResult backup = await Task.Run(DatabaseBackupService.BackupManually);
            await AppConfig.GetService<CloudBackupService>().UploadAsync(backup.File, backup.Time);
            infoBar.Severity = InfoBarSeverity.Success;
            infoBar.Title = Lang.CloudBackup_Uploaded;
            infoBar.Message = string.Format(Lang.CloudBackup_UploadedTip, Lang.SettingPage_FileManagement);
        }
        catch (Exception ex)
        {
            AppConfig.GetLogger<CloudBackupService>().LogError(ex, "Backup and upload");
            if (infoBar is null)
            {
                InAppToast.MainWindow?.Error(ex);
                return;
            }
            infoBar.Severity = InfoBarSeverity.Error;
            infoBar.Message = string.Format(Lang.CloudBackup_UploadFailed, CloudBackupService.GetErrorMessage(ex));
        }
        InAppToast.DismissAfter(infoBar, ResultDuration);
    }


    /// <summary>
    /// 打开还原对话框，只列云端的备份，由用户选一份并决定覆盖还是合并。覆盖还原会在对话框里直接重启。
    /// </summary>
    /// <param name="xamlRoot">打开对话框用。</param>
    /// <returns>做过合并还原为 true，调用方要重新读取页面上的记录。</returns>
    public static async Task<bool> DownloadAsync(XamlRoot xamlRoot)
    {
        try
        {
            if (!await EnsureConfiguredAsync(xamlRoot))
            {
                return false;
            }
            // 默认选合并：从「下载」点进来的人多半是想补回记录，覆盖会换掉全部数据
            var dialog = new RestoreBackupDialog { XamlRoot = xamlRoot, CloudOnly = true, ModeIndex = 1 };
            await dialog.ShowAsync();
            if (dialog.Merged)
            {
                _ = ApplyGachaItemNamesAsync();
            }
            return dialog.Merged;
        }
        catch (Exception ex)
        {
            AppConfig.GetLogger<CloudBackupService>().LogError(ex, "Restore from cloud backup");
            InAppToast.MainWindow?.Error(ex);
            return false;
        }
    }


    /// <summary>
    /// 备份可能来自用其他语言的电脑，把补回的抽卡记录的物品名称换成当前语言，完成后抽卡页会自己刷新。
    /// </summary>
    private static async Task ApplyGachaItemNamesAsync()
    {
        var service = AppConfig.GetService<GachaItemNameService>();
        foreach (string game in new[] { GameBiz.hk4e, GameBiz.hkrpg, GameBiz.nap })
        {
            await service.ApplyForGameAsync(new GameBiz(game));
        }
    }

}
