using System.Collections.Generic;
using System.Linq;

namespace Starward.Features.LanTransfer;

/// <summary>
/// 要接收的一项内容和它在本机的位置。
/// </summary>
internal sealed class LanTransferTarget
{

    private readonly List<LanTransferPlanFile> _unchangedFiles = [];


    public LanTransferTarget(LanTransferItemInfo item, string path)
    {
        Item = item;
        Path = path;
    }


    public LanTransferItemInfo Item { get; }

    /// <summary>保存位置：文件的完整路径，或文件夹（游戏目录）的完整路径。</summary>
    public string Path { get; }

    /// <summary>能否和其他区服通过硬链接共用文件，要求是同一个 NTFS 磁盘。</summary>
    public bool CanLink { get; init; }

    /// <summary>本机同一磁盘上、同一游戏其他区服的目录，内容相同的文件不用传输。不包括这次一起接收的。</summary>
    public IReadOnlyList<string> LinkFolders { get; init; } = [];

    /// <summary>取文件列表时对方给出的编号，见 <see cref="LanTransferShareItem.Revision"/>。</summary>
    public int Revision { get; set; }

    /// <summary>对方正在更新、修复或卸载这个游戏，其余文件不再接收，要等对方完成后重新接收。</summary>
    public bool IsBusy { get; set; }

    /// <summary>对方读不到、没有列出来的文件和文件夹数。</summary>
    public int InaccessibleCount { get; set; }

    /// <summary>本机已有、与对方一致的文件。</summary>
    public IReadOnlyList<LanTransferPlanFile> UnchangedFiles => _unchangedFiles;

    /// <summary>要创建的空文件夹。</summary>
    public List<string> Folders { get; } = [];

    /// <summary>要传输的文件，包括不经过网络、和其他区服共用的。</summary>
    public List<LanTransferPlanFile> Files { get; } = [];

    /// <summary>用户选择保留本机版本、没有传输的文件数。</summary>
    public int SkippedCount { get; set; }

    /// <summary>已传完的文件。</summary>
    public IEnumerable<LanTransferPlanFile> FinishedFiles => Files.Where(x => x.IsFinished);

    /// <summary>已传完的文件里，和其他区服共用、没有经过网络的。</summary>
    public IEnumerable<LanTransferPlanFile> LinkedFiles => Files.Where(x => x.IsFinished && x.LinkSource is not null);

    /// <summary>没有传完的文件。</summary>
    public IEnumerable<LanTransferPlanFile> UnfinishedFiles => Files.Where(x => !x.IsFinished);

    /// <summary>接收游戏期间占用着的标记，目录还不存在或没有写入权限时为 <see langword="null"/>。</summary>
    public LanTransferMarker? Marker { get; set; }

    /// <summary>已经替换过游戏文件，还没有全部收完。</summary>
    public bool IsIncomplete => Marker?.IsIncomplete ?? false;

    /// <summary>要传的都传完了。</summary>
    public bool IsCompleted => !IsBusy && Files.All(x => x.IsFinished);


    /// <summary>多条连接会同时比对同一项内容里的文件。</summary>
    public void AddUnchangedFile(LanTransferPlanFile file)
    {
        lock (_unchangedFiles)
        {
            _unchangedFiles.Add(file);
        }
    }

}



/// <summary>
/// 要传输的一个文件。
/// </summary>
internal sealed class LanTransferPlanFile
{

    public LanTransferPlanFile(LanTransferTarget target, LanTransferFile file, string fullPath)
    {
        Target = target;
        RelativePath = file.Path;
        Size = file.Size;
        ModifiedTime = file.ModifiedTime;
        LinkId = file.LinkId;
        FullPath = fullPath;
    }


    public LanTransferTarget Target { get; }

    public string RelativePath { get; }

    public string FullPath { get; }

    public long Size { get; set; }

    public long ModifiedTime { get; set; }

    /// <summary>本机现有的同名文件的大小，没有时为 <see langword="null"/>。</summary>
    public long? ExistingSize { get; init; }

    /// <summary>对方给出的标识，见 <see cref="LanTransferFile.LinkId"/>。</summary>
    public string? LinkId { get; }

    /// <summary>
    /// 本机其他区服里内容相同的文件，建立指向它的硬链接即可，不经过网络。
    /// 它也可能是这次要接收的，轮到这个文件时应当已经收完。需要传输时为 <see langword="null"/>。
    /// </summary>
    public string? LinkSource { get; set; }

    public bool IsFinished { get; set; }

    /// <summary>没有传完的原因，用于日志。</summary>
    public string? Error { get; set; }

}



/// <summary>
/// 与本机对照后得出的传输计划。
/// </summary>
internal sealed class LanTransferPlan
{

    public LanTransferPlan(IReadOnlyList<LanTransferTarget> targets)
    {
        Targets = targets;
    }


    public IReadOnlyList<LanTransferTarget> Targets { get; }

    public IEnumerable<LanTransferPlanFile> Files => Targets.SelectMany(x => x.Files);

    /// <summary>
    /// 会覆盖掉的本机文件。游戏文件不算：更新游戏本来就要替换旧文件。
    /// </summary>
    public IEnumerable<LanTransferPlanFile> Overwrites => Targets.Where(x => x.Item.Kind is not LanTransferItemKind.Game)
                                                                 .SelectMany(x => x.Files)
                                                                 .Where(x => x.ExistingSize is not null);


    /// <summary>
    /// 保留本机的同名文件，不传输 <see cref="Overwrites"/>。
    /// </summary>
    public void SkipOverwrites()
    {
        foreach (LanTransferTarget target in Targets)
        {
            if (target.Item.Kind is not LanTransferItemKind.Game)
            {
                target.SkippedCount += target.Files.RemoveAll(x => x.ExistingSize is not null);
            }
        }
    }

}
