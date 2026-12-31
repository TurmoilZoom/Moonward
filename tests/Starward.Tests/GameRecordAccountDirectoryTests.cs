using Starward.Core.GameRecord;
using Starward.Features.GameRecord.Account;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Starward.Tests;

public class GameRecordAccountDirectoryTests
{

    private static GameRecordUser User(long uid, string cookie, bool isHoyolab = false) => new() { Uid = uid, IsHoyolab = isHoyolab, Nickname = $"user{uid}", Cookie = cookie };

    private static GameRecordRole Role(long uid, string biz, string cookie) => new() { Uid = uid, GameBiz = biz, Nickname = $"role{uid}", Cookie = cookie };

    private static GameRecordAccountDirectory Create(GameRecordUser[] users, GameRecordRole[] roles, Dictionary<(bool, string), string>? remarks = null)
        => new(users, roles, (isHoyolab, id) => remarks?.GetValueOrDefault((isHoyolab, id)));


    [Fact]
    public void Group_KeepsRolesOfOneAccountTogether_AndOrdersAccountsById()
    {
        GameRecordRole[] roles =
        [
            Role(500, "hk4e_cn", "ltuid=20001;t=b"),
            Role(100, "hk4e_cn", "ltuid=10001;t=a"),
            Role(101, "hkrpg_cn", "ltuid=10001;t=a"),
        ];
        var directory = Create([User(20001, "ltuid=20001;t=b"), User(10001, "ltuid=10001;t=a")], roles);

        var groups = directory.Group(roles);

        Assert.Equal(["10001", "20001"], groups.Select(x => x.Account.AccountId));
        Assert.Equal([100L, 101L], groups[0].Roles.Select(x => x.Uid));
        Assert.Equal([500L], groups[1].Roles.Select(x => x.Uid));
    }


    [Fact]
    public void Group_OnlyContainsGivenRoles_WhileAccountKnowsAllOfThem()
    {
        GameRecordRole[] roles = [Role(100, "hk4e_cn", "ltuid=10001"), Role(101, "hkrpg_cn", "ltuid=10001")];
        var group = Assert.Single(Create([], roles).Group([roles[0]]));

        Assert.Equal([roles[0]], group.Roles);
        // 退出账号要删掉其他游戏的角色
        Assert.Equal(roles, group.Account.Roles);
    }


    [Fact]
    public void StaleCookie_StillBelongsToSameAccount()
    {
        // 重新登录后接口没再返回的角色仍留着旧 Cookie，按通行证 ID 归到同一个账号
        GameRecordRole[] roles = [Role(100, "hk4e_cn", "ltuid_v2=10001;ltoken_v2=new"), Role(101, "bh3_cn", "ltuid_v2=10001;ltoken_v2=old")];
        var directory = Create([User(10001, "ltuid_v2=10001;ltoken_v2=new")], roles);

        Assert.False(directory.HasMultiple());
        Assert.Same(directory.Find(roles[0]), directory.Find(roles[1]));
        Assert.Equal("user10001", directory.Find(roles[1])!.Nickname);
    }


    [Fact]
    public void CookieWithoutAccountId_UsesUserSavedWithSameCookie()
    {
        GameRecordRole role = Role(100, "hk4e_cn", "cookie_token=x");

        Assert.Equal("10001", Create([User(10001, "cookie_token=x")], [role]).Find(role)!.AccountId);
        // 账号表里也没有时不报错，只是没有 ID 和备注
        GameRecordAccount unknown = Create([], [role]).Find(role)!;
        Assert.Equal("", unknown.AccountId);
        Assert.Equal("-", unknown.DisplayName);
    }


    [Fact]
    public void SameIdOnBothPlatforms_AreDifferentAccounts()
    {
        GameRecordRole cn = Role(100, "hk4e_cn", "ltuid=10001;p=cn");
        GameRecordRole global = Role(600, "hk4e_global", "ltuid=10001;p=os");
        var directory = Create([User(10001, "ltuid=10001;p=cn"), User(10001, "ltuid=10001;p=os", isHoyolab: true)], [global, cn],
                               new() { [(true, "10001")] = "国际服" });

        Assert.Equal([false, true], directory.Group([global, cn]).Select(x => x.Account.IsHoyolab));
        Assert.Equal("user10001", directory.Find(cn)!.DisplayName);
        Assert.Equal("国际服", directory.Find(global)!.DisplayName);
        // 跨游戏列表里是两个账号，单个游戏的列表里各自只有一个
        Assert.True(directory.HasMultiple());
        Assert.False(directory.HasMultiple(isHoyolab: false));
        Assert.Null(directory.GetTag(cn));
    }


    [Fact]
    public void Tag_PrefersRemark_AndOnlyShowsWithMultipleAccounts()
    {
        GameRecordRole main = Role(100, "hk4e_cn", "ltuid=10001");
        GameRecordRole alt = Role(500, "hkrpg_cn", "ltuid=20001");
        GameRecordUser[] users = [User(10001, "ltuid=10001"), User(20001, "ltuid=20001")];
        var remarks = new Dictionary<(bool, string), string> { [(false, "10001")] = "大号" };

        Assert.Equal("大号", Create(users, [main, alt], remarks).GetTag(main));
        Assert.Equal("user20001", Create(users, [main, alt], remarks).GetTag(alt));
        Assert.Null(Create(users, [main], remarks).GetTag(main));
    }


    [Theory]
    [InlineData("123456789", "1234****")]
    [InlineData("1234", "1234")]
    [InlineData("", "")]
    public void MaskedAccountId_ShowsFirstFourDigits(string id, string expected)
    {
        Assert.Equal(expected, new GameRecordAccount { AccountId = id }.MaskedAccountId);
    }

}
