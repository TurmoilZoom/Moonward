using Microsoft.UI.Xaml;
using Starward.Core.GameRecord;
using Starward.Features.GameRecord.HomeRole;

namespace Starward.Features.GameRecord.Account;

/// <summary>
/// 单个游戏的角色列表里的一项，工具箱与首页切换列表共用。
/// </summary>
public sealed partial class GameRecordRoleItem
{

    /// <summary>按账号分组时，角色相对账号标题的缩进。</summary>
    internal const double GroupIndent = 12;


    /// <summary>
    /// 创建一项。
    /// </summary>
    /// <param name="role">游戏角色。</param>
    /// <param name="accountTag">标在角色旁边的账号名；不需要标注时为 null。</param>
    /// <param name="isGrouped">是否显示在账号标题下面：向右缩进，「复制 Cookie」也改放在账号菜单里。</param>
    public GameRecordRoleItem(GameRecordRole role, string? accountTag = null, bool isGrouped = false)
    {
        Role = role;
        AccountTag = accountTag ?? "";
        AccountTagVisibility = string.IsNullOrEmpty(accountTag) ? Visibility.Collapsed : Visibility.Visible;
        CopyCookieVisibility = isGrouped ? Visibility.Collapsed : Visibility.Visible;
        Indent = isGrouped ? new Thickness(GroupIndent, 0, 0, 0) : default;
    }


    /// <summary>游戏角色。</summary>
    public GameRecordRole Role { get; }

    /// <summary>角色头像；接口没给头像时为平台图标。</summary>
    public string AvatarUrl => HomeRolePicker.GetAvatarUrl(Role.HeadIcon, Role.GameBiz);

    /// <summary>区服、等级与 UID。</summary>
    public string RegionLevelAndUid => $"{Role.RegionName} · Lv.{Role.Level} · {Role.Uid}";

    /// <summary>账号名标签。</summary>
    public string AccountTag { get; }

    /// <summary>账号名标签的可见性。</summary>
    public Visibility AccountTagVisibility { get; }

    /// <summary>「复制 Cookie」的可见性。</summary>
    public Visibility CopyCookieVisibility { get; }

    /// <summary>按账号分组时的左侧缩进，其余情况为 0。</summary>
    public Thickness Indent { get; }


    /// <summary>读屏名称取自这里，不重写的话读出来的是类型名。</summary>
    /// <returns>昵称、区服、UID 与账号名。</returns>
    public override string ToString() => $"{Role.Nickname} {Role.RegionName} {Role.Uid} {AccountTag}".TrimEnd();

}
