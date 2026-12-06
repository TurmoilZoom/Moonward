using CommunityToolkit.Mvvm.ComponentModel;
using Starward.Core;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Starward.Features.GameSelector;

/// <summary>
/// 游戏选择面板「已安装的游戏」列表中的一个区服。
/// 后台只填原始数据，显示文字在界面线程按当前语言由 <see cref="UpdateTexts"/> 生成。
/// </summary>
public sealed partial class InstalledGameItem : ObservableObject
{


    public InstalledGameItem(GameBizIcon icon, string installPath, bool storageRemoved)
    {
        Icon = icon;
        InstallPath = installPath;
        StorageRemoved = storageRemoved;
        UpdateTexts();
    }


    /// <summary>
    /// 游戏图标、区服图标、游戏名与区服名
    /// </summary>
    public GameBizIcon Icon { get; }

    public GameBiz GameBiz => Icon.GameBiz;

    /// <summary>
    /// 去掉末尾分隔符的完整安装目录
    /// </summary>
    public string InstallPath { get; }

    /// <summary>
    /// 安装在可移动存储设备上，设备当前未连接
    /// </summary>
    public bool StorageRemoved { get; }

    public bool IsStorageAvailable => !StorageRemoved;

    /// <summary>
    /// 列表中不是第一行，顶部显示分隔线
    /// </summary>
    public bool ShowDivider { get; set => SetProperty(ref field, value); }



    #region 原始数据


    /// <summary>
    /// config.ini 中的游戏版本
    /// </summary>
    public Version? LocalVersion { get; set; }

    /// <summary>
    /// 安装目录的创建时间，视为安装时间（通过硬链接产生的区服是创建链接的时间）
    /// </summary>
    public DateTime? CreationTime { get; set; }

    /// <summary>
    /// 目录内全部文件的大小之和，统计完成前为 <see langword="null"/>
    /// </summary>
    public long? TotalBytes { get; set; }

    /// <summary>
    /// 与其他区服共用的数据量
    /// </summary>
    public long SharedBytes { get; set; }

    /// <summary>
    /// 与其他区服共用文件的方式
    /// </summary>
    public InstalledGameLinkRole LinkRole { get; set; }

    /// <summary>
    /// 与本区服共用文件的其他区服
    /// </summary>
    public List<GameBizIcon> Partners { get; set; } = new();

    /// <summary>
    /// 可以改为与之通过硬链接共用文件的区服（同一游戏、同一 NTFS 卷、本区服还没有与任何区服共用），没有时为 <see langword="null"/>
    /// </summary>
    public InstalledGameItem? HardLinkTarget { get; set; }

    /// <summary>
    /// 改为与 <see cref="HardLinkTarget"/> 共用文件后预计能节省的空间
    /// </summary>
    public long HardLinkSavableBytes { get; set; }

    /// <summary>
    /// 现在不能开始共用文件的原因，打开说明或点开始时检查
    /// </summary>
    public InstalledGameHardLinkBlock HardLinkBlock { get; set; }


    #endregion



    #region 显示


    /// <summary>
    /// 游戏名与区服名，供辅助功能读出整行
    /// </summary>
    public string DisplayName { get; set => SetProperty(ref field, value); } = "";

    public string VersionText { get; set => SetProperty(ref field, value); } = "";

    public string InstallTimeText { get; set => SetProperty(ref field, value); } = "";

    /// <summary>
    /// 详细列表里版本与安装时间上下两行没有表头，悬停时注明各是什么
    /// </summary>
    public string VersionAndTimeTooltip { get; set => SetProperty(ref field, value); } = "";

    public string SizeText { get; set => SetProperty(ref field, value); } = "";

    /// <summary>
    /// 「共用 xx GB」，不与其他区服共用时为 <see langword="null"/>
    /// </summary>
    public string? SharedSizeText { get; set => SetProperty(ref field, value); }

    /// <summary>
    /// 共用文件的其他区服名，没有时为 <see langword="null"/>
    /// </summary>
    public string? PartnerText { get; set => SetProperty(ref field, value); }

    public bool IsLinkSource { get; set => SetProperty(ref field, value); }

    public bool IsHardLink { get; set => SetProperty(ref field, value); }

    public bool IsSameFolder { get; set => SetProperty(ref field, value); }

    public bool IsNotLinked { get; set => SetProperty(ref field, value); } = true;

    /// <summary>
    /// 硬链接标签的文字（本体 / 硬链接 / 同一文件夹），不共用文件时为空。
    /// 列表模板里的 <c>{x:Bind lang:Lang.xxx}</c> 只在生成那一行时取一次，页面的 <c>Bindings.Update()</c> 管不到模板，切换语言后不会变，所以随行数据生成。
    /// </summary>
    public string LinkRoleText { get; set => SetProperty(ref field, value); } = "";

    /// <summary>
    /// 「可移动存储设备未连接」，理由同 <see cref="LinkRoleText"/>
    /// </summary>
    public string StorageRemovedText { get; set => SetProperty(ref field, value); } = "";

    /// <summary>
    /// 行尾按钮的「打开文件夹」，理由同 <see cref="LinkRoleText"/>
    /// </summary>
    public string OpenFolderText { get; set => SetProperty(ref field, value); } = "";

    /// <summary>
    /// 硬链接列显示问号：可以改为与 <see cref="HardLinkTarget"/> 共用文件
    /// </summary>
    public bool CanOptimizeHardLink { get; set => SetProperty(ref field, value); }

    /// <summary>
    /// 硬链接列显示「-」：不共用文件，也没有可共用的区服（有时显示问号代替）
    /// </summary>
    public bool ShowNotLinkedPlaceholder { get; set => SetProperty(ref field, value); } = true;

    /// <summary>
    /// 问号的悬停提示与辅助功能名称，以下几项的理由同 <see cref="LinkRoleText"/>
    /// </summary>
    public string HardLinkHintText { get; set => SetProperty(ref field, value); } = "";

    public string HardLinkHintTitle { get; set => SetProperty(ref field, value); } = "";

    public string HardLinkHintDescription { get; set => SetProperty(ref field, value); } = "";

    public string HardLinkStartText { get; set => SetProperty(ref field, value); } = "";

    /// <summary>
    /// 不能开始的原因，可以开始时为 <see langword="null"/>
    /// </summary>
    public string? HardLinkBlockedText { get; set => SetProperty(ref field, value); }

    /// <summary>
    /// 正在检查能否开始（查进程、最新版本）
    /// </summary>
    public bool IsHardLinkChecking
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                OnPropertyChanged(nameof(CanStartHardLink));
            }
        }
    }

    /// <summary>
    /// 「开始优化」可点：没在检查，且两个区服版本相同（版本不同时要先更新，点了也没用）
    /// </summary>
    public bool CanStartHardLink => !IsHardLinkChecking && HardLinkBlock is not InstalledGameHardLinkBlock.VersionMismatch;


    /// <summary>
    /// 按原始数据与当前语言生成显示文字，须在界面线程调用
    /// </summary>
    public void UpdateTexts()
    {
        const string None = "-";
        DisplayName = $"{Icon.GameName} {Icon.ServerName}";
        VersionText = LocalVersion?.ToString() ?? None;
        InstallTimeText = CreationTime?.ToString("yyyy-MM-dd") ?? None;
        VersionAndTimeTooltip = $"{Lang.GameSelector_ColumnVersion} {VersionText}\n{Lang.GameSelector_ColumnInstallTime} {InstallTimeText}";
        SizeText = StorageRemoved ? None : TotalBytes is long total ? FormatSize(total) : "...";
        SharedSizeText = SharedBytes > 0 && !StorageRemoved ? string.Format(Lang.GameSelector_SharedSize, FormatSize(SharedBytes)) : null;
        PartnerText = Partners.Count > 0 ? string.Join(" / ", Partners.Select(GetPartnerName)) : null;
        IsLinkSource = LinkRole is InstalledGameLinkRole.Source;
        IsHardLink = LinkRole is InstalledGameLinkRole.HardLink;
        IsSameFolder = LinkRole is InstalledGameLinkRole.SameFolder;
        IsNotLinked = LinkRole is InstalledGameLinkRole.None;
        LinkRoleText = LinkRole switch
        {
            InstalledGameLinkRole.Source => Lang.UpdateOtherServersDialog_Source,
            InstalledGameLinkRole.HardLink => Lang.LauncherPage_HardLink,
            InstalledGameLinkRole.SameFolder => Lang.UninstallGameDialog_SameFolder,
            _ => "",
        };
        StorageRemovedText = Lang.GameLauncherPage_RemovableStorageDeviceNotConnected;
        OpenFolderText = Lang.ScreenshotPage_OpenFolder;
        UpdateHardLinkTexts();
    }


    /// <summary>
    /// 按候选、不能开始的原因与当前语言生成问号与说明的文字，须在界面线程调用。
    /// 改了 <see cref="HardLinkTarget"/> 或 <see cref="HardLinkBlock"/> 后单独调用即可，不必重算整行。
    /// </summary>
    public void UpdateHardLinkTexts()
    {
        CanOptimizeHardLink = HardLinkTarget is not null && IsNotLinked && !StorageRemoved;
        ShowNotLinkedPlaceholder = IsNotLinked && !CanOptimizeHardLink;
        HardLinkHintText = Lang.GameSelector_HardLinkHint;
        HardLinkStartText = Lang.GameSelector_HardLinkHintStart;
        if (HardLinkTarget is InstalledGameItem target)
        {
            HardLinkHintTitle = string.Format(Lang.GameSelector_HardLinkHintTitle, GetPartnerName(target.Icon));
            HardLinkHintDescription = string.Format(Lang.GameSelector_HardLinkHintDescription, FormatSize(HardLinkSavableBytes));
            HardLinkBlockedText = HardLinkBlock switch
            {
                InstalledGameHardLinkBlock.Busy => Lang.GameSelector_HardLinkBusy,
                InstalledGameHardLinkBlock.VersionMismatch => string.Format(Lang.GameSelector_HardLinkVersionMismatch, VersionText, target.VersionText),
                InstalledGameHardLinkBlock.NeedUpdate => string.Format(Lang.GameSelector_HardLinkNeedUpdate, Icon.ServerName),
                // 接口错误文案没有生成 Designer 属性，与 MiHoYoApiErrorFeedback 一样按键名取
                InstalledGameHardLinkBlock.NetworkFailed => Lang.ResourceManager.GetString("MiHoYoApiError_NetworkRequestFailed", Lang.Culture),
                _ => null,
            };
        }
        else
        {
            HardLinkHintTitle = "";
            HardLinkHintDescription = "";
            HardLinkBlockedText = null;
        }
        OnPropertyChanged(nameof(CanStartHardLink));
    }


    /// <summary>
    /// 共用文件的区服通常是同一游戏，只显示区服名；不是同一游戏时带上游戏名
    /// </summary>
    /// <param name="partner">共用文件的区服</param>
    /// <returns>显示名</returns>
    private string GetPartnerName(GameBizIcon partner)
    {
        return partner.GameBiz.Game == GameBiz.Game ? partner.ServerName : $"{partner.GameName} {partner.ServerName}";
    }


    /// <summary>
    /// 字节数格式化为 GB（按 1024 进位，与资源管理器一致），不足 1 GB 时显示 MB
    /// </summary>
    /// <param name="bytes">字节数</param>
    /// <returns>如 99.49 GB</returns>
    public static string FormatSize(long bytes)
    {
        const double GB = 1 << 30;
        const double MB = 1 << 20;
        return bytes >= GB ? $"{bytes / GB:F2} GB" : $"{bytes / MB:F1} MB";
    }


    #endregion


}



/// <summary>
/// 已安装区服与其他区服共用文件的方式
/// </summary>
public enum InstalledGameLinkRole
{
    /// <summary>
    /// 不与其他区服共用文件
    /// </summary>
    None,

    /// <summary>
    /// 通过硬链接共用文件的一组区服中的本体（安装目录创建得最早）
    /// </summary>
    Source,

    /// <summary>
    /// 后来通过硬链接从本体产生的区服
    /// </summary>
    HardLink,

    /// <summary>
    /// 与其他区服使用同一个安装目录（或位于其中），共用的是同一批文件而不是硬链接
    /// </summary>
    SameFolder,
}



/// <summary>
/// 现在不能把区服改为与其他区服共用文件的原因
/// </summary>
public enum InstalledGameHardLinkBlock
{
    /// <summary>
    /// 可以开始
    /// </summary>
    None,

    /// <summary>
    /// 两个区服中有游戏正在运行，或有进行中的下载任务
    /// </summary>
    Busy,

    /// <summary>
    /// 两个区服的本地版本不同
    /// </summary>
    VersionMismatch,

    /// <summary>
    /// 本区服有新版本，修复会顺带下载更新内容，要先更新
    /// </summary>
    NeedUpdate,

    /// <summary>
    /// 取不到最新版本
    /// </summary>
    NetworkFailed,
}
