using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace Starward.Features.Gacha;

/// <summary>单次游戏进程内一个记录页的缓存变化。仅保留指纹，不持有原链接。</summary>
internal sealed class GachaCacheSnapshot
{
    private readonly Lock _lock = new();
    private readonly HashSet<string> _seen;
    private readonly long? _start;
    private string? _latest;
    private long? _latestTime;
    private bool _needsBaseline = true;


    /// <summary>合并上次退出和本次发现进程时的缓存，允许 Moonward 晚于游戏启动。</summary>
    /// <param name="startedAt">进程的实际启动时间，无法读取时只依据快照之后的变化。</param>
    /// <param name="previous">上一次退出时保存的指纹。</param>
    /// <param name="initial">首次扫描得到的链接，读取失败时传 null。</param>
    public GachaCacheSnapshot(DateTimeOffset? startedAt, IEnumerable<string> previous, IReadOnlyList<string>? initial)
    {
        _start = startedAt?.ToUnixTimeSeconds() * 1000;
        _seen = new(previous, StringComparer.Ordinal);
        if (initial is not null)
        {
            SelectLatest(initial);
        }
    }


    /// <summary>选取本次启动后最新的链接。无法比较先后时等待下一次变化，不退回旧账号。</summary>
    /// <param name="urls">当前缓存中的链接。</param>
    /// <returns>本次可校验的链接，无法确认时为 null。</returns>
    public string? SelectLatest(IReadOnlyList<string> urls)
    {
        lock (_lock)
        {
            var current = urls.Select(url => (Url: url, Id: Fingerprint(url), Time: ReadTimestamp(url))).ToArray();
            var added = new List<(string Id, long? Time)>();
            foreach (var item in current)
            {
                // 首次发现游戏时已有的无时间链接不能证明属于本次启动。
                if (!_seen.Add(item.Id) || item.Time < _start || (_needsBaseline && (_start is null || item.Time is null)))
                {
                    continue;
                }
                added.Add((item.Id, item.Time));
            }
            _needsBaseline = false;
            if (added.Count > 0)
            {
                // 多条新链接必须能排出唯一的最新一条。缓存轮换重新露出旧链接时保留已有的时间上限。
                long? newest = added.Max(x => x.Time);
                bool ambiguous = added.Count > 1 && (added.Any(x => x.Time is null) || added.Count(x => x.Time == newest) > 1);
                if (ambiguous)
                {
                    _latest = null;
                }
                else if (!(newest < _latestTime))
                {
                    _latest = added.First(x => x.Time == newest).Id;
                }
                if (newest.HasValue && (_latestTime is null || newest > _latestTime))
                {
                    _latestTime = newest;
                }
            }
            string? selected = current.FirstOrDefault(x => x.Id == _latest).Url;
            if (selected is null)
            {
                _latest = null;
            }
            return selected;
        }
    }


    /// <summary>计算只用于比较的固定长度摘要。</summary>
    /// <param name="value">待比较的链接或安装目录标识。</param>
    /// <returns>SHA-256 十六进制摘要。</returns>
    internal static string Fingerprint(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));


    /// <summary>结束时保存缓存指纹，替换文件前保留上一次完整快照。</summary>
    /// <param name="file">Moonward 本地缓存中的快照路径。</param>
    /// <param name="urls">游戏退出时的缓存链接。</param>
    public static void Save(string file, IReadOnlyList<string> urls)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        string temp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllLines(temp, urls.Select(Fingerprint).Distinct());
            File.Move(temp, file, overwrite: true);
        }
        finally
        {
            File.Delete(temp);
        }
    }


    /// <summary>只读取链接中明确标注的 Unix 时间，缺失或格式异常时仅依据快照变化。</summary>
    /// <param name="url">游戏缓存中的记录链接。</param>
    /// <returns>Unix 毫秒数，无法判断时为 null。</returns>
    private static long? ReadTimestamp(string url)
    {
        int query = url.IndexOf('?');
        if (query < 0)
        {
            return null;
        }
        var parameters = url.AsSpan(query + 1);
        int fragment = parameters.IndexOf('#');
        if (fragment >= 0)
        {
            parameters = parameters[..fragment];
        }
        const string prefix = "timestamp=";
        foreach (var range in parameters.Split('&'))
        {
            var pair = parameters[range];
            if (pair.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                && long.TryParse(pair[prefix.Length..], NumberStyles.None, CultureInfo.InvariantCulture, out long value))
            {
                return value switch
                {
                    >= 1_000_000_000 and < 10_000_000_000 => value * 1000,
                    >= 1_000_000_000_000 and < 10_000_000_000_000 => value,
                    _ => null,
                };
            }
        }
        return null;
    }
}
