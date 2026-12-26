using CommunityToolkit.Mvvm.ComponentModel;
using Starward.Core.HoYoPlay;
using Starward.Features.GameSelector;
using System;

namespace Starward.Features.LanTransfer;

/// <summary>
/// 发送页里可以勾选的一项：已安装的游戏，或用户添加的文件、文件夹。
/// </summary>
public sealed partial class LanTransferSendItem : ObservableObject
{

    internal LanTransferSendItem(LanTransferShareItem shareItem, GameId? gameId = null)
    {
        ShareItem = shareItem;
        GameId = gameId;
        Icon = gameId is null ? null : new GameBizIcon(gameId.GameBiz);
        Name = Icon?.GameName ?? shareItem.Name;
        Description = GetDescription();
        Glyph = shareItem.Kind is LanTransferItemKind.File ? "\uE8A5" : "\uE8B7";
    }


    internal LanTransferShareItem ShareItem { get; }

    internal GameId? GameId { get; }

    public GameBizIcon? Icon { get; }

    public string Name { get; }

    /// <summary>名称，游戏还包括区服。</summary>
    internal string FullName => Icon is null ? Name : $"{Name} {Icon.ServerName}";

    /// <summary>游戏显示区服和版本，文件显示所在位置。</summary>
    public string Description { get; private set => SetProperty(ref field, value); }

    public string Glyph { get; }

    /// <summary>本机路径，悬停时显示。</summary>
    public string Path => ShareItem.Path;

    public bool IsChecked { get; set => SetProperty(ref field, value); }

    /// <summary>统计完之前显示省略号。</summary>
    public string SizeText { get; set => SetProperty(ref field, value); } = "…";

    /// <summary>暂时不能发送的原因，例如游戏正在更新。</summary>
    public string? BlockedText
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                ShareItem.SetBusy(value is not null);
                OnPropertyChanged(nameof(CanShare));
            }
        }
    }

    public bool CanShare => BlockedText is null;


    /// <summary>
    /// 游戏更新过，改用新的版本。
    /// </summary>
    internal void SetGameVersion(Version version)
    {
        ShareItem.GameVersion = version.ToString();
        Description = GetDescription();
    }


    private string GetDescription() => Icon is null ? ShareItem.Path : $"{Icon.ServerName}  ·  {ShareItem.GameVersion}";

}
