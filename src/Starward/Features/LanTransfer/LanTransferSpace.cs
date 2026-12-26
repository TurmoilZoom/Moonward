using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Starward.Features.LanTransfer;

/// <summary>
/// 计算接收过程中最多会占用多少磁盘空间。
/// </summary>
internal static class LanTransferSpace
{

    /// <summary>
    /// 确认磁盘放得下。
    /// </summary>
    /// <param name="batches">要接收的文件，按接收的顺序分批，一批收完才开始下一批。</param>
    /// <param name="parallelism">同时接收的文件数。</param>
    /// <exception cref="LanTransferException">空间不足。</exception>
    public static void Check(IReadOnlyList<IReadOnlyList<LanTransferPlanFile>> batches, int parallelism)
    {
        // 不靠替换旧文件腾出空间也放得下时，不用逐个查看旧文件
        if (FindShortage(GetRequiredBytes(batches, parallelism, false)) is not null
            && FindShortage(GetRequiredBytes(batches, parallelism, true)) is LanTransferException exception)
        {
            throw exception;
        }
    }


    /// <summary>
    /// 按接收的顺序推算每个磁盘最多要多占用多少空间。旧文件与其他区服共用时，要等共用的几处都换掉才会释放。
    /// </summary>
    /// <param name="batches">要接收的文件，见 <see cref="Check"/>。</param>
    /// <param name="parallelism">同时接收的文件数。</param>
    /// <param name="countReplaced">是否计入替换旧文件释放的空间，要逐个打开旧文件。</param>
    /// <returns>磁盘根目录到字节数的映射。</returns>
    public static Dictionary<string, long> GetRequiredBytes(IReadOnlyList<IReadOnlyList<LanTransferPlanFile>> batches, int parallelism, bool countReplaced)
    {
        Dictionary<string, Usage> usages = new(StringComparer.OrdinalIgnoreCase);
        // 各个旧文件还剩几个硬链接没有换掉
        Dictionary<string, uint> links = [];
        foreach (IReadOnlyList<LanTransferPlanFile> batch in batches)
        {
            // 与接收的顺序一致：先建立硬链接，再从大到小接收
            foreach (LanTransferPlanFile file in batch.OrderByDescending(x => x.LinkSource is not null).ThenByDescending(x => x.Size))
            {
                string root = Path.GetPathRoot(file.FullPath) ?? "";
                if (!usages.TryGetValue(root, out Usage? usage))
                {
                    usages.Add(root, usage = new Usage());
                }
                long released = countReplaced && file.ExistingSize is not null ? GetReleasedBytes(file.FullPath, links) : 0;
                if (file.LinkSource is not null)
                {
                    usage.Release(released);
                }
                else
                {
                    usage.Receive(GetRemainingBytes(file), released, parallelism);
                }
            }
            foreach (Usage usage in usages.Values)
            {
                usage.Complete();
            }
        }
        return usages.ToDictionary(x => x.Key, x => x.Value.Peak, usages.Comparer);
    }


    /// <summary>
    /// 还要从网络上接收的字节数，扣除上次没传完的部分。
    /// </summary>
    public static long GetRemainingBytes(LanTransferPlanFile file)
    {
        if (file.LinkSource is not null)
        {
            return 0;
        }
        var partial = new FileInfo(LanTransferPath.GetPartialPath(file.FullPath, file.Size, file.ModifiedTime));
        return file.Size - (partial.Exists ? Math.Min(partial.Length, file.Size) : 0);
    }


    private static long GetReleasedBytes(string path, Dictionary<string, uint> links)
    {
        // 打不开的多半也替换不了，不能指望它腾出空间
        if (!LanTransferHardLink.TryGetFileInfo(path, out string? id, out uint count, out long size))
        {
            return 0;
        }
        uint remaining = links.GetValueOrDefault(id, count) - 1;
        links[id] = remaining;
        return remaining == 0 ? size : 0;
    }


    private static LanTransferException? FindShortage(Dictionary<string, long> required)
    {
        foreach ((string root, long bytes) in required)
        {
            long available;
            try
            {
                available = new DriveInfo(root).AvailableFreeSpace;
            }
            catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
            {
                // 网络共享路径查不到，写满时会在写入时报错
                continue;
            }
            if (bytes > available)
            {
                return new LanTransferException(LanTransferErrorKind.DiskFull) { RequiredBytes = bytes, AvailableBytes = available, LocalPath = root };
            }
        }
        return null;
    }


    /// <summary>
    /// 一个磁盘的占用变化。
    /// </summary>
    private sealed class Usage
    {

        /// <summary>正在接收的几个文件换掉旧文件后能释放的空间。</summary>
        private readonly Queue<long> _receiving = [];

        private long _used;


        /// <summary>比开始时最多多占用的空间。</summary>
        public long Peak { get; private set; }


        /// <summary>接收一个文件：先写到临时文件，收完才替换旧文件，同时接收的几个文件会一起占着空间。</summary>
        public void Receive(long bytes, long released, int parallelism)
        {
            _used += bytes;
            Peak = Math.Max(Peak, _used);
            _receiving.Enqueue(released);
            if (_receiving.Count >= parallelism)
            {
                _used -= _receiving.Dequeue();
            }
        }


        public void Release(long bytes) => _used -= bytes;


        /// <summary>一批文件全部收完。</summary>
        public void Complete()
        {
            while (_receiving.TryDequeue(out long released))
            {
                _used -= released;
            }
        }

    }

}
