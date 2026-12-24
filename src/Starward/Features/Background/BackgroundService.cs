using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml;
using Starward.Core.HoYoPlay;
using Starward.Features.Codec;
using Starward.Features.CustomGame;
using Starward.Features.HoYoPlay;
using Starward.Helpers;
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Windows.Graphics.Imaging;
using Windows.Media.Core;
using Windows.Storage;
using Windows.Storage.Streams;

namespace Starward.Features.Background;

public partial class BackgroundService
{

    private readonly ILogger<BackgroundService> _logger;

    private readonly HoYoPlayService _hoYoPlayService;

    private readonly HttpClient _httpClient;



    public BackgroundService(ILogger<BackgroundService> logger, HoYoPlayService hoYoPlayService, HttpClient httpClient)
    {
        _logger = logger;
        _hoYoPlayService = hoYoPlayService;
        _httpClient = httpClient;
    }



    /// <summary>
    /// 获取背景图文件路径，保存在 CacheFolder\bg
    /// </summary>
    /// <param name="name"></param>
    /// <returns></returns>
    [return: NotNullIfNotNull(nameof(name))]
    public static string? GetBgFilePath(string? name)
    {
        return Path.Join(AppConfig.CacheFolder, "bg", name);
    }


    /// <summary>
    /// 背景文件是否存在，规则同 <see cref="ResolveBackgroundFile"/>：同内容、不同编号的文件，以及只剩转码产物的 webm 都算存在。
    /// </summary>
    /// <param name="path">背景文件完整路径。</param>
    /// <returns>能找到可用的背景文件时返回 true。</returns>
    public static bool BackgroundFileExists([NotNullWhen(true)] string? path)
    {
        return ResolveBackgroundFile(path) is not null;
    }


    /// <summary>
    /// 找到背景文件实际可用的路径。设置里记录、下载链接拼出的始终是本区服的文件名，实际文件可能换了名字：
    /// <list type="bullet">
    /// <item>官方 CDN 的文件名是「内容 MD5_编号.扩展名」，各区服的同一张背景只是编号不同。被图库「删除重复文件」删掉其中几份后，
    /// 用剩下的那份，不必重新下载。</item>
    /// <item>解不动的 webm 转码成 H.264 后原片会被删掉，只剩「原名 + .mp4」的产物；返回的仍是原片路径，播放时由 <see cref="VideoTranscodeService"/> 换成产物。</item>
    /// </list>
    /// </summary>
    /// <param name="path">背景文件完整路径。</param>
    /// <returns>本文件或同内容文件的路径（webm 可能只剩转码产物）；都找不到时返回 null。</returns>
    public static string? ResolveBackgroundFile(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }
        if (IsBackgroundFileAvailable(path))
        {
            return path;
        }
        string? folder = Path.GetDirectoryName(path);
        if (string.IsNullOrEmpty(folder) || !TryParseContentAddressedFileName(Path.GetFileName(path), out string? md5, out string? extension))
        {
            return null;
        }
        try
        {
            foreach (string file in Directory.EnumerateFiles(folder, $"{md5}_*"))
            {
                string candidate = file;
                if (extension.Equals(".webm", StringComparison.OrdinalIgnoreCase) && candidate.EndsWith(".webm.mp4", StringComparison.OrdinalIgnoreCase))
                {
                    // 只剩转码产物：还原成原片路径，交给转码服务映射
                    candidate = candidate[..^".mp4".Length];
                }
                // 通配符只按前缀筛，扩展名与编号格式要再核对一遍
                if (TryParseContentAddressedFileName(Path.GetFileName(candidate), out string? otherMd5, out string? otherExtension)
                    && otherMd5.Equals(md5, StringComparison.OrdinalIgnoreCase)
                    && otherExtension.Equals(extension, StringComparison.OrdinalIgnoreCase)
                    && IsBackgroundFileAvailable(candidate))
                {
                    return candidate;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 目录不存在或读不了，当作没有
        }
        return null;
    }


    /// <summary>文件本身存在，或 webm 原片已删但有可用的转码产物。</summary>
    private static bool IsBackgroundFileAvailable(string path)
    {
        return File.Exists(path) || VideoTranscodeService.TryGetTranscodedFile(path, out _);
    }


    /// <summary>
    /// 解析官方 CDN 的背景文件名「内容 MD5_编号.扩展名」。MD5 相同的文件内容相同，可以互相替代。
    /// </summary>
    /// <param name="fileName">文件名（不含目录）。</param>
    /// <param name="md5">32 位十六进制的内容 MD5。</param>
    /// <param name="extension">扩展名，含点。</param>
    /// <returns>符合该格式时返回 true。</returns>
    internal static bool TryParseContentAddressedFileName(string? fileName, [NotNullWhen(true)] out string? md5, [NotNullWhen(true)] out string? extension)
    {
        Match match = ContentAddressedFileNameRegex().Match(fileName ?? string.Empty);
        md5 = match.Success ? match.Groups["md5"].Value : null;
        extension = match.Success ? match.Groups["ext"].Value : null;
        return match.Success;
    }


    /// <summary>官方 CDN 背景文件名：32 位小写十六进制的内容 MD5 + 下划线 + 数字编号 + 扩展名。</summary>
    [GeneratedRegex(@"^(?<md5>[0-9a-f]{32})_\d+(?<ext>\.[0-9A-Za-z]+)$")]
    private static partial Regex ContentAddressedFileNameRegex();


    /// <summary>
    /// 获取自定义背景图文件路径（按设置里的文件名拼出，未必是实际文件，打开前用 <see cref="ResolveBackgroundFile"/>）
    /// </summary>
    /// <param name="gameId"></param>
    /// <param name="path"></param>
    /// <returns></returns>
    public static bool TryGetCustomBgFilePath(GameId gameId, [NotNullWhen(true)] out string? path)
    {
        path = null;
        if (gameId is null)
        {
            return false;
        }
        if (AppConfig.GetEnableCustomBg(gameId.GameBiz))
        {
            path = GetBgFilePath(AppConfig.GetCustomBg(gameId.GameBiz));
            if (BackgroundFileExists(path))
            {
                return true;
            }
        }
        return false;
    }


    /// <summary>
    /// 文件是否是支持的视频格式，支持 mp4、mkv、flv、webm
    /// </summary>
    /// <param name="name"></param>
    /// <returns></returns>
    public static bool FileIsSupportedVideo(string? name)
    {
        return Path.GetExtension(name)?.ToLowerInvariant() switch
        {
            ".mp4" or ".mkv" or ".webm" => true,
            _ => false,
        };
    }


    /// <summary>
    /// 按扩展名返回 Media Foundation 识别的视频 MIME。无法识别时返回 null。
    /// </summary>
    /// <param name="file">视频文件路径、文件名或扩展名。</param>
    public static string? GetVideoContentType(string file)
    {
        string ext = Path.GetExtension(file);
        if (ext.Equals(".mp4", StringComparison.OrdinalIgnoreCase))
        {
            return "video/mp4";
        }
        if (ext.Equals(".webm", StringComparison.OrdinalIgnoreCase))
        {
            return "video/webm";
        }
        if (ext.Equals(".mkv", StringComparison.OrdinalIgnoreCase))
        {
            return "video/x-matroska";
        }
        return null;
    }


    /// <summary>
    /// 获取已缓存的背景图文件路径
    /// </summary>
    /// <param name="gameId"></param>
    /// <returns></returns>
    public static string? GetCachedBackgroundFile(GameId gameId)
    {
        if (gameId is null)
        {
            return null;
        }
        if (gameId.GameBiz.IsCustom)
        {
            return GetCachedCustomGameBackgroundFile(gameId);
        }

        string? lastBg = AppConfig.GetBg(gameId.GameBiz);
        string? customBg = AppConfig.GetCustomBg(gameId.GameBiz);
        if (!(lastBg == customBg && !AppConfig.GetEnableCustomBg(gameId.GameBiz)))
        {
            if (ResolveBackgroundFile(GetBgFilePath(lastBg)) is string path)
            {
                return path;
            }
        }
        // 回退到自定义背景
        if (TryGetCustomBgFilePath(gameId, out string? custom))
        {
            return ResolveBackgroundFile(custom);
        }
        return null;
    }



    /// <summary>
    /// 背景图和版本海报链接
    /// </summary>
    /// <param name="gameId"></param>
    /// <param name="cancellationToken"></param>
    /// <returns></returns>
    public async Task<List<GameBackground>> GetGameBackgroundsAsync(GameId gameId, CancellationToken cancellationToken = default)
    {
        if (gameId is null)
        {
            return [];
        }
        if (gameId.GameBiz.IsCustom)
        {
            return GetCustomGameBackgrounds(gameId);
        }
        GameBackgroundInfo backgroundInfo = await _hoYoPlayService.GetGameBackgroundAsync(gameId, cancellationToken);
        List<GameBackground> backgrounds = backgroundInfo?.Backgrounds?.ToList() ?? [];
        GameInfo gameInfo = await _hoYoPlayService.GetGameInfoAsync(gameId, cancellationToken);
        if (!string.IsNullOrWhiteSpace(gameInfo?.Display?.Background?.Url))
        {
            backgrounds.Add(GameBackground.FromPosterUrl(gameInfo.Display.Background.Url));
        }
        if (TryGetCustomBgFilePath(gameId, out string? path))
        {
            backgrounds.Add(GameBackground.FromCustomFile(path));
        }
        return backgrounds;
    }



    public async Task<GameBackground?> GetSuggestedGameBackgroundAsync(GameId gameId, CancellationToken cancellationToken = default)
    {
        if (gameId is null)
        {
            return null;
        }
        if (gameId.GameBiz.IsCustom)
        {
            return GetSuggestedCustomGameBackground(gameId);
        }
        string? lastBg = AppConfig.GetBg(gameId.GameBiz);
        string? customBg = AppConfig.GetCustomBg(gameId.GameBiz);
        // 上次使用的是自定义背景（或刚启用自定义背景尚未记录），直接返回，无需联网。
        if (TryGetCustomBgFilePath(gameId, out string? file) && (string.IsNullOrWhiteSpace(lastBg) || lastBg == customBg))
        {
            return GameBackground.FromCustomFile(file);
        }
        List<GameBackground> backgrounds = await GetGameBackgroundsAsync(gameId, cancellationToken);
        GameBackground? bg = null;
        string? lastBgIds = AppConfig.GetGameBackgroundIds(gameId.GameBiz);
        string firstBgId = backgrounds.FirstOrDefault()?.Id ?? string.Empty;
        if (!string.IsNullOrWhiteSpace(lastBg) && (lastBgIds?.StartsWith(firstBgId) ?? false))
        {
            // 没有新背景
            if (backgrounds.FirstOrDefault(x => Path.GetFileName(x.Background.Url) == lastBg) is GameBackground bg1)
            {
                // 匹配到静态图文件名：旧逻辑下表示用户曾暂停官方视频（或仅使用静态图）。
                bg1.StopVideo = true;
                bg = bg1;
            }
            else if (backgrounds.Where(x => x.Video != null).FirstOrDefault(x => Path.GetFileName(x.Video.Url) == lastBg) is GameBackground bg2)
            {
                bg = bg2;
            }
        }
        else if (AppConfig.GetUseVersionPoster(gameId.GameBiz))
        {
            // 背景列表已更新：上次使用的是官方版本海报，则继续使用海报（默认第一张），
            // 与是否开启自定义背景无关——只要上次显示的是海报就保持海报。
            bg = backgrounds.FirstOrDefault(x => x.Type is GameBackground.BACKGROUND_TYPE_POSTER);
        }
        bg ??= backgrounds.FirstOrDefault();
        // 上次官方视频为暂停时，本次若落到官方视频背景（含列表更新后的新视频），保持暂停。
        // 用「或」合并：同列表下靠静态图文件名匹配已置 true 的路径不受影响；显式偏好覆盖「有新背景」等未匹配场景。
        if (bg?.Type is GameBackground.BACKGROUND_TYPE_VIDEO && AppConfig.GetStopOfficialVideo(gameId.GameBiz))
        {
            bg.StopVideo = true;
        }
        return bg;
    }



    #region 自定义游戏


    /// <summary>
    /// 自定义游戏的全部背景：没有接口背景，只有用户填的网络链接和选的本地文件或文件夹。不读文件夹里的内容。
    /// </summary>
    /// <param name="gameId">自定义游戏。</param>
    /// <returns>链接在前、本地文件或文件夹在后，文件夹只算一张；自定义背景的开关同时管它们，关闭时为空列表。</returns>
    private static List<GameBackground> GetCustomGameBackgrounds(GameId gameId)
    {
        if (!AppConfig.GetEnableCustomBg(gameId.GameBiz))
        {
            return [];
        }
        List<GameBackground> backgrounds = CustomGameService.GetBackgroundLinks(gameId.GameBiz).Urls
            .Select(x => GameBackground.FromLink(BackgroundLinkFile.GetKey(x), x))
            .ToList();
        if (TryGetCustomBgFilePath(gameId, out string? path))
        {
            backgrounds.Add(GameBackground.FromCustomFile(path));
        }
        else if (CustomGameService.GetBackgroundFolder(gameId.GameBiz) is string folder)
        {
            backgrounds.Add(GameBackground.FromFolder(folder));
        }
        return backgrounds;
    }


    /// <summary>
    /// 自定义游戏当前该显示的背景：上次用的那一张，它已不在列表里时取第一张。不联网。
    /// </summary>
    /// <param name="gameId">自定义游戏。</param>
    /// <returns>背景；没有可用的背景时返回 null。</returns>
    private static GameBackground? GetSuggestedCustomGameBackground(GameId gameId)
    {
        List<GameBackground> backgrounds = GetCustomGameBackgrounds(gameId);
        string? lastBg = AppConfig.GetBg(gameId.GameBiz);
        return backgrounds.FirstOrDefault(x => x.Type switch
               {
                   // 链接重新获取后文件名会变，所以只比对文件名里的链接标识
                   GameBackground.BACKGROUND_TYPE_LINK => BackgroundLinkFile.IsFileOf(lastBg, BackgroundLinkFile.GetKey(x.Background.Url)),
                   // 文件夹里的文件可能已被删掉或换掉，只看上次显示的是不是文件夹
                   GameBackground.BACKGROUND_TYPE_FOLDER => BackgroundFolder.TryParseRecord(lastBg, out _),
                   _ => Path.GetFileName(x.Background.Url) == lastBg,
               })
               ?? backgrounds.FirstOrDefault();
    }


    /// <summary>
    /// 自定义游戏当前该显示的背景是不是文件夹。只看设置，不访问文件夹。
    /// </summary>
    /// <param name="gameId">游戏。</param>
    /// <returns>是自定义游戏且当前背景为文件夹时返回 true。</returns>
    public static bool IsFolderBackground([NotNullWhen(true)] GameId? gameId)
    {
        return gameId is { GameBiz.IsCustom: true }
            && GetSuggestedCustomGameBackground(gameId)?.Type is GameBackground.BACKGROUND_TYPE_FOLDER;
    }


    /// <summary>
    /// 文件夹里上次显示的那个文件。
    /// </summary>
    /// <param name="gameId">自定义游戏。</param>
    /// <param name="folder">背景文件夹。</param>
    /// <returns>文件路径；没有记录或文件已不在时返回 null。</returns>
    private static string? GetLastFolderFile(GameId gameId, string folder)
    {
        if (BackgroundFolder.TryParseRecord(AppConfig.GetBg(gameId.GameBiz), out string? name) && name is not null)
        {
            string path = Path.Join(folder, name);
            return File.Exists(path) ? path : null;
        }
        return null;
    }


    /// <summary>
    /// 从背景文件夹里取一个能显示的文件。只读取，不复制也不改动用户的文件。整个过程在后台线程，
    /// 但硬盘休眠或网络盘断开时可能卡住、取消不掉，调用方要限时的话自己用 <c>WaitAsync</c>。
    /// </summary>
    /// <param name="folder">文件夹路径。</param>
    /// <param name="lastFileName">上次显示的文件名；没有时为 null。</param>
    /// <param name="shuffle">true 时随机换一张；false 时上次那张还在就继续用它。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>文件路径；文件夹不存在、读不了，或里面没有能用的文件时返回 null。</returns>
    public async Task<string?> GetFolderBackgroundFileAsync(string folder, string? lastFileName, bool shuffle, CancellationToken cancellationToken = default)
    {
        return await Task.Run(async () =>
        {
            if (!shuffle && lastFileName is not null && Path.Join(folder, lastFileName) is string last && File.Exists(last))
            {
                return last;
            }
            string? missingDecoder = null;
            foreach (string file in BackgroundFolder.Shuffle(BackgroundFolder.GetFiles(folder), lastFileName))
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    if (HevcHelper.IsHevcDecoderRequiredButMissing(file))
                    {
                        // 播出来只有声音没有画面，先找别的；全都这样时才用它，显示时会提示安装扩展
                        missingDecoder ??= file;
                        continue;
                    }
                    await CheckFileDecodableAsync(file, Path.GetExtension(file), cancellationToken).ConfigureAwait(false);
                    return file;
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _logger.LogInformation("Skip '{File}' in background folder: {Message}", file, ex.InnerException?.Message ?? ex.Message);
                }
            }
            if (missingDecoder is null)
            {
                _logger.LogInformation("No usable background in folder '{Folder}'", folder);
            }
            return missingDecoder;
        }, cancellationToken).ConfigureAwait(false);
    }


    /// <summary>
    /// 自定义游戏当前背景的本地文件。
    /// </summary>
    /// <param name="gameId">自定义游戏。</param>
    /// <returns>文件路径；没有背景，链接还没下载过，或文件夹里上次那张已不在时返回 null。</returns>
    private static string? GetCachedCustomGameBackgroundFile(GameId gameId)
    {
        return GetSuggestedCustomGameBackground(gameId) switch
        {
            null => null,
            { Type: GameBackground.BACKGROUND_TYPE_LINK } link => GetCachedLinkFile(link.Background.Url),
            { Type: GameBackground.BACKGROUND_TYPE_FOLDER } folder => GetLastFolderFile(gameId, folder.Background.Url),
            GameBackground custom => ResolveBackgroundFile(custom.Background.Url),
        };
    }


    /// <summary>
    /// 网络背景多久收不到数据算超时。
    /// </summary>
    private static readonly TimeSpan LinkStallTimeout = TimeSpan.FromSeconds(30);


    /// <summary>
    /// 网络背景单个文件的大小上限，防止填错链接时把磁盘写满。
    /// </summary>
    private const long LinkMaxBytes = 300L * 1024 * 1024;


    /// <summary>
    /// 找某个链接已经下载到本地的文件。
    /// </summary>
    /// <param name="url">图片或视频的链接。</param>
    /// <returns>最近下载的一份；webm 转码后只剩产物时返回的仍是原片路径，同 <see cref="ResolveBackgroundFile"/>。没有时返回 null。</returns>
    public static string? GetCachedLinkFile(string url)
    {
        string key = BackgroundLinkFile.GetKey(url);
        return EnumerateLinkFiles(key)
            .OrderByDescending(x => x.LastWriteTimeUtc)
            .Select(x => TrimTranscodedSuffix(x.FullName))
            .FirstOrDefault(x => BackgroundLinkFile.IsFileOf(Path.GetFileName(x), key) && IsBackgroundFileAvailable(x));
    }


    /// <summary>
    /// 列出由某个链接下载的文件，含 webm 的转码产物，不含没下完的临时文件。
    /// </summary>
    /// <param name="key">链接标识。</param>
    /// <returns>文件列表；目录不存在或读不了时为空。</returns>
    private static List<FileInfo> EnumerateLinkFiles(string key)
    {
        try
        {
            return new DirectoryInfo(GetBgFilePath("")).EnumerateFiles($"link_{key}_*").ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }


    /// <summary>转码产物「原名.webm.mp4」还原成原片路径，其余原样返回。</summary>
    private static string TrimTranscodedSuffix(string path)
    {
        return path.EndsWith(".webm.mp4", StringComparison.OrdinalIgnoreCase) ? path[..^".mp4".Length] : path;
    }


    /// <summary>
    /// 获取自定义游戏网络背景的本地文件，需要时下载到 CacheFolder\bg。只保留确认能解码的图片与视频。
    /// </summary>
    /// <param name="url">直接返回图片或视频的链接。</param>
    /// <param name="refresh">已经下载过也重新获取，用于每次返回不同图片的接口。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>文件路径，文件名随内容变化。重新获取后旧文件还在，由 <see cref="DeleteOutdatedLinkFiles"/> 清理。</returns>
    /// <exception cref="HttpRequestException">连接失败，或服务器返回错误状态码。</exception>
    /// <exception cref="TimeoutException">长时间收不到数据。</exception>
    /// <exception cref="IOException">下载中断，或写入失败。</exception>
    /// <exception cref="InvalidDataException">内容不是支持的图片或视频，或者文件过大。</exception>
    public async Task<string> GetLinkBackgroundFileAsync(string url, bool refresh = false, CancellationToken cancellationToken = default)
    {
        if (!refresh && GetCachedLinkFile(url) is string existing)
        {
            return existing;
        }
        string key = BackgroundLinkFile.GetKey(url);
        Directory.CreateDirectory(GetBgFilePath(""));
        // 名字里没有「link_标识_」，不会被当成下载好的文件
        string temp = GetBgFilePath($"link_{key}.{Guid.NewGuid():N}.tmp");
        try
        {
            (string extension, string contentHash) = await DownloadLinkAsync(url, temp, cancellationToken).ConfigureAwait(false);
            string path = GetBgFilePath(BackgroundLinkFile.GetFileName(key, contentHash, extension));
            if (IsBackgroundFileAvailable(path))
            {
                // 内容没变
                return path;
            }
            await CheckFileDecodableAsync(temp, extension, cancellationToken).ConfigureAwait(false);
            try
            {
                File.Move(temp, path);
            }
            catch (IOException) when (File.Exists(path))
            {
                // 另一处同时下载了同一个链接，内容相同，用哪份都行
            }
            return path;
        }
        finally
        {
            try
            {
                File.Delete(temp);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // 删不掉只是留下一个临时文件
            }
        }
    }


    /// <summary>
    /// 把链接的内容下载到指定文件。先按文件头确认是支持的类型再继续，填成安装包之类的链接不会整个下载下来。
    /// </summary>
    /// <param name="url">链接。</param>
    /// <param name="path">要写入的文件，不能已存在。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>扩展名与内容标识。</returns>
    private async Task<(string Extension, string ContentHash)> DownloadLinkAsync(string url, string path, CancellationToken cancellationToken)
    {
        using CancellationTokenSource stallCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        stallCts.CancelAfter(LinkStallTimeout);
        try
        {
            using HttpResponseMessage response = await _httpClient.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, stallCts.Token).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            await using Stream input = await response.Content.ReadAsStreamAsync(stallCts.Token).ConfigureAwait(false);

            byte[] buffer = new byte[1 << 16];
            int read = await input.ReadAtLeastAsync(buffer, BackgroundLinkFile.HeaderLength, throwOnEndOfStream: false, stallCts.Token).ConfigureAwait(false);
            string extension = BackgroundLinkFile.DetectExtension(buffer.AsSpan(0, Math.Min(read, BackgroundLinkFile.HeaderLength)))
                ?? throw new InvalidDataException($"Unsupported content ({response.Content.Headers.ContentType}) from '{url}'");

            using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            await using FileStream output = new(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 16, FileOptions.Asynchronous);
            long total = 0;
            while (read > 0)
            {
                total += read;
                if (total > LinkMaxBytes)
                {
                    throw new InvalidDataException($"Content is larger than {LinkMaxBytes} bytes from '{url}'");
                }
                hash.AppendData(buffer, 0, read);
                await output.WriteAsync(buffer.AsMemory(0, read), stallCts.Token).ConfigureAwait(false);
                stallCts.CancelAfter(LinkStallTimeout);
                read = await input.ReadAsync(buffer, stallCts.Token).ConfigureAwait(false);
            }
            return (extension, BackgroundLinkFile.ToShortHash(hash.GetHashAndReset()));
        }
        catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException($"No data received in {LinkStallTimeout.TotalSeconds}s from '{url}'", ex);
        }
    }


    /// <summary>
    /// 确认下载的文件或背景文件夹里的文件能解码，规则同 <see cref="CheckBackgroundFileAvailableAsync"/>。
    /// 从流读取：下载的文件此时还是 .tmp，按路径打开的话系统认不出视频类型；文件夹在网络路径上时，按 URI 打开视频可能找不到文件。
    /// </summary>
    /// <param name="file">文件完整路径。</param>
    /// <param name="extension">扩展名，含点；下载的文件用按内容识别出的扩展名。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <exception cref="InvalidDataException">解不了。</exception>
    private static async Task CheckFileDecodableAsync(string file, string extension, CancellationToken cancellationToken)
    {
        await using FileStream fs = File.OpenRead(file);
        using IRandomAccessStream stream = fs.AsRandomAccessStream();
        try
        {
            if (GetVideoContentType(extension) is string contentType)
            {
                using MediaSource source = MediaSource.CreateFromStream(stream, contentType);
                await source.OpenAsync().AsTask(cancellationToken).ConfigureAwait(false);
            }
            else
            {
                await BitmapDecoder.CreateAsync(stream).AsTask(cancellationToken).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new InvalidDataException($"Cannot decode background ({extension})", ex);
        }
    }


    /// <summary>
    /// 链接重新获取并显示之后，删掉它以前下载的文件，不然随机接口会让 bg 目录越来越大。
    /// 被设成自定义背景的文件不删；正被占用的留到下次。
    /// </summary>
    /// <param name="url">链接。</param>
    /// <param name="currentFile">现在用的文件，保留它和它的转码产物。</param>
    public void DeleteOutdatedLinkFiles(string url, string currentFile)
    {
        string current = Path.GetFileName(currentFile);
        foreach (FileInfo file in EnumerateLinkFiles(BackgroundLinkFile.GetKey(url)))
        {
            string name = TrimTranscodedSuffix(file.Name);
            if (name == current || AppConfig.IsCustomBgInUse(name) || AppConfig.IsCustomBgInUse(file.Name))
            {
                continue;
            }
            try
            {
                file.Delete();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _logger.LogInformation("Outdated link background '{File}' is in use, delete it next time", file.Name);
            }
        }
    }


    #endregion




    /// <summary>
    /// 获取背景文件，本地没有才下载到 CacheFolder\bg。
    /// </summary>
    /// <param name="url">背景文件链接。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>
    /// 实际可用的文件路径。其他区服下载过同内容的文件、或 webm 原片已转码时，返回的文件名与链接里的不同；
    /// 要记入设置的文件名请用 <c>Path.GetFileName(url)</c>。
    /// </returns>
    public async Task<string> GetBackgroundFileAsync(string url, CancellationToken cancellationToken = default)
    {
        string name = Path.GetFileName(url);
        string file = GetBgFilePath(name);
        // 同内容的文件已在本地（其他区服下过、去重后只剩一份、原片已转码）就直接用，否则每次切换区服都要重下一遍
        if (ResolveBackgroundFile(file) is string existing)
        {
            return existing;
        }
        var bytes = await _httpClient.GetByteArrayAsync(url, cancellationToken);
        return await WriteBackgroundFileAsync(file, bytes, cancellationToken);
    }


    /// <summary>
    /// 把下载好的背景文件写进 bg 目录：先写临时文件，写完再改成正式文件名。
    /// 正式文件名一出现就是完整文件，<see cref="ResolveBackgroundFile"/> 按内容 MD5 找其他区服的文件时不会读到写了一半的，
    /// 进程中途被结束也不会留下残缺的正式文件（否则之后一直当作已下载，所有同内容的区服都会用它）。
    /// </summary>
    /// <param name="path">正式文件的完整路径。</param>
    /// <param name="bytes">文件内容。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>正式文件路径。</returns>
    /// <exception cref="IOException">写入或改名失败，且正式文件不存在。</exception>
    internal static async Task<string> WriteBackgroundFileAsync(string path, byte[] bytes, CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        // 临时文件名各不相同：版本海报预下载和首页背景可能同时下载同一个文件。
        // 「名.随机.tmp」不符合官方命名格式，不会被按 MD5 前缀的查找当成同内容文件。
        string temp = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            // 独占打开：图库列表与去重读到它会跳过，不会拿写了一半的内容算 MD5
            await using (FileStream fs = new(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.Asynchronous))
            {
                await fs.WriteAsync(bytes, cancellationToken);
            }
            // 不覆盖：正式文件已存在只可能是并发下载的另一方先写完了，它可能正被播放或显示
            File.Move(temp, path);
            return path;
        }
        catch (IOException) when (File.Exists(path))
        {
            return path;
        }
        finally
        {
            try
            {
                File.Delete(temp);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // 删不掉只是留下一个临时文件
            }
        }
    }




    /// <summary>
    /// 获取默认的背景图文件路径
    /// </summary>
    /// <param name="gameId"></param>
    /// <returns></returns>
    public static string? GetFallbackBackgroundImage(GameId gameId)
    {
        // 自定义游戏没有官方背景可回落：关闭自定义背景后不能再用上次记录的文件，否则开关看起来不起作用
        string? bg = gameId.GameBiz.IsCustom
            ? GetCachedCustomGameBackgroundFile(gameId)
            : ResolveBackgroundFile(GetBgFilePath(AppConfig.GetBg(gameId.GameBiz)));
        return bg ?? GetDefaultBackgroundImage();
    }


    /// <summary>
    /// 软件自带的默认背景图。
    /// </summary>
    /// <returns>文件路径；文件缺失时返回 null。</returns>
    public static string? GetDefaultBackgroundImage()
    {
        string path = Path.Combine(AppContext.BaseDirectory, @"Assets\Image\UI_CutScene_1130320101A.png");
        return File.Exists(path) ? path : null;
    }



    /// <summary>
    /// 更改自定义背景图文件，保存在 UserData\bg，返回文件名
    /// </summary>
    /// <param name="xamlRoot"></param>
    /// <returns></returns>
    public async Task<string?> ChangeCustomBackgroundFileAsync(XamlRoot xamlRoot)
    {
        string? file = await PickBackgroundFileAsync(xamlRoot);
        if (file is null)
        {
            return null;
        }
        await CheckBackgroundFileAvailableAsync(file);
        string bg = Path.Join(AppConfig.CacheFolder, "bg");
        string name = Path.GetFileName(file);
        string path = Path.Combine(bg, name);
        if (path != file)
        {
            await using var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, FileOptions.Asynchronous | FileOptions.SequentialScan);
            name = await ImportBackgroundFileAsync(name, fs);
        }
        return name;
    }



    /// <summary>
    /// 更改自定义背景图文件，保存在 UserData\bg，返回文件名
    /// </summary>
    /// <param name="file"></param>
    /// <returns></returns>
    public static async Task<string?> ChangeCustomBackgroundFileAsync(StorageFile file)
    {
        string bg = Path.Join(AppConfig.CacheFolder, "bg");
        string name = file.Name;
        if (Path.GetDirectoryName(file.Path) != bg)
        {
            if (FileIsSupportedVideo(file.Name))
            {
                using var source = MediaSource.CreateFromStorageFile(file);
                await source.OpenAsync();
            }
            else
            {
                using var fs = await file.OpenReadAsync();
                var decoder = await BitmapDecoder.CreateAsync(fs);
            }
            {
                using var stream = await file.OpenReadAsync();
                name = await ImportBackgroundFileAsync(file.Name, stream.AsStream());
            }
        }
        return name;
    }


    /// <summary>
    /// 把导入的背景文件复制进 bg 目录，返回实际保存的文件名。从不覆盖 bg 里已有的文件（它可能正被别的游戏区服用作背景）：
    /// 已有同名文件且内容完全相同就直接复用；内容不同则依次另存为「名称 (1).扩展名」「名称 (2).扩展名」……
    /// <para/>
    /// 有两种名字即使没有同名文件也不用，同样往后编号：「*.webm.mp4」是转码产物的名字；官方命名「内容 MD5_编号」但内容对不上 MD5 的，
    /// 会被 <see cref="ResolveBackgroundFile"/> 当作同内容文件。官方命名且内容相符、bg 里已有同内容文件时不再复制，直接返回这个名字。
    /// </summary>
    /// <param name="name">导入文件的原始文件名。</param>
    /// <param name="source">导入文件的只读流，须支持 Seek 与 Length；不会被释放。</param>
    /// <returns>保存在 bg 目录中的文件名；可能只是能解析到同内容文件的名字，实际文件名不同。</returns>
    /// <exception cref="IOException">复制失败（含这期间恰好出现同名文件），写了一半的文件已删除。</exception>
    private static async Task<string> ImportBackgroundFileAsync(string name, Stream source)
    {
        string bg = Path.Join(AppConfig.CacheFolder, "bg");
        Directory.CreateDirectory(bg);
        string baseName = Path.GetFileNameWithoutExtension(name);
        string extension = Path.GetExtension(name);
        for (int i = 0; ; i++)
        {
            string candidate = i == 0 ? name : $"{baseName} ({i}){extension}";
            string path = Path.Combine(bg, candidate);
            if (File.Exists(path))
            {
                if (await IsSameContentAsync(source, path))
                {
                    return candidate;
                }
                continue;
            }
            if (candidate.EndsWith(".webm.mp4", StringComparison.OrdinalIgnoreCase))
            {
                // 叫这个名字的新文件会被当成同名 webm 的转码产物：播放那个 webm 时改播它，校验通过后还会删掉 webm
                continue;
            }
            if (TryParseContentAddressedFileName(candidate, out string? md5, out _))
            {
                source.Position = 0;
                if (!Convert.ToHexString(await MD5.HashDataAsync(source)).Equals(md5, StringComparison.OrdinalIgnoreCase))
                {
                    // 沿用了官方文件名、内容却改过（如剪辑后没改名）：存成这个名字会顶替其他区服的同内容背景
                    continue;
                }
                if (ResolveBackgroundFile(path) is string existing && (!File.Exists(existing) || await IsSameContentAsync(source, existing)))
                {
                    // 同内容的文件已在 bg：其他区服的编号，或原片转码后只剩产物（existing 不存在）。不必再存一份，也免得再转一遍
                    return candidate;
                }
            }
            if (Path.GetExtension(path).Equals(".webm", StringComparison.OrdinalIgnoreCase) && File.Exists(VideoTranscodeService.GetTranscodedFilePath(path)))
            {
                // 原片转码后已删、只剩有损的转码产物，比不了内容，当作名字已被占用
                continue;
            }
            source.Position = 0;
            // CreateNew：万一这期间有同名文件出现，宁可报错也不覆盖
            FileStream dest = new(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 16, FileOptions.Asynchronous);
            try
            {
                await using (dest)
                {
                    await source.CopyToAsync(dest);
                }
            }
            catch
            {
                // 别在图库里留下写了一半的文件
                try { File.Delete(path); } catch { }
                throw;
            }
            return candidate;
        }
    }


    /// <summary>
    /// 导入的文件与 bg 里已有文件的内容是否完全相同。
    /// </summary>
    /// <param name="source">导入文件的流，须支持 Seek 与 Length；比较前会回到开头。</param>
    /// <param name="file">bg 里已有文件的完整路径。</param>
    /// <returns>长度与每个字节都相同时返回 true。</returns>
    private static async Task<bool> IsSameContentAsync(Stream source, string file)
    {
        // 已有文件可能正被背景播放读着，放开共享以免打不开
        await using var existing = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16, FileOptions.Asynchronous | FileOptions.SequentialScan);
        if (source.Length != existing.Length)
        {
            return false;
        }
        source.Position = 0;
        const int BufferSize = 1 << 16;
        byte[] sourceBuffer = new byte[BufferSize];
        byte[] existingBuffer = new byte[BufferSize];
        while (true)
        {
            int sourceRead = await source.ReadAtLeastAsync(sourceBuffer, BufferSize, throwOnEndOfStream: false);
            int existingRead = await existing.ReadAtLeastAsync(existingBuffer, BufferSize, throwOnEndOfStream: false);
            if (sourceRead != existingRead || !sourceBuffer.AsSpan(0, sourceRead).SequenceEqual(existingBuffer.AsSpan(0, existingRead)))
            {
                return false;
            }
            if (sourceRead < BufferSize)
            {
                return true;
            }
        }
    }


    /// <summary>
    /// 选择背景图文件
    /// </summary>
    /// <param name="xamlRoot"></param>
    /// <returns></returns>
    private async Task<string?> PickBackgroundFileAsync(XamlRoot xamlRoot)
    {
        var filter = new (string, string)[]
            {
                ("Image", ".bmp"),
                ("Image", ".jpg"),
                ("Image", ".png"),
                ("Image", ".webp"),
                ("Image", ".avif"),
                ("Image", ".jxl"),
                ("Video", ".mp4"),
                ("Video", ".mkv"),
                ("Video", ".webm"),
            };
        return await FileDialogHelper.PickSingleFileAsync(xamlRoot, filter);
    }



    /// <summary>
    /// 检查背景图文件是否可用
    /// </summary>
    /// <param name="file"></param>
    /// <returns></returns>
    private static async Task CheckBackgroundFileAvailableAsync(string file)
    {
        if (FileIsSupportedVideo(file))
        {
            // 0xC00D36C4
            using var source = MediaSource.CreateFromUri(new Uri(file));
            await source.OpenAsync();
        }
        else
        {
            // 0x88982F8B
            using var fs = File.OpenRead(file);
            var decoder = await BitmapDecoder.CreateAsync(fs.AsRandomAccessStream());
        }
    }


}
