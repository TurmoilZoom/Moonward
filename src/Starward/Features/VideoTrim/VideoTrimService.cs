using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Starward.Features.VideoTrim;

/// <summary>视频剪辑的文件读写。</summary>
internal static class VideoTrimService
{

    private const int BufferSize = 1 << 16;


    /// <summary>读取视频的结构。</summary>
    /// <param name="filePath">MP4 文件。</param>
    /// <param name="cancellationToken">取消。</param>
    /// <exception cref="InvalidDataException">不是 MP4，或者内容不完整。</exception>
    /// <exception cref="NotSupportedException">是有效的 MP4，但用到了不支持的结构。</exception>
    public static Task<Mp4File> OpenAsync(string filePath, CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            using FileStream stream = OpenRead(filePath);
            return Mp4File.Read(stream, cancellationToken);
        }, cancellationToken);
    }


    /// <summary>
    /// 截取一段并保存。先写到同一文件夹的临时文件，检查无误后再改名，中途失败不会损坏已有的文件。
    /// </summary>
    /// <param name="sourcePath">原视频。</param>
    /// <param name="file">原视频的结构。</param>
    /// <param name="start">起点，会提前到关键帧。</param>
    /// <param name="end">终点。</param>
    /// <param name="targetPath">保存位置，已存在时覆盖；可以就是原视频。</param>
    /// <param name="beforeReplace">即将覆盖原视频时在调用方的线程上执行，用来释放对它的占用。</param>
    /// <param name="progress">进度，0 到 1。</param>
    /// <param name="cancellationToken">取消。改名开始后不再响应。</param>
    /// <exception cref="IOException">读写失败、空间不足或目标被占用。</exception>
    /// <exception cref="InvalidDataException">写出的文件检查不通过。</exception>
    public static async Task SaveAsync(string sourcePath, Mp4File file, TimeSpan start, TimeSpan end, string targetPath, Action? beforeReplace = null, IProgress<double>? progress = null, CancellationToken cancellationToken = default)
    {
        bool overwriteSource = IsSamePath(sourcePath, targetPath);
        string tempPath = $"{targetPath}.{Guid.NewGuid():N}.tmp";
        try
        {
            await Task.Run(() =>
            {
                TimeSpan duration;
                using (FileStream input = OpenRead(sourcePath))
                using (var output = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, BufferSize))
                {
                    duration = Mp4Trimmer.Write(input, file, start, end, output, progress, cancellationToken);
                    // 覆盖原视频前必须确保已经落盘，否则断电会两头都丢
                    output.Flush(overwriteSource);
                }
                using (FileStream result = OpenRead(tempPath))
                {
                    TimeSpan actual = Mp4File.Read(result, cancellationToken).Duration;
                    if ((actual - duration).Duration() > TimeSpan.FromMilliseconds(100))
                    {
                        throw new InvalidDataException($"Unexpected duration of the trimmed video: {actual}, expected {duration}.");
                    }
                }
                if (overwriteSource)
                {
                    // 截图页按创建时间排列文件名里没有时间的录像，覆盖后位置不变
                    File.SetCreationTimeUtc(tempPath, File.GetCreationTimeUtc(sourcePath));
                }
            }, cancellationToken);
            if (overwriteSource)
            {
                beforeReplace?.Invoke();
            }
            await ReplaceAsync(tempPath, targetPath);
        }
        finally
        {
            // 改名成功后它已不存在，删除不会报错
            File.Delete(tempPath);
        }
    }


    /// <summary>是否为同一个文件。</summary>
    public static bool IsSamePath(string path1, string path2)
    {
        return string.Equals(Path.GetFullPath(path1), Path.GetFullPath(path2), StringComparison.OrdinalIgnoreCase);
    }


    /// <summary>播放器释放文件、资源管理器读缩略图都有延迟，被占用时稍等再试。</summary>
    private static async Task ReplaceAsync(string tempPath, string targetPath)
    {
        const int maxAttempts = 20;
        for (int i = 1; ; i++)
        {
            try
            {
                File.Move(tempPath, targetPath, true);
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && i < maxAttempts)
            {
                await Task.Delay(100);
            }
        }
    }


    private static FileStream OpenRead(string filePath)
    {
        return new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, BufferSize);
    }

}
