using System;
using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace Starward.Features.LanTransfer;

/// <summary>
/// 文件校验值的缓存。几台设备来比对同一个文件，或者中断后重新比对时，只读一遍磁盘；同时来的等同一次计算。
/// 只保存在内存里，软件退出后清空。
/// </summary>
internal sealed class LanTransferHashCache
{

    /// <summary>一个游戏只有几千个文件，超过这个数量多半是发送了很多零散文件，全部清空重新开始。</summary>
    private const int MaxCount = 100_000;

    private readonly ConcurrentDictionary<Key, Lazy<Task<byte[]>>> _hashes = new();


    /// <summary>发送和接收共用一份。</summary>
    public static LanTransferHashCache Shared { get; } = new();


    /// <summary>文件改动后大小或修改时间会变，自然对不上旧的校验值。</summary>
    private readonly record struct Key(string Path, long Size, long ModifiedTime);


    /// <summary>
    /// 取已经算好的校验值。
    /// </summary>
    /// <param name="path">完整路径。</param>
    /// <param name="size">文件大小。</param>
    /// <param name="modifiedTime">修改时间（UTC ticks）。</param>
    /// <returns>没有算过，或还没算完时为 <see langword="null"/>。</returns>
    public byte[]? Get(string path, long size, long modifiedTime)
    {
        return _hashes.TryGetValue(new Key(path, size, modifiedTime), out Lazy<Task<byte[]>>? hash) && hash is { IsValueCreated: true, Value.IsCompletedSuccessfully: true } ? hash.Value.Result : null;
    }


    /// <summary>
    /// 记下读取文件时顺便算出的校验值，参数同 <see cref="Get"/>。
    /// </summary>
    public void Set(string path, long size, long modifiedTime, byte[] hash)
    {
        TrimIfFull();
        _hashes[new Key(path, size, modifiedTime)] = new Lazy<Task<byte[]>>(Task.FromResult(hash));
    }


    /// <summary>
    /// 取校验值，没有时读取文件计算。
    /// </summary>
    /// <param name="path">完整路径。</param>
    /// <param name="size">文件大小。</param>
    /// <param name="modifiedTime">修改时间（UTC ticks）。</param>
    /// <param name="diskId">文件所在机械硬盘的标识，含义见 <see cref="LanTransferFileReader"/>。</param>
    /// <param name="cancellationToken">取消计算。其他人可能也在等这次计算，只是自己不想等时用 <see cref="Task.WaitAsync(CancellationToken)"/>。</param>
    /// <returns>整个文件的 SHA-256。</returns>
    /// <exception cref="System.IO.IOException">读取失败，下次会重新计算。</exception>
    /// <exception cref="UnauthorizedAccessException">没有读取权限。</exception>
    public Task<byte[]> GetOrComputeAsync(string path, long size, long modifiedTime, string? diskId, CancellationToken cancellationToken)
    {
        TrimIfFull();
        return _hashes.GetOrAdd(new Key(path, size, modifiedTime), key => new Lazy<Task<byte[]>>(() => ComputeAsync(key, diskId, cancellationToken))).Value;
    }


    private async Task<byte[]> ComputeAsync(Key key, string? diskId, CancellationToken cancellationToken)
    {
        try
        {
            using var file = LanTransferFileReader.Open(key.Path);
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            await LanTransferFileReader.AppendToHashAsync(file, hash, key.Size, diskId, cancellationToken).ConfigureAwait(false);
            return hash.GetHashAndReset();
        }
        catch
        {
            _hashes.TryRemove(key, out _);
            throw;
        }
    }


    private void TrimIfFull()
    {
        if (_hashes.Count >= MaxCount)
        {
            _hashes.Clear();
        }
    }

}
