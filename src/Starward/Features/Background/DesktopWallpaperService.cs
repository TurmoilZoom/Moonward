using Microsoft.Extensions.Logging;
using Microsoft.Graphics.Canvas;
using Starward.Features.Codec;
using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Vanara.PInvoke;

namespace Starward.Features.Background;

/// <summary>
/// 把背景图库里的图片设为 Windows 桌面壁纸。
/// </summary>
internal static class DesktopWallpaperService
{

    private static readonly ILogger _logger = AppConfig.GetLogger<BackgroundService>();


    /// <summary>同一时刻只处理一次：设置成功后会清理其他壁纸文件，并发时会删掉对方刚生成的。</summary>
    private static readonly SemaphoreSlim _semaphore = new(1, 1);


    /// <summary>
    /// 设为全部显示器的桌面壁纸，填充方式沿用系统当前的设置。可在任意线程调用。
    /// </summary>
    /// <param name="file">图片完整路径，不支持视频。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <exception cref="COMException">图片无法解码，或系统拒绝更换壁纸（如被组策略禁止）。</exception>
    /// <exception cref="Win32Exception">系统拒绝更换壁纸。</exception>
    /// <exception cref="IOException">文件读写失败。</exception>
    public static async Task SetAsync(string file, CancellationToken cancellationToken = default)
    {
        await _semaphore.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await Task.Run(async () =>
            {
                string target = await CreateWallpaperFileAsync(file, cancellationToken).ConfigureAwait(false);
                Apply(target);
                _logger.LogInformation("Desktop wallpaper changed: {file}", target);
                DeleteOtherFiles(target);
            }, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _semaphore.Release();
        }
    }


    /// <summary>
    /// 生成给系统用的壁纸文件，放在数据目录的 <c>wallpaper</c> 下。
    /// 不直接用 <c>bg</c> 里的原图：官方背景是 webp，系统的壁纸不保证支持；原图也随时可能被删除或去重。
    /// </summary>
    /// <param name="file">图片完整路径。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>壁纸文件完整路径。</returns>
    private static async Task<string> CreateWallpaperFileAsync(string file, CancellationToken cancellationToken)
    {
        string folder = Path.GetFullPath(Path.Join(AppConfig.CacheFolder, "wallpaper"));
        Directory.CreateDirectory(folder);
        string name = Path.GetFileName(file);
        if (Path.GetExtension(file).ToLowerInvariant() is ".jpg" or ".jpeg" or ".png" or ".bmp")
        {
            string copy = Path.Combine(folder, name);
            File.Copy(file, copy, true);
            return copy;
        }
        string target = Path.Combine(folder, $"{name}.png");
        using ImageInfo info = await ImageLoader.LoadImageAsync(file, cancellationToken).ConfigureAwait(false);
        using CanvasRenderTarget bitmap = ImageThumbnail.RenderToSrgb(info, info.CanvasBitmap.SizeInPixels.Width, info.CanvasBitmap.SizeInPixels.Height);
        cancellationToken.ThrowIfCancellationRequested();
        using FileStream fs = File.Create(target);
        await bitmap.SaveAsync(fs.AsRandomAccessStream(), CanvasBitmapFileFormat.Png).AsTask(cancellationToken).ConfigureAwait(false);
        return target;
    }


    /// <summary>更换壁纸。</summary>
    /// <param name="file">壁纸文件完整路径。</param>
    private static void Apply(string file)
    {
        Shell32.IDesktopWallpaper wallpaper;
        try
        {
            wallpaper = (Shell32.IDesktopWallpaper)new Shell32.DesktopWallpaper();
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            // 这个 COM 对象由资源管理器进程提供，连不上时改用旧接口。
            // 只在连不上时才改用：旧接口不受「阻止更改桌面背景」策略约束，不能拿它绕过下面 SetWallpaper 的失败
            _logger.LogWarning(ex, "Cannot create DesktopWallpaper, use SystemParametersInfo instead.");
            if (!User32.SystemParametersInfo(User32.SPI.SPI_SETDESKWALLPAPER, 0, file, User32.SPIF.SPIF_UPDATEINIFILE | User32.SPIF.SPIF_SENDCHANGE))
            {
                throw new Win32Exception();
            }
            return;
        }
        try
        {
            wallpaper.SetWallpaper(null, file);
        }
        finally
        {
            Marshal.ReleaseComObject(wallpaper);
        }
    }


    /// <summary>删除以前生成的壁纸文件，只留正在使用的一份。</summary>
    /// <param name="current">正在使用的壁纸文件完整路径。</param>
    private static void DeleteOtherFiles(string current)
    {
        foreach (string file in Directory.GetFiles(Path.GetDirectoryName(current)!))
        {
            if (string.Equals(file, current, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            try
            {
                File.Delete(file);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _logger.LogWarning(ex, "Cannot delete old wallpaper '{file}'", file);
            }
        }
    }


}
