using System.Text.Json.Serialization;

namespace Starward.Core.HoYoPlay;


/// <summary>
/// 游戏版本背景图和版本亮点
/// </summary>
public class GameBackgroundInfo
{

    [JsonPropertyName("game")]
    public GameId GameId { get; set; }


    [JsonPropertyName("backgrounds")]
    public List<GameBackground> Backgrounds { get; set; }

}


/// <summary>
/// 游戏版本背景图和版本亮点
/// </summary>
public class GameBackground
{

    [JsonPropertyName("id")]
    public string Id { get; set; }

    /// <summary>
    /// 背景图
    /// </summary>
    [JsonPropertyName("background")]
    public GameImage Background { get; set; }

    /// <summary>
    /// 版本亮点
    /// </summary>
    [JsonPropertyName("icon")]
    public GameImage Icon { get; set; }

    /// <summary>
    /// 仅 <see cref="GameImage.Url"/> 有效
    /// </summary>
    [JsonPropertyName("video")]
    public GameImage Video { get; set; }

    /// <summary>
    /// 视频背景上的叠加图片
    /// </summary>
    [JsonPropertyName("theme")]
    public GameImage Theme { get; set; }

    /// <summary>
    /// <see cref="BACKGROUND_TYPE_UNSPECIFIED"/> or <see cref="BACKGROUND_TYPE_VIDEO"/>
    /// </summary>
    [JsonPropertyName("type")]
    public string Type { get; set; }


    [JsonIgnore]
    public bool StopVideo { get; set; }


    public const string BACKGROUND_TYPE_UNSPECIFIED = nameof(BACKGROUND_TYPE_UNSPECIFIED);
    public const string BACKGROUND_TYPE_VIDEO = nameof(BACKGROUND_TYPE_VIDEO);
    public const string BACKGROUND_TYPE_POSTER = nameof(BACKGROUND_TYPE_POSTER);
    public const string BACKGROUND_TYPE_CUSTOM = nameof(BACKGROUND_TYPE_CUSTOM);
    /// <summary>
    /// 自定义游戏的网络背景，<see cref="Background"/> 的链接返回图片或视频，下载之前不知道是哪种
    /// </summary>
    public const string BACKGROUND_TYPE_LINK = nameof(BACKGROUND_TYPE_LINK);
    /// <summary>
    /// 自定义游戏的背景文件夹，<see cref="Background"/> 的链接是文件夹路径，显示时从里面挑一张
    /// </summary>
    public const string BACKGROUND_TYPE_FOLDER = nameof(BACKGROUND_TYPE_FOLDER);


    public static GameBackground FromPosterUrl(string url)
    {
        return new GameBackground
        {
            Id = BACKGROUND_TYPE_POSTER,
            Background = new GameImage { Url = url },
            Type = BACKGROUND_TYPE_POSTER,
        };
    }


    public static GameBackground FromCustomFile(string path)
    {
        return new GameBackground
        {
            Id = BACKGROUND_TYPE_CUSTOM,
            Background = new GameImage { Url = path },
            Type = BACKGROUND_TYPE_CUSTOM,
        };
    }


    /// <summary>
    /// 自定义游戏的网络背景
    /// </summary>
    /// <param name="key">链接标识。同一个游戏可以有多个链接，拼进 <see cref="Id"/> 才能区分</param>
    /// <param name="url">图片或视频的链接</param>
    public static GameBackground FromLink(string key, string url)
    {
        return new GameBackground
        {
            Id = $"{BACKGROUND_TYPE_LINK}_{key}",
            Background = new GameImage { Url = url },
            Type = BACKGROUND_TYPE_LINK,
        };
    }


    /// <summary>
    /// 自定义游戏的背景文件夹，整个文件夹算一张背景
    /// </summary>
    /// <param name="folder">文件夹路径</param>
    public static GameBackground FromFolder(string folder)
    {
        return new GameBackground
        {
            Id = BACKGROUND_TYPE_FOLDER,
            Background = new GameImage { Url = folder },
            Type = BACKGROUND_TYPE_FOLDER,
        };
    }


}
