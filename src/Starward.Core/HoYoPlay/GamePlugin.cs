using System.Text.Json;
using System.Text.Json.Serialization;

namespace Starward.Core.HoYoPlay;


/// <summary>
/// 游戏插件发布信息（getGamePlugins），一个游戏可以有多个插件
/// </summary>
public class GamePluginRelease
{

    [JsonPropertyName("game")]
    public GameId GameId { get; set; }

    [JsonPropertyName("plugins")]
    public List<GamePlugin> Plugins { get; set; }

}



/// <summary>
/// 游戏插件。官方启动器把它解压到游戏目录，并在 config.ini 记录 <c>plugin_&lt;plugin_id&gt;_version</c>
/// </summary>
public class GamePlugin
{

    [JsonPropertyName("plugin_id")]
    public string PluginId { get; set; }

    [JsonPropertyName("release_id")]
    public string ReleaseId { get; set; }

    [JsonPropertyName("version")]
    public string Version { get; set; }

    [JsonPropertyName("plugin_pkg")]
    public GamePluginPackage PluginPackage { get; set; }


    /// <summary>
    /// config.ini 中记录该插件版本的键，与官方启动器一致
    /// </summary>
    [JsonIgnore]
    public string ConfigIniKey => $"plugin_{PluginId}_version";


    /// <summary>
    /// 解压后是否要执行命令，如 DirectX 运行库安装程序（DXSETUP）、崩坏3 的联动图标刷新工具
    /// </summary>
    [JsonIgnore]
    public bool HasCommand => !string.IsNullOrWhiteSpace(PluginPackage?.Command);

}



/// <summary>
/// 游戏插件安装包（zip）
/// </summary>
public class GamePluginPackage
{

    [JsonPropertyName("url")]
    public string Url { get; set; }

    [JsonPropertyName("md5")]
    public string MD5 { get; set; }

    [JsonPropertyName("size")]
    [JsonNumberHandling(JsonNumberHandling.AllowReadingFromString | JsonNumberHandling.WriteAsString)]
    public long Size { get; set; }

    [JsonPropertyName("decompressed_size")]
    [JsonNumberHandling(JsonNumberHandling.AllowReadingFromString | JsonNumberHandling.WriteAsString)]
    public long DecompressedSize { get; set; }

    /// <summary>
    /// 解压后要执行的命令（相对游戏目录，可带参数），为空时不执行
    /// </summary>
    [JsonPropertyName("command")]
    public string? Command { get; set; }

    /// <summary>
    /// 解压后的文件清单，JSON 字符串，见 <see cref="GetValidationFiles"/>
    /// </summary>
    [JsonPropertyName("validation")]
    public string? Validation { get; set; }


    /// <summary>
    /// 解析 <see cref="Validation"/> 中的文件清单
    /// </summary>
    /// <returns>文件清单；为空或格式不对时返回空列表</returns>
    public List<GamePluginValidationFile> GetValidationFiles()
    {
        if (string.IsNullOrWhiteSpace(Validation))
        {
            return [];
        }
        try
        {
            return JsonSerializer.Deserialize(Validation, HoYoPlayJsonContext.Default.ListGamePluginValidationFile) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

}



/// <summary>
/// 插件解压后的单个文件
/// </summary>
public class GamePluginValidationFile
{

    /// <summary>
    /// 相对游戏目录的路径
    /// </summary>
    [JsonPropertyName("path")]
    public string Path { get; set; }

    [JsonPropertyName("md5")]
    public string MD5 { get; set; }

    /// <summary>
    /// 文件大小，部分插件不提供
    /// </summary>
    [JsonPropertyName("size")]
    [JsonNumberHandling(JsonNumberHandling.AllowReadingFromString | JsonNumberHandling.WriteAsString)]
    public long? Size { get; set; }

}
