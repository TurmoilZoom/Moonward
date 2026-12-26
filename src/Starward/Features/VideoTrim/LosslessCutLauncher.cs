using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Win32;
using Starward.Helpers;
using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using Windows.System;

namespace Starward.Features.VideoTrim;

/// <summary>
/// 用 LosslessCut（免费的开源剪辑软件）打开视频。
/// <para/>
/// 它的 Windows 版是解压即用的压缩包，没有安装程序，所以由用户自己下载并选一次程序位置。
/// </summary>
internal static class LosslessCutLauncher
{

    private const string DownloadUrl = "https://github.com/mifi/lossless-cut/releases/latest";

    private const string ProgramName = "LosslessCut";


    /// <summary>打开视频。还不知道程序在哪时，先请用户下载或选择。</summary>
    /// <param name="filePath">视频文件。</param>
    /// <param name="xamlRoot">对话框所在的窗口。</param>
    /// <returns>是否已启动；用户取消、去下载时为 false。</returns>
    /// <exception cref="System.ComponentModel.Win32Exception">程序启动失败。</exception>
    public static async Task<bool> OpenAsync(string filePath, XamlRoot xamlRoot)
    {
        string? program = FindProgram() ?? await AskForProgramAsync(xamlRoot);
        if (program is null)
        {
            return false;
        }
        using Process? process = Process.Start(new ProcessStartInfo
        {
            FileName = program,
            ArgumentList = { filePath },
            WorkingDirectory = Path.GetDirectoryName(program),
            UseShellExecute = true,
        });
        return true;
    }


    /// <summary>上次选过的位置；没有时用系统记住的位置（用「打开方式」选过它就会有）。</summary>
    private static string? FindProgram()
    {
        string? path = AppConfig.LosslessCutPath;
        if (File.Exists(path))
        {
            return path;
        }
        using RegistryKey? key = Registry.ClassesRoot.OpenSubKey($@"Applications\{ProgramName}.exe\shell\open\command");
        // 形如 "D:\LosslessCut\LosslessCut.exe" "%1"
        path = (key?.GetValue(null) as string)?.Split('"', StringSplitOptions.RemoveEmptyEntries) is [string program, ..] ? program : null;
        return IsLosslessCut(path) && File.Exists(path) ? path : null;
    }


    private static async Task<string?> AskForProgramAsync(XamlRoot xamlRoot)
    {
        var dialog = new ContentDialog
        {
            Title = Lang.LosslessCut_NotFound,
            Content = new TextBlock
            {
                Text = Lang.LosslessCut_NotFoundDescription,
                TextWrapping = TextWrapping.Wrap,
            },
            PrimaryButtonText = Lang.LosslessCut_SelectProgram,
            SecondaryButtonText = Lang.LosslessCut_OpenDownloadPage,
            CloseButtonText = Lang.Common_Cancel,
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = xamlRoot,
        };
        ContentDialogResult result = await dialog.ShowAsync();
        if (result is ContentDialogResult.Secondary)
        {
            await Launcher.LaunchUriAsync(new Uri(DownloadUrl));
            return null;
        }
        if (result is not ContentDialogResult.Primary || await FileDialogHelper.PickSingleFileAsync(xamlRoot, (ProgramName, ".exe")) is not string path)
        {
            return null;
        }
        if (!IsLosslessCut(path))
        {
            // 选错了也记下来的话，之后每次都会打开错的程序，又没有地方改
            InAppToast.MainWindow?.Warning(Lang.LosslessCut_WrongProgram, path);
            return null;
        }
        AppConfig.LosslessCutPath = path;
        return path;
    }


    private static bool IsLosslessCut(string? path)
    {
        return Path.GetFileName(path)?.StartsWith(ProgramName, StringComparison.OrdinalIgnoreCase) is true;
    }

}
