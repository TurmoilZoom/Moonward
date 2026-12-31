using Starward.Core.GameRecord;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Starward.Features.GameRecord.Account;

/// <summary>
/// 「角色属于哪个账号」的一份快照。角色表里没有账号列，靠角色保存的 Cookie 推出归属。
/// 只做计算，不碰数据库与界面，便于单元测试。
/// </summary>
internal sealed class GameRecordAccountDirectory
{

    private readonly Dictionary<(bool IsHoyolab, string Key), GameRecordAccount> _accounts = [];

    private readonly Dictionary<string, GameRecordUser> _usersByCookie = new(StringComparer.Ordinal);

    private readonly Dictionary<(bool IsHoyolab, string Id), GameRecordUser> _usersById = [];


    /// <summary>
    /// 由全部已登录的账号与角色建立快照。名下没有角色的账号不计入：它不会出现在任何角色列表里，也就没有区分的必要。
    /// </summary>
    /// <param name="users">两个平台全部已登录的账号。</param>
    /// <param name="roles">全部游戏角色，不分游戏。</param>
    /// <param name="getRemark">按平台与通行证 ID 取备注，没有时返回 null。</param>
    public GameRecordAccountDirectory(IEnumerable<GameRecordUser> users, IEnumerable<GameRecordRole> roles, Func<bool, string, string?> getRemark)
    {
        foreach (GameRecordUser user in users)
        {
            _usersById[(user.IsHoyolab, user.Uid.ToString())] = user;
            if (!string.IsNullOrWhiteSpace(user.Cookie))
            {
                _usersByCookie[user.Cookie] = user;
            }
        }
        foreach (GameRecordRole role in roles)
        {
            var key = GetKey(role, out string accountId);
            if (!_accounts.TryGetValue(key, out GameRecordAccount? account))
            {
                GameRecordUser? user = _usersById.GetValueOrDefault((key.IsHoyolab, accountId));
                account = new GameRecordAccount
                {
                    AccountId = accountId,
                    IsHoyolab = key.IsHoyolab,
                    Nickname = user?.Nickname,
                    AvatarUrl = user?.AvatarUrl,
                    Remark = accountId.Length > 0 ? getRemark(key.IsHoyolab, accountId) : null,
                };
                _accounts.Add(key, account);
            }
            account.Roles.Add(role);
        }
    }


    /// <summary>
    /// 是否登录了多个账号，只有一个时界面不必标出账号。
    /// </summary>
    /// <param name="isHoyolab">只数某个平台的账号；为 null 时两个平台一起数，用于跨游戏的列表。</param>
    /// <returns>有两个及以上账号时为 true。</returns>
    public bool HasMultiple(bool? isHoyolab = null)
    {
        return _accounts.Values.Count(x => isHoyolab is null || x.IsHoyolab == isHoyolab) > 1;
    }


    /// <summary>
    /// 角色所属的账号。
    /// </summary>
    /// <param name="role">游戏角色。</param>
    /// <returns>所属账号；角色不在建立快照时的列表里、账号也未登记时为 null。</returns>
    public GameRecordAccount? Find(GameRecordRole role)
    {
        return _accounts.GetValueOrDefault(GetKey(role, out _));
    }


    /// <summary>
    /// 单个游戏的角色列表里给角色标注的账号名。
    /// </summary>
    /// <param name="role">游戏角色。</param>
    /// <returns>账号名；同平台只登录了一个账号时为 null，不需要标注。</returns>
    public string? GetTag(GameRecordRole role)
    {
        return HasMultiple(IsHoyolabRole(role)) ? Find(role)?.DisplayName : null;
    }


    /// <summary>
    /// 把一批角色按账号分组。账号固定按平台（国服在前）、通行证 ID 从小到大排：
    /// 数据库里的先后会随刷新头像、重新登录改变，不能直接用。
    /// </summary>
    /// <param name="roles">要分组的角色，组内保持传入时的先后。</param>
    /// <returns>账号与它在这批角色里的部分；账号未登记的角色单独成组，账号为只含平台的占位。</returns>
    public List<(GameRecordAccount Account, List<GameRecordRole> Roles)> Group(IEnumerable<GameRecordRole> roles)
    {
        return roles.GroupBy(role => GetKey(role, out _))
            .Select(group => (Account: _accounts.GetValueOrDefault(group.Key) ?? new GameRecordAccount { IsHoyolab = group.Key.IsHoyolab }, Roles: group.ToList()))
            .OrderBy(x => x.Account.IsHoyolab)
            .ThenBy(x => long.TryParse(x.Account.AccountId, out long id) ? id : long.MaxValue)
            .ToList();
    }


    /// <summary>
    /// 角色是否属于国际服（HoYoLAB）账号。
    /// </summary>
    /// <param name="role">游戏角色。</param>
    /// <returns>国际服为 true。</returns>
    public static bool IsHoyolabRole(GameRecordRole role)
    {
        return role.GameBiz?.EndsWith("_global", StringComparison.OrdinalIgnoreCase) ?? false;
    }


    /// <summary>
    /// 角色所属账号的键。先按 Cookie 原文找账号（登录和刷新时两张表写的是同一份），找不到再取 Cookie 里的通行证 ID；
    /// 都没有时用 Cookie 原文当键，至少让同一次登录得到的角色仍在一组。
    /// </summary>
    /// <param name="role">游戏角色。</param>
    /// <param name="accountId">通行证 ID，取不到时为空字符串。</param>
    /// <returns>平台与账号键。</returns>
    private (bool IsHoyolab, string Key) GetKey(GameRecordRole role, out string accountId)
    {
        bool isHoyolab = IsHoyolabRole(role);
        string cookie = role.Cookie ?? "";
        if (_usersByCookie.TryGetValue(cookie, out GameRecordUser? user) && user.IsHoyolab == isHoyolab)
        {
            accountId = user.Uid.ToString();
        }
        else
        {
            accountId = GameRecordClient.GetBbsUidFromCookie(cookie) is string id and not "0" ? id : "";
        }
        return (isHoyolab, accountId.Length > 0 ? accountId : cookie);
    }

}
