using Starward.Core;

namespace Starward.Features.CustomGame;

/// <summary>
/// 用户自行添加的游戏。与 <see cref="GameBiz"/> 一一对应：区服值为 <c>custom_{Id}</c>，
/// 沿用现有的按区服保存设置（安装目录、背景、启动参数）与游玩时长记录。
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
    /// 可执行文件完整路径。
    /// </summary>
    public string ExePath { get; set; } = "";


    /// <summary>
    /// 图标文件名，保存在数据目录 <c>custom_game\icons</c> 下；为空时用程序自带图标。
    /// </summary>
    public string? IconFile { get; set; }


    /// <summary>
    /// 背景文件名，保存在数据目录 <c>bg</c> 下（与官方背景同一目录，走同一套解析）。为空时不改背景。
    /// </summary>
    public string? BackgroundFile { get; set; }


    /// <summary>
    /// 启动参数。
    /// </summary>
    public string? Arguments { get; set; }


    /// <summary>
    /// 工作目录；为空时用可执行文件所在目录。
    /// </summary>
    public string? WorkingDirectory { get; set; }


    /// <summary>
    /// 对应的游戏区服。
    /// </summary>
    public GameBiz GameBiz => CustomGameService.ToGameBiz(Id);

}

