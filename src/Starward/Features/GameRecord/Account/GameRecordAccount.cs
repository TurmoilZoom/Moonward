using Starward.Core.GameRecord;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Starward.Features.GameRecord.Account;

/// <summary>
/// 一个已登录的米游社 / HoYoLAB 账号，以及它名下的游戏角色。
/// </summary>
public sealed class GameRecordAccount
{

    /// <summary>通行证 ID；Cookie 里没有、账号表里也查不到时为空字符串。</summary>
    public string AccountId { get; init; } = "";

    /// <summary>是否国际服（HoYoLAB）账号。两个平台的通行证 ID 各自编号，单看 ID 可能重复。</summary>
    public bool IsHoyolab { get; init; }

    /// <summary>米游社 / HoYoLAB 昵称。</summary>
    public string? Nickname { get; init; }

    /// <summary>用户给账号起的备注，没有时为 null。</summary>
    public string? Remark { get; init; }

    /// <summary>米游社 / HoYoLAB 头像地址。</summary>
    public string? AvatarUrl { get; init; }

    /// <summary>该账号名下的角色，保持传入时的先后。</summary>
    public List<GameRecordRole> Roles { get; } = [];


    /// <summary>界面上用来称呼这个账号的名字：备注优先，其次昵称，都没有时用通行证 ID。</summary>
    public string DisplayName => FirstNotEmpty(Remark, Nickname, AccountId) ?? "-";

    /// <summary>只露出前四位的通行证 ID，避免截图时带出完整账号；没有 ID 时为空字符串。</summary>
    public string MaskedAccountId => AccountId.Length > 4 ? $"{AccountId[..4]}****" : AccountId;


    private static string? FirstNotEmpty(params string?[] values) => values.FirstOrDefault(x => !string.IsNullOrWhiteSpace(x));

}
