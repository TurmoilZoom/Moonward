using CommunityToolkit.Mvvm.ComponentModel;
using Starward.Core;
using Starward.Core.HoYoPlay;
using System.Collections.Generic;
using System.Linq;


namespace Starward.Features.GameSelector;

/// <summary>
/// 游戏选择面板里的一张卡片。
/// <para>
/// 用 <see cref="ObservableObject"/>：自定义游戏的封面是本地文件，视频背景的首帧要等解码器出图后
/// 再补上，<c>x:Bind ... Mode=OneWay</c> 靠属性变更通知刷新。
/// </para>
/// </summary>
public partial class GameBizDisplay : ObservableObject
{

    public GameInfo GameInfo { get; set; }


    public List<GameBizIcon> Servers { get; set; } = new();


    /// <summary>
    /// 游戏尚未上线、处于预约状态：卡片显示预约标识，不提供区服选择，点击打开预约详情页
    /// </summary>
    public bool IsReservation => GameInfo?.DisplayStatus is GameInfoDisplayStatus.LAUNCHER_GAME_DISPLAY_STATUS_RESERVATION_ENABLED;


    /// <summary>
    /// 用户自行添加的游戏：卡片只有自己这一个「区服」，不弹区服菜单，右键菜单里提供删除。
    /// </summary>
    public bool IsCustom => GameInfo?.GameBiz.IsCustom ?? false;


    /// <summary>
    /// 卡片对应的游戏（用于与当前游戏比对）。自定义游戏的 <see cref="GameBiz.Game"/> 都是 <c>custom</c>，
    /// 必须按完整区服值区分，否则所有自定义游戏都会被当成同一张卡片。
    /// </summary>
    public GameBiz GameBiz => GameInfo?.GameBiz ?? GameBiz.None;


    /// <summary>
    /// 悬停时是否显示「选择区服」提示。自定义游戏与预约中的游戏都没有区服菜单。
    /// </summary>
    public bool ShowServerHint => !IsReservation && !IsCustom;


    /// <summary>
    /// 卡片背景与图标是否走本地 <see cref="Microsoft.UI.Xaml.Media.ImageSource"/>（自定义游戏），
    /// 而不是官方的远程链接 + <see cref="Controls.CachedImage"/>。
    /// <para>
    /// 自定义游戏的素材都在数据目录里，路径常含中文：经 <c>file:///</c> 转义后 WinUI 解不出来，
    /// 必须直接给 <see cref="Microsoft.UI.Xaml.Media.Imaging.BitmapImage"/> 的绝对路径。
    /// </para>
    /// </summary>
    public bool UseLocalImages => IsCustom;


    /// <summary>
    /// 自定义游戏卡片的背景（用户设的图片，或视频的首帧）。为空时卡片退回图标底色。
    /// </summary>
    public Microsoft.UI.Xaml.Media.ImageSource? LocalCoverSource
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                OnPropertyChanged(nameof(ShowIconAsCover));
            }
        }
    }


    /// <summary>
    /// 自定义游戏还没设背景（或视频首帧还没生成）时，卡片用图标本身铺底，避免整块空白。
    /// </summary>
    public bool ShowIconAsCover => IsCustom && LocalCoverSource is null;


    /// <summary>
    /// 自定义游戏卡片悬停层里的图标。
    /// </summary>
    public Microsoft.UI.Xaml.Media.ImageSource? LocalIconSource => Servers.FirstOrDefault()?.GameIconSource;


    /// <summary>
    /// 背景文件完整路径，供异步生成视频首帧时用。
    /// </summary>
    public string? CoverFile { get; private init; }


    /// <summary>
    /// 由自定义游戏合成一张卡片：背景用用户设的图（视频用首帧），没有时退回图标，名称来自本地数据，没有区服可选。
    /// </summary>
    /// <param name="icon">该自定义游戏对应的图标项。</param>
    /// <param name="coverFile">背景文件完整路径（图片或视频）；未设置时为 <see langword="null"/>。</param>
    /// <param name="coverSource">背景图片来源；视频在首帧生成前为空。</param>
    /// <returns>只含一个区服的卡片。</returns>
    public static GameBizDisplay FromCustomGame(GameBizIcon icon, string? coverFile, Microsoft.UI.Xaml.Media.ImageSource? coverSource)
    {
        GameInfo info = new()
        {
            Id = icon.GameId.Id,
            GameBiz = icon.GameBiz,
            DisplayStatus = GameInfoDisplayStatus.LAUNCHER_GAME_DISPLAY_STATUS_AVAILABLE,
            Display = new GameInfoDisplay
            {
                Name = icon.GameName,
                Title = icon.GameName,
                // 官方卡片的这几个字段都走远程链接，自定义游戏一律留空，由本地属性提供
                Icon = new GameImage { Url = "" },
                Background = null,
                Thumbnail = null,
                Logo = null,
            },
        };
        return new GameBizDisplay
        {
            GameInfo = info,
            Servers = [icon],
            CoverFile = coverFile,
            LocalCoverSource = coverSource,
        };
    }

}
