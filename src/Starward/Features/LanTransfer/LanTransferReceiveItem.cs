using CommunityToolkit.Mvvm.ComponentModel;
using Starward.Core.HoYoPlay;
using Starward.Features.GameSelector;
using System;
using System.IO;

namespace Starward.Features.LanTransfer;

/// <summary>
/// 接收页里对方共享的一项内容。
/// </summary>
public sealed partial class LanTransferReceiveItem : ObservableObject
{

    internal LanTransferReceiveItem(LanTransferItemInfo info)
    {
        Info = info;
        GameId = info.Kind is LanTransferItemKind.Game ? LanTransferGame.GetGameId(info.GameBiz, info.GameId) : null;
        Icon = GameId is null ? null : new GameBizIcon(GameId.GameBiz);
        Name = Icon?.GameName ?? info.Name;
        Glyph = info.Kind is LanTransferItemKind.File ? "\uE8A5" : "\uE8B7";
        UpdateInfo(info);
    }


    internal LanTransferItemInfo Info { get; private set; }

    /// <summary>对方共享的是游戏，而且本机版本认识它；不认识的当成普通文件夹。</summary>
    internal GameId? GameId { get; }

    public GameBizIcon? Icon { get; }

    public string Name { get; }

    /// <summary>名称，游戏还包括区服。</summary>
    internal string FullName => Icon is null ? Name : $"{Name} {Icon.ServerName}";

    public string Glyph { get; }

    /// <summary>区服、版本与大小。</summary>
    public string Description { get; private set => SetProperty(ref field, value); } = "";

    public bool IsChecked { get; set => SetProperty(ref field, value); }

    /// <summary>保存位置：文件的完整路径，或文件夹（游戏目录）的完整路径。</summary>
    public string TargetPath { get; set => SetProperty(ref field, value); } = "";

    /// <summary>保存位置下面的说明，例如已安装时只传有变化的文件。</summary>
    public string? Hint { get; set => SetProperty(ref field, value); }

    /// <summary>传输结果。</summary>
    public string? ResultText { get; set => SetProperty(ref field, value); }

    /// <summary>没有传完或不能传的原因。</summary>
    public string? ErrorText { get; set => SetProperty(ref field, value); }

    /// <summary>可以打开保存位置。</summary>
    public bool CanOpen { get; set => SetProperty(ref field, value); }

    /// <summary>可以开始「修复游戏」。</summary>
    public bool CanRepair { get; set => SetProperty(ref field, value); }

    /// <summary>可以更改保存位置，传输期间不行。</summary>
    public bool CanEdit { get; set => SetProperty(ref field, value); } = true;

    /// <summary>接收之前，目标文件夹里已有的游戏版本。</summary>
    internal Version? PreviousVersion { get; set; }


    /// <summary>
    /// 对方的游戏版本是否比 <paramref name="version"/> 旧。对方给出的版本无法识别时按不旧处理。
    /// </summary>
    internal bool IsOlderThan(Version version) => Version.TryParse(Info.GameVersion, out Version? remote) && remote < version;


    /// <summary>
    /// 刷新后对方给出的大小、版本可能变了，保留用户的选择和保存位置。
    /// </summary>
    internal void UpdateInfo(LanTransferItemInfo info)
    {
        Info = info;
        string size = info.TotalBytes is long bytes ? LanTransferFormat.Size(bytes) : "…";
        Description = Icon is null ? size : $"{Icon.ServerName}  ·  {info.GameVersion}  ·  {size}";
    }


    /// <summary>保存位置所在的文件夹，用于打开。</summary>
    internal string TargetFolder => Info.Kind is LanTransferItemKind.File ? Path.GetDirectoryName(TargetPath)! : TargetPath;


    internal void ClearResult()
    {
        ResultText = null;
        ErrorText = null;
        CanOpen = false;
        CanRepair = false;
    }

}
