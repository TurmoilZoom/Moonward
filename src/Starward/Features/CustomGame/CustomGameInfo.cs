using Starward.Core;
using System.Text.Json.Serialization;

namespace Starward.Features.CustomGame;

/// <summary>
/// 用户自行添加的游戏。与 <see cref="GameBiz"/> 一一对应：区服值为 <c>custom_{Id}</c>，
/// 沿用现有的按区服保存设置（安装目录、自定义背景、启动参数配置）与游玩时长记录。
/// </summary>
public class CustomGameInfo
{

    /// <summary>
    /// 内部 id（32 位十六进制，不含下划线，可直接拼进 <see cref="GameBiz"/>）。
    /// </summary>
    public string Id { get; set; } = "";


    /// <summary>
    /// 显示名称。
    /// </summary>
    public string Name { get; set; } = "";


    /// <summary>
    /// 可执行文件完整路径。安装目录设置跟着它走（取其所在目录）。
    /// </summary>
    public string ExePath { get; set; } = "";


    /// <summary>
    /// 图标文件名，保存在数据目录 <c>custom_game\icons</c> 下；为空时用程序自带图标。
    /// 每次更换图标都换一个文件名：同一路径的 <c>BitmapImage</c> 会命中 WinUI 的图片缓存，显示旧图。
    /// </summary>
    public string? IconFile { get; set; }


    /// <summary>
    /// 对应的游戏区服（由 <see cref="Id"/> 算出，不存盘）。
    /// 与 <c>CustomGameService.ToGameBiz</c> 相同；不经过它，单元测试才能单独链接本文件。
    /// </summary>
    [JsonIgnore]
    public GameBiz GameBiz => new(GameBiz.CustomPrefix + Id);

}
