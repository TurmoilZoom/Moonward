using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml;
using Starward.Core.GameRecord;
using System.Collections.Generic;
using System.Linq;

namespace Starward.Features.GameRecord.Account;

/// <summary>
/// 工具箱角色列表里的一个账号：标题、账号菜单与它在当前游戏的角色。
/// </summary>
public sealed partial class GameRecordRoleGroup : ObservableObject
{

    /// <summary>
    /// 创建一组。
    /// </summary>
    /// <param name="account">账号。</param>
    /// <param name="roles">该账号在当前游戏的角色，至少一个。</param>
    /// <param name="showHeader">是否显示账号标题；只登录了一个账号时不显示，「复制 Cookie」留在角色菜单里。</param>
    public GameRecordRoleGroup(GameRecordAccount account, IEnumerable<GameRecordRole> roles, bool showHeader)
    {
        Account = account;
        Roles = roles.Select(role => new GameRecordRoleItem(role, isGrouped: showHeader)).ToList();
        HeaderVisibility = showHeader ? Visibility.Visible : Visibility.Collapsed;
        EditRemarkVisibility = account.AccountId.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }


    /// <summary>账号。</summary>
    public GameRecordAccount Account { get; }

    /// <summary>该账号在当前游戏的角色。</summary>
    public List<GameRecordRoleItem> Roles { get; }

    /// <summary>账号标题的可见性。</summary>
    public Visibility HeaderVisibility { get; }

    /// <summary>「修改备注」的可见性：备注按通行证 ID 保存，取不到 ID 的账号没法存。</summary>
    public Visibility EditRemarkVisibility { get; }

    /// <summary>选中的角色；当前角色不在这个账号下时为 null。</summary>
    public GameRecordRoleItem? SelectedRole { get; set => SetProperty(ref field, value); }

}
