using CommunityToolkit.Mvvm.ComponentModel;
using Starward.Core;
using Starward.Language;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Text;

namespace Starward.Features.GameLauncher;

/// <summary>
/// 命令行参数预设分类（展示分组）。
/// </summary>
public enum GameCommandLineArgumentCategory
{
    Display,
    Resolution,
    Graphics,
    Other,
    BetterGI,
    OneDragon,
    March7th,
    StarRailOneDragon,
    MaaPetit,
}


/// <summary>
/// 单条可勾选的命令行参数预设（含可选取值）。
/// 常用项来自 Unity Standalone Player 文档及社区/开源启动器常见用法。
/// </summary>
public sealed class GameCommandLineArgumentOption : ObservableObject
{

    public GameCommandLineArgumentOption(
        string id,
        string key,
        GameCommandLineArgumentCategory category,
        string? exclusiveGroup = null,
        bool hasValue = false,
        string? defaultValue = null,
        string? alternateKey = null,
        bool valueOptional = false,
        bool consumeRemainingValues = false,
        bool compactEditor = false)
    {
        Id = id;
        Key = key;
        AlternateKey = alternateKey;
        Category = category;
        ExclusiveGroup = exclusiveGroup;
        HasValue = hasValue;
        DefaultValue = defaultValue;
        ValueOptional = valueOptional;
        ConsumeRemainingValues = consumeRemainingValues;
        CompactEditor = compactEditor;
        Value = defaultValue ?? "";
    }


    /// <summary>内部标识，稳定不变。</summary>
    public string Id { get; }

    /// <summary>写入命令行的主开关/键（如 <c>-popupwindow</c> 或 <c>-screen-width</c>）。</summary>
    public string Key { get; }

    /// <summary>解析时额外识别的等价键（如 <c>-force-d3d12</c> 与 <c>-use-d3d12</c>）。</summary>
    public string? AlternateKey { get; }

    public GameCommandLineArgumentCategory Category { get; }

    /// <summary>互斥组名；同组内勾选一项时取消其他项。</summary>
    public string? ExclusiveGroup { get; }

    /// <summary>是否需要附加取值（如分辨率宽高、BetterGI 配置名）。</summary>
    public bool HasValue { get; }

    public string? DefaultValue { get; }

    /// <summary>取值可省略（如 <c>startOneDragon</c> 不带配置名）。空值时仍写入开关本身。</summary>
    public bool ValueOptional { get; }

    /// <summary>
    /// 解析时吞掉后续所有非预设键的 token，作为空格分隔的取值（调度器配置组名）。
    /// </summary>
    public bool ConsumeRemainingValues { get; }

    /// <summary>窄输入框（分辨率宽高、显示器序号、一条龙实例/关机秒数）。</summary>
    public bool CompactEditor { get; }

    /// <summary>
    /// 是否在 UI 中显示取值编辑框。窗口化/全屏等取值由选项本身固定，不展示。
    /// </summary>
    public bool ShowValueEditor => ShowCompactValueEditor || ShowWideValueEditor;

    /// <summary>窄输入框（分辨率宽高、显示器序号、一条龙 <c>-i</c>/<c>-s</c>）。</summary>
    public bool ShowCompactValueEditor => HasValue && CompactEditor;

    /// <summary>宽输入框（BetterGI 配置名 / 配置组名、MaaPetit 配置名）。带默认值的非窄输入项取值固定，不展示。</summary>
    public bool ShowWideValueEditor => HasValue && !CompactEditor && DefaultValue is null;

    /// <summary>取值是单个名称（BetterGI / MaaPetit 配置名）：可能含空格，写入命令行时要加引号，否则会被拆成多个参数。</summary>
    private bool IsNameValue => ShowWideValueEditor && !ConsumeRemainingValues;


    /// <summary>展示标题（本地化）。</summary>
    public string Title => Id switch
    {
        "windowed" => Lang.CmdArg_Windowed,
        "fullscreen" => Lang.CmdArg_Fullscreen,
        "popupwindow" => Lang.CmdArg_PopupWindow,
        "window_mode_exclusive" => Lang.CmdArg_WindowModeExclusive,
        "window_mode_borderless" => Lang.CmdArg_WindowModeBorderless,
        "screen_width" => Lang.CmdArg_ScreenWidth,
        "screen_height" => Lang.CmdArg_ScreenHeight,
        "monitor" => Lang.CmdArg_Monitor,
        "force_d3d11" => Lang.CmdArg_ForceD3D11,
        "force_d3d12" => Lang.CmdArg_ForceD3D12,
        "force_vulkan" => Lang.CmdArg_ForceVulkan,
        "force_low_power" => Lang.CmdArg_ForceLowPowerDevice,
        "force_gfx_direct" => Lang.CmdArg_ForceGfxDirect,
        "nolog" => Lang.CmdArg_NoLog,
        "single_instance" => Lang.CmdArg_SingleInstance,
        "bettergi_start" => Lang.CmdArg_BetterGI_Start,
        "bettergi_onedragon" => Lang.CmdArg_BetterGI_OneDragon,
        "bettergi_groups" => Lang.CmdArg_BetterGI_Groups,
        "bettergi_taskprogress" => Lang.CmdArg_BetterGI_TaskProgress,
        "onedragon_run" => Lang.CmdArg_OneDragon_Run,
        "onedragon_close_game" => Lang.CmdArg_OneDragon_CloseGame,
        "onedragon_shutdown" => Lang.CmdArg_OneDragon_Shutdown,
        "onedragon_instance" => Lang.CmdArg_OneDragon_Instance,
        "onedragon_hibernate" => Lang.CmdArg_OneDragon_Hibernate,
        "onedragon_sleep" => Lang.CmdArg_OneDragon_Sleep,
        "maapetit_autostart" => Lang.CmdArg_MaaPetit_Autostart,
        "maapetit_instance" => Lang.CmdArg_MaaPetit_Instance,
        "maapetit_quit" => Lang.CmdArg_MaaPetit_Quit,
        "m7a_main" => Lang.CmdArg_March7th_Main,
        "m7a_routine" => Lang.CmdArg_March7th_Routine,
        "m7a_daily" => Lang.CmdArg_March7th_Daily,
        "m7a_power" => Lang.CmdArg_March7th_Power,
        "m7a_fight" => Lang.CmdArg_March7th_Fight,
        "m7a_universe" => Lang.CmdArg_March7th_Universe,
        "m7a_forgottenhall" => Lang.CmdArg_March7th_ForgottenHall,
        "m7a_purefiction" => Lang.CmdArg_March7th_PureFiction,
        "m7a_apocalyptic" => Lang.CmdArg_March7th_Apocalyptic,
        "m7a_redemption" => Lang.CmdArg_March7th_Redemption,
        "m7a_currencywars" => Lang.CmdArg_March7th_CurrencyWars,
        "m7a_currencywarsloop" => Lang.CmdArg_March7th_CurrencyWarsLoop,
        "m7a_currencywarstemp" => Lang.CmdArg_March7th_CurrencyWarsTemp,
        "m7a_divergent" => Lang.CmdArg_March7th_Divergent,
        "m7a_divergentloop" => Lang.CmdArg_March7th_DivergentLoop,
        "m7a_divergenttemp" => Lang.CmdArg_March7th_DivergentTemp,
        "m7a_unknowable" => Lang.CmdArg_March7th_Unknowable,
        "m7a_unknowabletemp" => Lang.CmdArg_March7th_UnknowableTemp,
        "m7a_dreamland" => Lang.CmdArg_March7th_Dreamland,
        "m7a_kitchen" => Lang.CmdArg_March7th_Kitchen,
        "m7a_character_export" => Lang.CmdArg_March7th_CharacterExport,
        "m7a_preset_sync" => Lang.CmdArg_March7th_PresetSync,
        "m7a_game" => Lang.CmdArg_March7th_Game,
        "m7a_game_update" => Lang.CmdArg_March7th_GameUpdate,
        "m7a_game_pre_download" => Lang.CmdArg_March7th_GamePreDownload,
        "m7a_app_update" => Lang.CmdArg_March7th_AppUpdate,
        "m7a_universe_gui" => Lang.CmdArg_March7th_UniverseGui,
        "m7a_fight_gui" => Lang.CmdArg_March7th_FightGui,
        "m7a_universe_update" => Lang.CmdArg_March7th_UniverseUpdate,
        "m7a_fight_update" => Lang.CmdArg_March7th_FightUpdate,
        "m7a_mobileui_update" => Lang.CmdArg_March7th_MobileUiUpdate,
        "m7a_notify" => Lang.CmdArg_March7th_Notify,
        "m7a_screen_test" => Lang.CmdArg_March7th_ScreenTest,
        _ => Id,
    };


    /// <summary>说明文字（本地化）。</summary>
    public string Description => Id switch
    {
        "windowed" => Lang.CmdArg_Windowed_Desc,
        "fullscreen" => Lang.CmdArg_Fullscreen_Desc,
        "popupwindow" => Lang.CmdArg_PopupWindow_Desc,
        "window_mode_exclusive" => Lang.CmdArg_WindowModeExclusive_Desc,
        "window_mode_borderless" => Lang.CmdArg_WindowModeBorderless_Desc,
        "screen_width" => Lang.CmdArg_ScreenWidth_Desc,
        "screen_height" => Lang.CmdArg_ScreenHeight_Desc,
        "monitor" => Lang.CmdArg_Monitor_Desc,
        "force_d3d11" => Lang.CmdArg_ForceD3D11_Desc,
        "force_d3d12" => Lang.CmdArg_ForceD3D12_Desc,
        "force_vulkan" => Lang.CmdArg_ForceVulkan_Desc,
        "force_low_power" => Lang.CmdArg_ForceLowPowerDevice_Desc,
        "force_gfx_direct" => Lang.CmdArg_ForceGfxDirect_Desc,
        "nolog" => Lang.CmdArg_NoLog_Desc,
        "single_instance" => Lang.CmdArg_SingleInstance_Desc,
        "bettergi_start" => Lang.CmdArg_BetterGI_Start_Desc,
        "bettergi_onedragon" => Lang.CmdArg_BetterGI_OneDragon_Desc,
        "bettergi_groups" => Lang.CmdArg_BetterGI_Groups_Desc,
        "bettergi_taskprogress" => Lang.CmdArg_BetterGI_TaskProgress_Desc,
        "onedragon_run" => Lang.CmdArg_OneDragon_Run_Desc,
        "onedragon_close_game" => Lang.CmdArg_OneDragon_CloseGame_Desc,
        "onedragon_shutdown" => Lang.CmdArg_OneDragon_Shutdown_Desc,
        "onedragon_instance" => Lang.CmdArg_OneDragon_Instance_Desc,
        "onedragon_hibernate" => Lang.CmdArg_OneDragon_Hibernate_Desc,
        "onedragon_sleep" => Lang.CmdArg_OneDragon_Sleep_Desc,
        "maapetit_autostart" => Lang.CmdArg_MaaPetit_Autostart_Desc,
        "maapetit_instance" => Lang.CmdArg_MaaPetit_Instance_Desc,
        "maapetit_quit" => Lang.CmdArg_MaaPetit_Quit_Desc,
        _ => "",
    };


    /// <summary>是否有说明文字（三月七任务名无描述，避免空行占位）。</summary>
    public bool HasDescription => !string.IsNullOrEmpty(Description);


    /// <summary>取值输入框占位（宽高用默认值；BetterGI 用说明性占位）。</summary>
    public string? ValuePlaceholder => Id switch
    {
        "bettergi_onedragon" => Lang.CmdArg_BetterGI_OneDragon_Placeholder,
        "bettergi_groups" => Lang.CmdArg_BetterGI_Groups_Placeholder,
        "bettergi_taskprogress" => Lang.CmdArg_BetterGI_TaskProgress_Placeholder,
        "onedragon_instance" => Lang.CmdArg_OneDragon_Instance_Placeholder,
        "maapetit_instance" => Lang.CmdArg_MaaPetit_Instance_Placeholder,
        _ => DefaultValue,
    };


    /// <summary>分类标题（本地化）。</summary>
    public string CategoryTitle => Category switch
    {
        GameCommandLineArgumentCategory.Display => Lang.CmdArg_Category_Display,
        GameCommandLineArgumentCategory.Resolution => Lang.CmdArg_Category_Resolution,
        GameCommandLineArgumentCategory.Graphics => Lang.CmdArg_Category_Graphics,
        GameCommandLineArgumentCategory.BetterGI => Lang.CmdArg_Category_BetterGI,
        GameCommandLineArgumentCategory.OneDragon => Lang.CmdArg_Category_OneDragon,
        GameCommandLineArgumentCategory.March7th => Lang.CmdArg_Category_March7th,
        GameCommandLineArgumentCategory.StarRailOneDragon => Lang.CmdArg_Category_StarRailOneDragon,
        GameCommandLineArgumentCategory.MaaPetit => Lang.CmdArg_Category_MaaPetit,
        _ => Lang.CmdArg_Category_Other,
    };


    /// <summary>展示用参数片段预览（不含用户取值时用占位）。</summary>
    public string TokenPreview
    {
        get
        {
            if (!HasValue)
            {
                return Key;
            }
            if (string.IsNullOrWhiteSpace(Value))
            {
                if (ValueOptional || ConsumeRemainingValues)
                {
                    return Key;
                }
                string fallback = DefaultValue ?? "…";
                return $"{Key} {fallback}";
            }
            return $"{Key} {FormatValue(Value)}";
        }
    }


    /// <summary>是否勾选该预设。</summary>
    public bool IsSelected
    {
        get;
        set => SetProperty(ref field, value);
    }


    /// <summary>
    /// 是否允许用户操作。由应用全局管理的项（如绝区零 DX12 的 <c>-use-d3d12</c>）为 false。
    /// </summary>
    public bool IsEnabled
    {
        get;
        set => SetProperty(ref field, value);
    } = true;


    /// <summary>
    /// 是否写入组合后的命令行字符串。
    /// 全局已由启动流程附加的参数（如 <c>-use-d3d12</c>）为 false，仅用于列表展示同步。
    /// </summary>
    public bool IncludeInBuild { get; set; } = true;


    /// <summary>取值型参数的当前值（宽高、显示器序号等）。</summary>
    public string Value
    {
        get;
        set
        {
            if (SetProperty(ref field, value ?? ""))
            {
                OnPropertyChanged(nameof(TokenPreview));
            }
        }
    } = "";


    /// <summary>
    /// 生成写入命令行的片段；未勾选或不参与组合时返回 null。
    /// 固定取值选项始终使用 <see cref="DefaultValue"/>，避免误改。
    /// </summary>
    public string? ToArgumentFragment()
    {
        if (!IsSelected || !IncludeInBuild)
        {
            return null;
        }
        if (!HasValue)
        {
            return Key;
        }
        string v = ShowValueEditor
            ? (string.IsNullOrWhiteSpace(Value) ? (DefaultValue ?? "") : Value.Trim())
            : (DefaultValue ?? Value?.Trim() ?? "");
        if (string.IsNullOrEmpty(v))
        {
            // 可选取值未填时仍写出开关本身（BetterGI startOneDragon、一条龙 -s）
            return ValueOptional || ConsumeRemainingValues ? Key : null;
        }
        return $"{Key} {FormatValue(v)}";
    }


    /// <summary>
    /// 用命令行里解析出的 token 设置取值；名称类取值去掉包裹的引号，写回时按需重新加上。
    /// </summary>
    /// <param name="token">紧跟在键后面的 token，可能带引号。</param>
    public void SetValueFromToken(string token)
    {
        bool quoted = IsNameValue && token.Length > 2 && token[0] is '"' && token.IndexOf('"', 1) == token.Length - 1;
        Value = quoted ? token[1..^1] : token;
    }


    /// <summary>
    /// 把取值转成写入命令行的形式：名称类取值含空格时加引号；用户已自己写了引号的保持原样。
    /// </summary>
    private string FormatValue(string value)
    {
        value = value.Trim();
        return IsNameValue && value.Any(char.IsWhiteSpace) && !value.Contains('"') ? $"\"{value}\"" : value;
    }


    public bool MatchesKey(string token)
    {
        return token.Equals(Key, StringComparison.OrdinalIgnoreCase)
            || (!string.IsNullOrEmpty(AlternateKey) && token.Equals(AlternateKey, StringComparison.OrdinalIgnoreCase));
    }

}


/// <summary>
/// 命令行参数预设分组，供列表绑定。
/// </summary>
public sealed class GameCommandLineArgumentGroup
{
    public string Title { get; set; } = "";

    public ObservableCollection<GameCommandLineArgumentOption> Options { get; set; } = new();
}


/// <summary>
/// Unity / 米哈游 PC 客户端常用启动参数，以及按游戏过滤的社区工具命令：预设目录、解析与组合。
/// 参考 Unity Standalone Player 命令行参数文档、社区启动器常见开关；
/// BetterGI（原神 hk4e：start / startOneDragon / --startGroups / --TaskProgress）、
/// 绝区零一条龙（nap：-o / -c / -s / --hibernate / --sleep / -i）、
/// 星穹铁道一条龙（hkrpg：-o / -c / -s / -i）与三月七小助手（hkrpg：位置参数 TASK）、
/// MaaPetit（星布谷地 hyg：--autostart / -i / -q）。
/// 工具分组按 <see cref="GameBiz.Game"/> 过滤，只生成当前游戏对应的分组。
/// 显示与分辨率类预设统一在「启动参数配置」中管理（游戏设置页不再重复提供）。
/// </summary>
public static class GameCommandLineArgumentHelper
{

    /// <summary>
    /// 三月七小助手位置参数 TASK（源码 <c>AVAILABLE_TASKS</c>）。显示名走 Lang.CmdArg_March7th_*。
    /// </summary>
    private static readonly (string Id, string Key)[] March7thTasks =
    [
        ("m7a_main", "main"),
        ("m7a_routine", "routine"),
        ("m7a_daily", "daily"),
        ("m7a_power", "power"),
        ("m7a_fight", "fight"),
        ("m7a_universe", "universe"),
        ("m7a_forgottenhall", "forgottenhall"),
        ("m7a_purefiction", "purefiction"),
        ("m7a_apocalyptic", "apocalyptic"),
        ("m7a_redemption", "redemption"),
        ("m7a_currencywars", "currencywars"),
        ("m7a_currencywarsloop", "currencywarsloop"),
        ("m7a_currencywarstemp", "currencywarstemp"),
        ("m7a_divergent", "divergent"),
        ("m7a_divergentloop", "divergentloop"),
        ("m7a_divergenttemp", "divergenttemp"),
        ("m7a_unknowable", "unknowable"),
        ("m7a_unknowabletemp", "unknowabletemp"),
        ("m7a_dreamland", "dreamland"),
        ("m7a_kitchen", "kitchen"),
        ("m7a_game", "game"),
        ("m7a_game_update", "game_update"),
        ("m7a_game_pre_download", "game_pre_download"),
        ("m7a_app_update", "app_update"),
        ("m7a_universe_gui", "universe_gui"),
        ("m7a_fight_gui", "fight_gui"),
        ("m7a_universe_update", "universe_update"),
        ("m7a_fight_update", "fight_update"),
        ("m7a_mobileui_update", "mobileui_update"),
        ("m7a_character_export", "character_export"),
        ("m7a_preset_sync", "preset_sync"),
        ("m7a_notify", "notify"),
        ("m7a_screen_test", "screen_test"),
    ];


    /// <summary>
    /// 创建一套新的可编辑预设（每次打开选择面板时按当前游戏新建，避免跨配置串状态）。
    /// 社区工具参数只生成 <paramref name="gameBiz"/> 对应的分组；Unity 通用项始终包含。
    /// </summary>
    public static List<GameCommandLineArgumentOption> CreateOptions(GameBiz gameBiz)
    {
        var list = new List<GameCommandLineArgumentOption>();

        if (gameBiz.Game is GameBiz.hk4e)
        {
            // BetterGI 命令行（官方文档：start / startOneDragon / --startGroups / --TaskProgress，四者互斥）
            // 用于自定义启动程序指向 BetterGI.exe 时；组合时会写在最前，以免 BGI 把 Unity 参数当成动作。
            list.Add(new("bettergi_start", "start", GameCommandLineArgumentCategory.BetterGI, exclusiveGroup: "bettergi"));
            list.Add(new("bettergi_onedragon", "startOneDragon", GameCommandLineArgumentCategory.BetterGI, exclusiveGroup: "bettergi", hasValue: true, alternateKey: "--startOneDragon", valueOptional: true));
            list.Add(new("bettergi_groups", "--startGroups", GameCommandLineArgumentCategory.BetterGI, exclusiveGroup: "bettergi", hasValue: true, consumeRemainingValues: true));
            list.Add(new("bettergi_taskprogress", "--TaskProgress", GameCommandLineArgumentCategory.BetterGI, exclusiveGroup: "bettergi", hasValue: true, consumeRemainingValues: true));
        }
        else if (gameBiz.Game is GameBiz.nap)
        {
            AddOneDragonOptions(list, GameCommandLineArgumentCategory.OneDragon, supportsSleep: true);
        }
        else if (gameBiz.Game is GameBiz.hkrpg)
        {
            // 星穹铁道一条龙与绝区零共用同一套启动器，但 v4.0.3 还没有 --hibernate / --sleep，传了会报错退出。
            // 只有四项，排在三月七的长列表前面，两组都容易找到
            AddOneDragonOptions(list, GameCommandLineArgumentCategory.StarRailOneDragon, supportsSleep: false);

            // 三月七小助手（March7th Assistant.exe，位置参数 TASK 单选互斥）
            foreach ((string id, string key) in March7thTasks)
            {
                list.Add(new(id, key, GameCommandLineArgumentCategory.March7th, exclusiveGroup: "march7th"));
            }
        }
        else if (gameBiz.Game is GameBiz.hyg)
        {
            // MaaPetit（MaaPetit.exe，可组合；-i 与 -q 只在 --autostart 时起作用）
            list.Add(new("maapetit_autostart", "--autostart", GameCommandLineArgumentCategory.MaaPetit));
            list.Add(new("maapetit_instance", "-i", GameCommandLineArgumentCategory.MaaPetit, hasValue: true, alternateKey: "--instance"));
            list.Add(new("maapetit_quit", "-q", GameCommandLineArgumentCategory.MaaPetit, alternateKey: "--quit-after-run"));
        }

        // 显示模式（互斥）
        list.Add(new("windowed", "-screen-fullscreen", GameCommandLineArgumentCategory.Display, exclusiveGroup: "display", hasValue: true, defaultValue: "0"));
        list.Add(new("fullscreen", "-screen-fullscreen", GameCommandLineArgumentCategory.Display, exclusiveGroup: "display", hasValue: true, defaultValue: "1"));
        list.Add(new("popupwindow", "-popupwindow", GameCommandLineArgumentCategory.Display, exclusiveGroup: "display"));
        list.Add(new("window_mode_exclusive", "-window-mode", GameCommandLineArgumentCategory.Display, exclusiveGroup: "display", hasValue: true, defaultValue: "exclusive"));
        list.Add(new("window_mode_borderless", "-window-mode", GameCommandLineArgumentCategory.Display, exclusiveGroup: "display", hasValue: true, defaultValue: "borderless"));

        // 分辨率 / 显示器
        list.Add(new("screen_width", "-screen-width", GameCommandLineArgumentCategory.Resolution, hasValue: true, defaultValue: "1920", compactEditor: true));
        list.Add(new("screen_height", "-screen-height", GameCommandLineArgumentCategory.Resolution, hasValue: true, defaultValue: "1080", compactEditor: true));
        list.Add(new("monitor", "-monitor", GameCommandLineArgumentCategory.Resolution, hasValue: true, defaultValue: "1", compactEditor: true));

        // 图形 API（互斥；force_d3d12 在绝区零等由全局 DX12 管理时会置灰且不写入配置）
        list.Add(new("force_d3d11", "-force-d3d11", GameCommandLineArgumentCategory.Graphics, exclusiveGroup: "graphics"));
        list.Add(new("force_d3d12", "-use-d3d12", GameCommandLineArgumentCategory.Graphics, exclusiveGroup: "graphics", alternateKey: "-force-d3d12"));
        list.Add(new("force_vulkan", "-force-vulkan", GameCommandLineArgumentCategory.Graphics, exclusiveGroup: "graphics"));
        list.Add(new("force_low_power", "-force-low-power-device", GameCommandLineArgumentCategory.Graphics));

        // 其他
        list.Add(new("force_gfx_direct", "-force-gfx-direct", GameCommandLineArgumentCategory.Other));
        list.Add(new("nolog", "-nolog", GameCommandLineArgumentCategory.Other));
        list.Add(new("single_instance", "-single-instance", GameCommandLineArgumentCategory.Other));

        return list;
    }


    /// <summary>
    /// 添加一条龙启动器（OneDragon-Launcher.exe）的参数。各项可组合，只有结束后的电源操作互斥。
    /// </summary>
    /// <param name="list">要追加到的预设列表。</param>
    /// <param name="category">所属分组（绝区零 / 星穹铁道）。</param>
    /// <param name="supportsSleep">启动器是否支持 <c>--hibernate</c> / <c>--sleep</c>；不支持的版本遇到会报错退出。</param>
    private static void AddOneDragonOptions(List<GameCommandLineArgumentOption> list, GameCommandLineArgumentCategory category, bool supportsSleep)
    {
        const string powerGroup = "onedragon_power";
        list.Add(new("onedragon_run", "-o", category, alternateKey: "--onedragon"));
        list.Add(new("onedragon_close_game", "-c", category, alternateKey: "--close-game"));
        list.Add(new("onedragon_shutdown", "-s", category, exclusiveGroup: powerGroup, hasValue: true, alternateKey: "--shutdown", valueOptional: true, compactEditor: true));
        if (supportsSleep)
        {
            list.Add(new("onedragon_hibernate", "--hibernate", category, exclusiveGroup: powerGroup));
            list.Add(new("onedragon_sleep", "--sleep", category, exclusiveGroup: powerGroup));
        }
        list.Add(new("onedragon_instance", "-i", category, hasValue: true, alternateKey: "--instance", compactEditor: true));
    }


    /// <summary>社区工具参数（BetterGI / 一条龙 / 三月七 / MaaPetit），组合时排在 Unity 参数前面。</summary>
    public static bool IsToolCategory(GameCommandLineArgumentCategory category) => category is
        GameCommandLineArgumentCategory.BetterGI
        or GameCommandLineArgumentCategory.OneDragon
        or GameCommandLineArgumentCategory.March7th
        or GameCommandLineArgumentCategory.StarRailOneDragon
        or GameCommandLineArgumentCategory.MaaPetit;


    /// <summary>
    /// 两项是否不能同时勾选：同一互斥组，或分属两个不同的社区工具
    /// （自定义启动程序只有一个，另一个工具的参数它不认，会报错退出）。
    /// </summary>
    public static bool AreMutuallyExclusive(GameCommandLineArgumentOption a, GameCommandLineArgumentOption b)
    {
        if (!string.IsNullOrEmpty(a.ExclusiveGroup) && a.ExclusiveGroup == b.ExclusiveGroup)
        {
            return true;
        }
        return a.Category != b.Category && IsToolCategory(a.Category) && IsToolCategory(b.Category);
    }


    /// <summary>
    /// 按分类分组，供 UI 绑定。
    /// </summary>
    public static ObservableCollection<GameCommandLineArgumentGroup> CreateGroups(IEnumerable<GameCommandLineArgumentOption> options)
    {
        var list = new ObservableCollection<GameCommandLineArgumentGroup>();
        foreach (IGrouping<GameCommandLineArgumentCategory, GameCommandLineArgumentOption> g in options.GroupBy(o => o.Category))
        {
            list.Add(new GameCommandLineArgumentGroup
            {
                Title = g.First().CategoryTitle,
                Options = new ObservableCollection<GameCommandLineArgumentOption>(g),
            });
        }
        return list;
    }


    /// <summary>
    /// 将命令行字符串解析到预设勾选状态，并返回无法识别的残余参数（保持原有顺序与写法）。
    /// </summary>
    public static string ApplyFromArgumentString(IReadOnlyList<GameCommandLineArgumentOption> options, string? argument)
    {
        foreach (GameCommandLineArgumentOption o in options)
        {
            o.IsSelected = false;
            if (o.HasValue)
            {
                o.Value = o.DefaultValue ?? "";
            }
        }

        if (string.IsNullOrWhiteSpace(argument))
        {
            return "";
        }

        List<string> tokens = Tokenize(argument);
        var consumed = new bool[tokens.Count];
        var custom = new List<string>();

        for (int i = 0; i < tokens.Count; i++)
        {
            if (consumed[i])
            {
                continue;
            }

            string token = tokens[i];
            GameCommandLineArgumentOption? match = null;

            // BetterGI 调度器：键后面直到下一个已知预设键之前的 token 都是组名
            match = options.FirstOrDefault(o => o.ConsumeRemainingValues && o.MatchesKey(token));
            if (match is not null)
            {
                match.IsSelected = true;
                var values = new List<string>();
                int j = i + 1;
                while (j < tokens.Count && !IsKnownOptionKey(options, tokens[j]))
                {
                    values.Add(tokens[j]);
                    consumed[j] = true;
                    j++;
                }
                match.Value = string.Join(' ', values);
                consumed[i] = true;
                continue;
            }

            // 优先匹配「键 + 取值」类，且取值符合该选项默认语义（fullscreen 0/1、window-mode exclusive/borderless）
            if (i + 1 < tokens.Count)
            {
                string next = tokens[i + 1];
                match = options.FirstOrDefault(o => o.HasValue && o.MatchesKey(token) && ValueMatchesOption(o, next));
                if (match is not null)
                {
                    match.IsSelected = true;
                    match.Value = next;
                    consumed[i] = true;
                    consumed[i + 1] = true;
                    continue;
                }

                // 通用取值键（宽高、显示器、账号实例、MaaPetit 配置名）。后面紧跟另一个预设键说明取值还没填，不能把那个键吞成取值
                match = options.FirstOrDefault(o => IsGenericValueOption(o) && o.MatchesKey(token) && !IsKnownOptionKey(options, next));
                if (match is not null)
                {
                    match.IsSelected = true;
                    match.SetValueFromToken(next);
                    consumed[i] = true;
                    consumed[i + 1] = true;
                    continue;
                }
            }

            // 可选单值（BetterGI startOneDragon [配置名]、一条龙 -s [秒]）：下一 token 不是预设键且不像开关时才吞掉
            if (i + 1 < tokens.Count)
            {
                string next = tokens[i + 1];
                match = options.FirstOrDefault(o =>
                    o.ValueOptional
                    && o.HasValue
                    && o.MatchesKey(token)
                    && !IsKnownOptionKey(options, next)
                    && !next.StartsWith('-'));
                if (match is not null)
                {
                    match.IsSelected = true;
                    match.SetValueFromToken(next);
                    consumed[i] = true;
                    consumed[i + 1] = true;
                    continue;
                }
            }

            // 无取值开关，或可选取值未带参数（startOneDragon / -s）
            match = options.FirstOrDefault(o =>
                o.MatchesKey(token) && (!o.HasValue || o.ValueOptional));
            if (match is not null)
            {
                match.IsSelected = true;
                consumed[i] = true;
                continue;
            }

            custom.Add(token);
            consumed[i] = true;
        }

        return string.Join(' ', custom);
    }


    /// <summary>
    /// 由勾选状态与自定义残余参数组合最终命令行。
    /// </summary>
    public static string BuildArgumentString(IEnumerable<GameCommandLineArgumentOption> options, string? customArgument)
    {
        var parts = new List<string>();
        // 工具动作必须在最前，否则会把 Unity 参数当成第一个命令（BetterGI start / 一条龙 -o / 三月七 TASK）
        foreach (GameCommandLineArgumentOption o in options
                     .OrderBy(x => IsToolCategory(x.Category) ? 0 : 1))
        {
            string? fragment = o.ToArgumentFragment();
            if (!string.IsNullOrWhiteSpace(fragment))
            {
                parts.Add(fragment);
            }
        }

        if (!string.IsNullOrWhiteSpace(customArgument))
        {
            // 自定义段再 tokenize，避免重复空白
            foreach (string t in Tokenize(customArgument))
            {
                parts.Add(t);
            }
        }

        return string.Join(' ', parts);
    }


    /// <summary>
    /// 简单空白分词；保留引号包裹的一段（若有）。
    /// </summary>
    public static List<string> Tokenize(string argument)
    {
        var result = new List<string>();
        if (string.IsNullOrWhiteSpace(argument))
        {
            return result;
        }

        var sb = new StringBuilder();
        bool inQuotes = false;
        foreach (char c in argument)
        {
            if (c == '"')
            {
                inQuotes = !inQuotes;
                sb.Append(c);
                continue;
            }
            if (char.IsWhiteSpace(c) && !inQuotes)
            {
                if (sb.Length > 0)
                {
                    result.Add(sb.ToString());
                    sb.Clear();
                }
                continue;
            }
            sb.Append(c);
        }
        if (sb.Length > 0)
        {
            result.Add(sb.ToString());
        }
        return result;
    }


    private static bool IsGenericValueOption(GameCommandLineArgumentOption o)
    {
        return o.ShowValueEditor && !o.ValueOptional && !o.ConsumeRemainingValues;
    }


    private static bool IsKnownOptionKey(IReadOnlyList<GameCommandLineArgumentOption> options, string token)
    {
        return options.Any(o => o.MatchesKey(token));
    }


    private static bool ValueMatchesOption(GameCommandLineArgumentOption o, string value)
    {
        return o.Id switch
        {
            "windowed" => value is "0",
            "fullscreen" => value is "1",
            "window_mode_exclusive" => value.Equals("exclusive", StringComparison.OrdinalIgnoreCase),
            "window_mode_borderless" => value.Equals("borderless", StringComparison.OrdinalIgnoreCase),
            _ => false,
        };
    }

}
