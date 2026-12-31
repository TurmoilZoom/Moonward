using Microsoft.UI.Xaml.Controls;
using Starward.Core;
using Starward.Core.GameRecord;
using Starward.Features.GameRecord.Account;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace Starward.Features.GameRecord.HomeRole;

/// <summary>
/// 首页便笺、签到卡片里的账号列表。只负责显示与选择，保存与收起弹层由宿主处理。
/// </summary>
public sealed partial class HomeRolePicker : UserControl
{

    /// <summary>
    /// 初始化控件。
    /// </summary>
    public HomeRolePicker()
    {
        this.InitializeComponent();
    }


    /// <summary>
    /// 列表里的角色。
    /// </summary>
    public ObservableCollection<GameRecordRoleItem> Roles { get; } = new();


    /// <summary>
    /// 用户点了某个角色（包括当前角色）。
    /// </summary>
    public event EventHandler<GameRecordRole>? RoleSelected;


    /// <summary>
    /// 换上新的角色列表，并选中当前显示的角色。宿主在弹层打开前调用；顺带按当前语言刷新标题
    /// （不常驻订阅语言消息，免得卡片被换掉后还在已释放的控件上更新绑定）。
    /// </summary>
    /// <param name="roles">当前区服已登录的角色。</param>
    /// <param name="currentUid">卡片当前显示的角色 UID；没有时传 0。</param>
    public void Load(IEnumerable<GameRecordRole> roles, long currentUid)
    {
        this.Bindings.Update();
        Roles.Clear();
        GameRecordAccountDirectory directory = AppConfig.GetService<GameRecordService>().GetAccountDirectory();
        // 同一账号的角色排在一起，先后与工具箱的角色列表一致
        foreach (GameRecordRole role in directory.Group(roles.OrderBy(x => x.Uid)).SelectMany(x => x.Roles))
        {
            Roles.Add(new GameRecordRoleItem(role, directory.GetTag(role)));
        }
        // 有账号标签时加宽：默认昵称形如「米游社用户12345678」，截断后各个账号看起来一样
        Grid_Root.Width = Roles.Any(x => x.AccountTag.Length > 0) ? 340 : 280;
        ListView_Roles.SelectedItem = Roles.FirstOrDefault(x => x.Role.Uid == currentUid);
    }


    private void ListView_Roles_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is GameRecordRoleItem item)
        {
            RoleSelected?.Invoke(this, item.Role);
        }
    }


    /// <summary>
    /// 角色头像地址；接口没给头像时按区服用米游社 / HoYoLAB 图标代替（同战绩页）。
    /// </summary>
    /// <param name="headIcon">角色头像地址。</param>
    /// <param name="gameBiz">角色所属区服。</param>
    /// <returns>可直接给图片控件用的地址。</returns>
    public static string GetAvatarUrl(string? headIcon, string? gameBiz)
    {
        if (!string.IsNullOrWhiteSpace(headIcon))
        {
            return headIcon;
        }
        GameBiz biz = gameBiz;
        return $"ms-appx:///Assets/Image/icon_{(biz.IsGlobalServer() ? "hoyolab" : "hyperion")}.png";
    }

}
