using System;
using System.Collections.ObjectModel;

namespace Starward.Core;

public record struct GameBiz
{

    private string _value;
    public string Value => _value ?? "";


    public string Game => Value.Contains('_') ? Value.Substring(0, Value.IndexOf('_')) : Value;


    public string Server => Value.Contains('_') ? Value.Substring(Value.IndexOf('_') + 1) : "";



    public GameBiz(string? value)
    {
        _value = value ?? "";
    }


    public const string bh3 = "bh3";
    public const string bh3_cn = "bh3_cn";
    public const string bh3_global = "bh3_global";

    public const string bh3_os = "bh3_os";      // 东南亚
    public const string bh3_jp = "bh3_jp";
    public const string bh3_kr = "bh3_kr";
    public const string bh3_asia = "bh3_asia";  // 繁中


    public const string hk4e = "hk4e";
    public const string hk4e_cn = "hk4e_cn";
    public const string hk4e_global = "hk4e_global";
    public const string hk4e_bilibili = "hk4e_bilibili";

    //public const string clgm_cn = "clgm_cn";
    //public const string clgm_global = "clgm_global";


    public const string hkrpg = "hkrpg";
    public const string hkrpg_cn = "hkrpg_cn";
    public const string hkrpg_global = "hkrpg_global";
    public const string hkrpg_bilibili = "hkrpg_bilibili";


    public const string nap = "nap";
    public const string nap_cn = "nap_cn";
    public const string nap_global = "nap_global";
    public const string nap_bilibili = "nap_bilibili";


    public const string hyg = "hyg";
    public const string hyg_cn = "hyg_cn";
    public const string hyg_global = "hyg_global";


    public const string None = "";


    /// <summary>
    /// 用户自行添加的游戏区服前缀，完整值形如 <c>custom_{32 位十六进制 id}</c>。
    /// 这类区服由本地数据定义，没有接口信息、也不能安装和更新，只支持启动与自定义背景。
    /// </summary>
    public const string CustomPrefix = "custom_";


    /// <summary>
    /// 是否为用户自行添加的游戏：<see cref="CustomPrefix"/> 之后必须带 id，单独的前缀不算。
    /// </summary>
    public bool IsCustom => Value.Length > CustomPrefix.Length && Value.StartsWith(CustomPrefix, StringComparison.Ordinal);


    /// <summary>
    /// 用户自行添加的游戏的内部 id；不是自定义游戏时为空字符串。
    /// </summary>
    public string CustomGameId => IsCustom ? Value[CustomPrefix.Length..] : "";



    public static ReadOnlyCollection<GameBiz> AllGameBizs { get; private set; } = new List<GameBiz>
    {
        bh3_cn,
        bh3_global,
        //bh3_os,
        //bh3_jp,
        //bh3_kr,
        //bh3_usa,
        //bh3_asia,
        //bh3_eur,
        hk4e_cn,
        hk4e_global,
        hk4e_bilibili,
        //clgm_cn,
        //clgm_global,
        hkrpg_cn,
        hkrpg_global,
        hkrpg_bilibili,
        nap_cn,
        nap_global,
        nap_bilibili,
        hyg_cn,
        hyg_global,
    }.AsReadOnly();




    public static bool TryParse(string? value, out GameBiz gameBiz)
    {
        gameBiz = new(value);
        return gameBiz.IsKnown();
    }



    public override string ToString() => Value;
    public static implicit operator GameBiz(string? value) => new(value);
    public static implicit operator string(GameBiz value) => value.Value;




    public bool IsKnown() => Value switch
    {
        bh3_cn or bh3_global => true,
        hk4e_cn or hk4e_global or hk4e_bilibili => true,
        //clgm_cn or clgm_global => true,
        hkrpg_cn or hkrpg_global or hkrpg_bilibili => true,
        nap_cn or nap_global or nap_bilibili => true,
        hyg_cn or hyg_global => true,
        // 自定义游戏只看格式（custom_ 加 id），是否仍在列表里由调用方按需判断
        _ => IsCustom,
    };


    public bool IsChinaServer() => Server is "cn";


    public bool IsGlobalServer() => Server is "global";


    public bool IsBilibili() => Server is "bilibili";



    public GameBiz ToGame() => Game;


    public string ToGameName() => Game switch
    {
        bh3 => CoreLang.Game_HonkaiImpact3rd,
        hk4e => CoreLang.Game_GenshinImpact,
        hkrpg => CoreLang.Game_HonkaiStarRail,
        nap => CoreLang.Game_ZZZ,
        hyg => CoreLang.Game_PetitPlanet,
        _ => "",
    };


    public string ToGameServerName() => Server switch
    {
        "cn" => CoreLang.GameServer_ChinaServer,
        "global" => CoreLang.GameServer_GlobalServer,
        "bilibili" => CoreLang.GameServer_Bilibili,
        _ => "",
    };


    public string GetGameRegistryKey() => Value switch
    {
        hk4e_cn or hk4e_bilibili => GameRegistry.GamePath_hk4e_cn,
        hk4e_global => GameRegistry.GamePath_hk4e_global,
        //clgm_cn => GameRegistry.GamePath_hk4e_cloud,
        hkrpg_cn or hkrpg_bilibili => GameRegistry.GamePath_hkrpg_cn,
        hkrpg_global => GameRegistry.GamePath_hkrpg_global,
        bh3_cn => GameRegistry.GamePath_bh3_cn,
        bh3_global => GameRegistry.GamePath_bh3_global,
        bh3_jp => GameRegistry.GamePath_bh3_jp,
        bh3_kr => GameRegistry.GamePath_bh3_kr,
        bh3_os => GameRegistry.GamePath_bh3_overseas,
        bh3_asia => GameRegistry.GamePath_bh3_tw,
        nap_cn or nap_bilibili => GameRegistry.GamePath_nap_cn,
        nap_global => GameRegistry.GamePath_nap_global,
        _ => "HKEY_CURRENT_USER",
    };





}


