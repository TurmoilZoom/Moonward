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
    private readonly Action<int, int, bool>? _reportScan;
    private string[] _latest = [];
    private long? _latestTime;
    private bool _needsBaseline = true;


    /// <summary>合并上次退出和本次发现进程时的缓存，允许 Moonward 晚于游戏启动。</summary>
    /// <param name="startedAt">进程的实际启动时间，无法读取时只依据快照之后的变化。</param>
    /// <param name="previous">上一次退出时保存的指纹。</param>
    /// <param name="initial">首次扫描得到的链接，读取失败时传 null。</param>
    /// <param name="reportScan">可选的诊断回调，仅报告候选数、参与筛选的新指纹数和是否有可尝试的链接。</param>
    public GachaCacheSnapshot(DateTimeOffset? startedAt, IEnumerable<string> previous, IReadOnlyList<string>? initial,
        Action<int, int, bool>? reportScan = null)
    {
        _start = startedAt?.ToUnixTimeSeconds() * 1000;
        _seen = new(previous, StringComparer.Ordinal);
        _reportScan = reportScan;
        if (initial is not null)
        {
            SelectCandidates(initial);
        }
    }


    /// <summary>选择本批可能最新的链接。时间无法区分时保留首次发现的缓存顺序。</summary>
    /// <param name="urls">当前缓存中的链接。</param>
    /// <returns>本次可尝试的链接，不包含已确认更早的候选。</returns>
    public IReadOnlyList<string> SelectCandidates(IReadOnlyList<string> urls)
    {
        string[] selected;
        int addedCount;
        lock (_lock)
        {
            var current = urls.Select(url => (Url: url, Id: Fingerprint(url), Time: ReadTimestamp(url))).ToArray();
            var added = new List<(string Id, long? Time)>();
            foreach (var item in current)
            {
                if (!_seen.Add(item.Id))
                {
                    continue;
                }
                // 原神新写入的链接可能沿用几天前的时间戳。它不能用于排序，也不能否定快照之后的新增指纹。
                long? time = item.Time >= _start ? item.Time : null;
                if (_needsBaseline && time is null)
                {
                    continue;
                }
                added.Add((item.Id, time));
            }
            _needsBaseline = false;
            addedCount = added.Count;
            if (added.Count > 0)
            {
                // 同批中只保留时间并列最新和无法判断时间的候选，不因缓存重排退回更早的账号。
                long? newest = added.Max(x => x.Time);
                if (newest > _latestTime || _latestTime is null)
                {
                    _latestTime = newest;
                }
                var ids = added.Where(x => x.Time is null || x.Time == _latestTime).Select(x => x.Id).ToArray();
                if (ids.Length > 0)
                {
                    _latest = ids;
                }
            }

            // 不保留已从缓存消失的指纹，避免链接再次出现时被误用。
            _latest = _latest.Where(id => current.Any(x => x.Id == id)).ToArray();
            selected = _latest.Select(id => current.First(x => x.Id == id).Url).ToArray();
        }
        _reportScan?.Invoke(urls.Count, addedCount, selected.Length > 0);
        return selected;
    }


    /// <summary>更新成功后仅复用成功链接。较早的请求完成时不得覆盖新一批候选。</summary>
    /// <param name="url">实际完成更新的链接。</param>
    public void Confirm(string url)
    {
        string id = Fingerprint(url);
        lock (_lock)
        {
            if (Array.IndexOf(_latest, id) >= 0)
            {
                _latest = [id];
            }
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
