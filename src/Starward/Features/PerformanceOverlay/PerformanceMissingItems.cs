namespace Starward.Features.PerformanceOverlay;

/// <summary>
/// 找出勾选了、却一直读不到的项目，用来写日志：面板不显示读不到的项目，没有日志就不知道少了哪几项。
/// </summary>
internal sealed class PerformanceMissingItems
{

    /// <summary>连续这么多次采样都没有才算读不到。有的项目刚开始没有读数，中途也可能偶尔缺一次。</summary>
    private const int SampleCount = 5;

    private PerformanceOverlayItems _missing;

    private int _count;

    private PerformanceOverlayItems _reported;


    /// <summary>计入一次采样。</summary>
    /// <param name="snapshot">采样结果。</param>
    /// <param name="items">用户勾选的项目。</param>
    /// <returns>新发现读不到的项目，每一项只返回一次；没有时为 <see cref="PerformanceOverlayItems.None"/>。</returns>
    public PerformanceOverlayItems Add(PerformanceSnapshot snapshot, PerformanceOverlayItems items)
    {
        PerformanceOverlayItems missing = items & PerformanceOverlayItems.All;
        foreach (PerformanceOverlayEntry entry in PerformanceOverlayText.GetEntries(snapshot, items))
        {
            missing &= ~entry.Item;
        }
        _missing = _count == 0 ? missing : _missing & missing;
        _count++;
        if (_count < SampleCount)
        {
            return PerformanceOverlayItems.None;
        }
        _count = 0;
        PerformanceOverlayItems result = _missing & ~_reported;
        _reported |= result;
        return result;
    }


    /// <summary>重新开始计，之前返回过的项目也会再次返回。</summary>
    public void Reset()
    {
        _count = 0;
        _reported = PerformanceOverlayItems.None;
    }

}
