using Microsoft.UI.Xaml.Controls;
using Starward.Language;

namespace Starward.Features.GameRecord.Account;

/// <summary>
/// 角色列表按账号分组时的组标题，只负责显示。
/// </summary>
public sealed partial class GameRecordAccountHeader : UserControl
{

    /// <summary>
    /// 初始化控件。
    /// </summary>
    public GameRecordAccountHeader()
    {
        this.InitializeComponent();
    }


    /// <summary>要显示的账号。列表滚动时组标题会被复用，换账号后整体刷新。</summary>
    public GameRecordAccount? Account
    {
        get;
        set
        {
            field = value;
            this.Bindings.Update();
        }
    }


    /// <summary>账号名：备注优先，其次昵称、通行证 ID。</summary>
    public string AccountName => Account?.DisplayName ?? "";


    /// <summary>第二行：设了备注时带上原昵称，再加部分隐藏的通行证 ID。</summary>
    public string Description
    {
        get
        {
            if (Account is null)
            {
                return "";
            }
            // 通行证 {0}
            string id = Account.MaskedAccountId.Length > 0 ? string.Format(Lang.GameRecordAccount_AccountId, Account.MaskedAccountId) : "";
            if (string.IsNullOrWhiteSpace(Account.Remark) || string.IsNullOrWhiteSpace(Account.Nickname))
            {
                return id;
            }
            return id.Length > 0 ? $"{Account.Nickname} · {id}" : Account.Nickname;
        }
    }


    /// <summary>头像地址；没有头像时用平台图标代替。</summary>
    public string AvatarUrl => !string.IsNullOrWhiteSpace(Account?.AvatarUrl)
        ? Account.AvatarUrl
        : $"ms-appx:///Assets/Image/icon_{(Account?.IsHoyolab is true ? "hoyolab" : "hyperion")}.png";

}
