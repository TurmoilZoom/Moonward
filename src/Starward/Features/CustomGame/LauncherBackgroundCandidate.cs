using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml.Media.Imaging;
using Starward.Core;
using Starward.Features.Codec;
using System;
using System.IO;
using System.Threading.Tasks;

namespace Starward.Features.CustomGame;

/// <summary>
/// 其他游戏启动器缓存里的一张候选封面（静态图或动态视频）。
/// </summary>
public partial class LauncherBackgroundCandidate : ObservableObject
{


    /// <summary>可直接使用的文件完整路径（已转成带正确扩展名的副本，图片能解码、视频能播放）。</summary>
    public string FilePath { get; set; } = "";


    /// <summary>原始缓存文件路径，用于去重与来源说明。</summary>
    public string SourcePath { get; set; } = "";


    /// <summary>所在启动器名称，如「蓝色星原：旅谣」「鸣潮」。</summary>
    public string LauncherName { get; set; } = "";


    /// <summary>文件最后写入时间，用于排序。</summary>
    public DateTime LastWriteTime { get; set; }


    /// <summary>文件大小（字节）。</summary>
    public long Length { get; set; }


    /// <summary>是否为动态封面（视频）。</summary>
    public bool IsVideo { get; set; }


    public string FileName => Path.GetFileName(SourcePath);


    /// <summary>
    /// 列表里显示用的 ImageSource。
    /// <para>
    /// 直接给 <see cref="BitmapImage"/> 的绝对路径，不用 <c>file:///</c>：数据目录与启动器缓存路径常含中文，
    /// <c>AbsoluteUri</c> 会把它们转义成 <c>%E8%BE%93…</c>，WinUI 解析后解不出图，格子显示空白。
    /// </para>
    /// </summary>
    public Microsoft.UI.Xaml.Media.ImageSource? PreviewImage
    {
        get
        {
            string? file = IsVideo ? VideoThumbnailFile : FilePath;
            if (string.IsNullOrWhiteSpace(file) || !File.Exists(file))
            {
                return null;
            }
            try
            {
                return new BitmapImage(new Uri(file));
            }
            catch
            {
                return null;
            }
        }
    }


    /// <summary>
    /// 动态封面的首帧缩略图文件（扫描完成后由对话框异步生成）。视频本身不能当图片显示。
    /// </summary>
    public string? VideoThumbnailFile
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                OnPropertyChanged(nameof(PreviewImage));
            }
        }
    }


    /// <summary>动态封面角标。</summary>
    public bool ShowVideoBadge => IsVideo;


    /// <summary>
    /// 生成动态封面的首帧缩略图。失败时保持为空，列表里显示占位块。
    /// </summary>
    /// <returns>表示异步操作的任务。</returns>
    public async Task LoadThumbnailAsync()
    {
        if (!IsVideo || VideoThumbnailFile is not null)
        {
            return;
        }
        try
        {
            await ImageThumbnail.GetVideoThumbnailAsync(FilePath);
            string thumb = ImageThumbnail.GetVideoThumbnailCachePath(FilePath);
            if (File.Exists(thumb))
            {
                VideoThumbnailFile = thumb;
            }
        }
        catch
        {
            // 解不出首帧的视频只是没有缩略图，不影响选中后作为背景播放
        }
    }


}
