using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Data;
using Starward.Features.GameRecord.Account;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace Starward.Features.GameRecord.DailyNote.Notify;

/// <summary>
/// 提醒设置对话框左侧列表里的一个米游社 / HoYoLAB 账号，元素是它名下的角色。便笺提醒与活动提醒共用。
/// </summary>
public sealed partial class DailyNoteNotifyAccountGroup : ObservableCollection<DailyNoteNotifyRoleView>
{

    private DailyNoteNotifyAccountGroup(GameRecordAccount account, IEnumerable<DailyNoteNotifyRoleView> roles) : base(roles)
    {
        Account = account;
    }


    /// <summary>账号，显示在组标题里。</summary>
    public GameRecordAccount Account { get; }


    /// <summary>
    /// 把左侧列表的角色按账号分组。
    /// </summary>
    /// <param name="directory">账号归属快照。</param>
    /// <param name="roles">列表里的角色，组内保持传入时的先后。</param>
    /// <returns>给列表用的分组数据源；两个平台加起来只登录了一个账号时为 null，列表照旧平铺。</returns>
    internal static CollectionViewSource? CreateViewSource(GameRecordAccountDirectory directory, IReadOnlyCollection<DailyNoteNotifyRoleView> roles)
    {
        if (!directory.HasMultiple())
        {
            return null;
        }
        var views = roles.ToDictionary(x => x.Role);
        foreach (DailyNoteNotifyRoleView view in roles)
        {
            view.Indent = new Thickness(GameRecordRoleItem.GroupIndent, 0, 0, 0);
        }
        return new CollectionViewSource
        {
            IsSourceGrouped = true,
            Source = directory.Group(roles.Select(x => x.Role))
                .Select(x => new DailyNoteNotifyAccountGroup(x.Account, x.Roles.Select(role => views[role])))
                .ToList(),
        };
    }

}
