using Microsoft.Extensions.Logging;
using Starward.Core;
using Starward.Core.HoYoPlay;
using Starward.Features.GameLauncher;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text.Json;
using System.Threading.Tasks;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.Storage.FileProperties;
using Windows.Storage.Streams;

namespace Starward.Features.CustomGame;

/// <summary>
/// 自定义游戏（不由 HoYoPlay 接口下发、用户自己添加）的增删改查、图标导入与启动。
/// <para>
/// 每个自定义游戏占用一个 <see cref="GameBiz"/>（<c>custom_{id}</c>），因此安装目录、背景、启动参数、
/// 游玩时长等按区服保存的设置可以直接复用，不需要新增数据库表和设置键。
/// </para>
/// </summary>
public static class CustomGameService
{

    private static readonly ILogger _logger = AppConfig.GetLogger<CustomGameInfo>();


    /// <summary>
    /// 自定义游戏区服的前缀。
    /// </summary>
    public const string GameBizPrefix = "custom_";


    /// <summary>
    /// 图标落盘尺寸。与顶部图标栏 40 DIP 在 200% 缩放下的物理像素相当，留出余量又不至于太大。
    /// </summary>
    public const int IconSize = 256;


    /// <summary>
    /// 全部自定义游戏的内存副本，避免每次查询都读设置、反序列化。
    /// </summary>
    private static List<CustomGameInfo>? _cache;


    /// <summary>
    /// 由内部 id 拼出区服值。
    /// </summary>
    /// <param name="id">自定义游戏 id。</param>
    /// <returns>形如 <c>custom_ab12…</c> 的区服。</returns>
    public static GameBiz ToGameBiz(string id) => new(GameBizPrefix + id);


    /// <summary>
    /// 从区服值取回内部 id。
    /// </summary>
    /// <param name="gameBiz">区服。</param>
    /// <param name="id">内部 id；不是自定义游戏时为 <see langword="null"/>。</param>
    /// <returns>是自定义游戏区服时返回 <see langword="true"/>。</returns>
    public static bool TryGetId(GameBiz gameBiz, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out string? id)
    {
        id = gameBiz.IsCustom ? gameBiz.CustomGameId : null;
        return !string.IsNullOrEmpty(id);
    }


    /// <summary>
    /// 自定义游戏区服对应的 <see cref="GameId"/>。页面导航与背景控件都按 <see cref="GameId"/> 传参，
    /// 官方接口不会返回自定义游戏，这里用本地数据造一个，Id 与区服一一对应。
    /// </summary>
    /// <param name="gameBiz">自定义游戏区服。</param>
    /// <returns>合成后的 <see cref="GameId"/>；不是自定义游戏时为 <see langword="null"/>。</returns>
    public static GameId? CreateGameId(GameBiz gameBiz)
    {
        if (TryGetId(gameBiz, out string? id))
        {
            return new GameId { Id = GameBizPrefix + id, GameBiz = gameBiz };
        }
        return null;
    }


    /// <summary>
    /// 读取全部自定义游戏。
    /// </summary>
    /// <returns>按添加顺序排列的列表；数据损坏时为空列表。</returns>
    public static List<CustomGameInfo> GetAll()
    {
        if (_cache is not null)
        {
            return _cache;
        }
        string? json = AppConfig.CustomGames;
        if (string.IsNullOrWhiteSpace(json))
        {
            return _cache = [];
        }
        try
        {
            return _cache = JsonSerializer.Deserialize(json, CustomGameJsonContext.Default.ListCustomGameInfo) ?? [];
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Deserialize custom games");
            return _cache = [];
        }
    }


    /// <summary>
    /// 保存全部自定义游戏。
    /// </summary>
    /// <param name="list">要保存的列表。</param>
    public static void Save(List<CustomGameInfo> list)
    {
        _cache = list;
        try
        {
            AppConfig.CustomGames = JsonSerializer.Serialize(list, CustomGameJsonContext.Default.ListCustomGameInfo);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Save custom games");
        }
    }


    /// <summary>
    /// 取指定区服对应的自定义游戏。
    /// </summary>
    /// <param name="gameBiz">区服。</param>
    /// <returns>找不到时为 <see langword="null"/>。</returns>
    public static CustomGameInfo? Get(GameBiz gameBiz)
    {
        if (!TryGetId(gameBiz, out string? id))
        {
            return null;
        }
        return GetAll().FirstOrDefault(x => string.Equals(x.Id, id, StringComparison.OrdinalIgnoreCase));
    }


    /// <summary>
    /// 自定义游戏的显示名称，取不到时为空字符串。
    /// </summary>
    /// <param name="gameBiz">区服。</param>
    /// <returns>显示名称。</returns>
    public static string GetName(GameBiz gameBiz) => Get(gameBiz)?.Name ?? "";


    /// <summary>
    /// 自定义游戏的可执行文件名（含 <c>.exe</c>），按进程名查找、记录游玩时长用。
    /// </summary>
    /// <param name="gameBiz">区服。</param>
    /// <returns>文件名；找不到时为 <see langword="null"/>。</returns>
    public static string? GetExeName(GameBiz gameBiz)
    {
        string? path = Get(gameBiz)?.ExePath;
        return string.IsNullOrWhiteSpace(path) ? null : Path.GetFileName(path);
    }


    /// <summary>
    /// 图标目录：数据目录下的 <c>custom_game\icons</c>。
    /// </summary>
    public static string GetIconFolder() => Path.Join(AppConfig.CacheFolder, "custom_game", "icons");


    /// <summary>
    /// 图标文件的完整路径。
    /// </summary>
    /// <param name="id">自定义游戏 id。</param>
    /// <returns>形如 <c>{数据目录}\custom_game\icons\{id}.png</c> 的路径。</returns>
    public static string GetIconPath(string id) => Path.Join(GetIconFolder(), id + ".png");


    /// <summary>
    /// 图标的完整路径，供界面直接用 <see cref="Microsoft.UI.Xaml.Media.Imaging.BitmapImage"/> 加载。
    /// <para>
    /// 不要转成 <c>AbsoluteUri</c> 字符串：数据目录可能带非 ASCII 字符，转义成 <c>%E8%BE%93…</c> 后
    /// WinUI 解析该 <c>file:///</c> 地址会解码失败，图标位留空。直接给绝对路径（与首页背景的用法一致）才可靠。
    /// </para>
    /// </summary>
    /// <param name="info">自定义游戏。</param>
    /// <returns>图标路径；文件不存在时为 <see langword="null"/>。</returns>
    public static string? GetIconFilePath(CustomGameInfo? info)
    {
        if (info is null)
        {
            return null;
        }
        string path = GetIconPath(info.Id);
        return File.Exists(path) ? path : null;
    }


    /// <summary>
    /// 新增一个自定义游戏：登记 id、导入图标，并把安装目录写进按区服保存的设置。
    /// </summary>
    /// <param name="name">显示名称。</param>
    /// <param name="exePath">可执行文件完整路径。</param>
    /// <param name="arguments">启动参数，可为空。</param>
    /// <param name="iconSource">用户选择的图标图片路径；为空时从 exe 提取。</param>
    /// <param name="backgroundFile">已导入数据目录 <c>bg</c> 的背景文件名，可为空。</param>
    /// <returns>新建的自定义游戏。</returns>
    public static async Task<CustomGameInfo> AddAsync(string name, string exePath, string? arguments, string? iconSource, string? backgroundFile)
    {
        string id = Guid.NewGuid().ToString("N");
        CustomGameInfo info = new()
        {
            Id = id,
            Name = string.IsNullOrWhiteSpace(name) ? Path.GetFileNameWithoutExtension(exePath) : name.Trim(),
            ExePath = Path.GetFullPath(exePath),
            Arguments = string.IsNullOrWhiteSpace(arguments) ? null : arguments.Trim(),
            BackgroundFile = backgroundFile,
        };
        string? iconPath = null;
        if (!string.IsNullOrWhiteSpace(iconSource) && File.Exists(iconSource))
        {
            iconPath = await ImportIconAsync(iconSource, id);
        }
        iconPath ??= await ExtractIconAsync(info.ExePath, id);
        info.IconFile = iconPath is null ? null : Path.GetFileName(iconPath);

        List<CustomGameInfo> list = [.. GetAll(), info];
        Save(list);

        GameBiz biz = info.GameBiz;
        GameLauncherService.ChangeGameInstallPath(biz, Path.GetDirectoryName(info.ExePath));
        if (!string.IsNullOrWhiteSpace(backgroundFile))
        {
            AppConfig.SetCustomBg(biz, backgroundFile);
            AppConfig.SetEnableCustomBg(biz, true);
            AppConfig.SetBg(biz, backgroundFile);
        }
        // 固定到顶部图标栏，添加后立刻可以点开（触发 GameSelector 的待选列表写回由它自己负责）
        List<string> selected = AppConfig.SelectedGameBizs?.Split(',', StringSplitOptions.RemoveEmptyEntries).Distinct().ToList() ?? [];
        if (!selected.Contains(biz.Value))
        {
            selected.Add(biz.Value);
            AppConfig.SelectedGameBizs = string.Join(',', selected);
        }
        return info;
    }


    /// <summary>
    /// 删除自定义游戏及其图标、安装目录记录。只清记录，不删游戏文件本身。
    /// </summary>
    /// <param name="id">自定义游戏 id。</param>
    public static void Remove(string id)
    {
        List<CustomGameInfo> list = GetAll();
        if (list.FirstOrDefault(x => string.Equals(x.Id, id, StringComparison.OrdinalIgnoreCase)) is not CustomGameInfo info)
        {
            return;
        }
        Save([.. list.Where(x => !ReferenceEquals(x, info))]);

        GameBiz biz = info.GameBiz;
        GameLauncherService.ChangeGameInstallPath(biz, null);
        AppConfig.SetCustomBg(biz, null);
        AppConfig.SetEnableCustomBg(biz, false);
        AppConfig.SetBg(biz, null);
        List<string> selected = AppConfig.SelectedGameBizs?.Split(',', StringSplitOptions.RemoveEmptyEntries)
                                                          .Where(x => x != biz.Value)
                                                          .ToList() ?? [];
        AppConfig.SelectedGameBizs = string.Join(',', selected);
        try
        {
            File.Delete(GetIconPath(info.Id));
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Delete custom game icon ({Id})", info.Id);
        }
    }


    /// <summary>
    /// 启动自定义游戏。
    /// </summary>
    /// <param name="info">自定义游戏。</param>
    /// <returns>启动的进程；拿不到进程时为 <see langword="null"/>。</returns>
    /// <exception cref="FileNotFoundException">exe 不存在。</exception>
    public static Process? Start(CustomGameInfo info)
    {
        if (!File.Exists(info.ExePath))
        {
            throw new FileNotFoundException("Custom game exe not found", info.ExePath);
        }
        string workDir = !string.IsNullOrWhiteSpace(info.WorkingDirectory) && Directory.Exists(info.WorkingDirectory)
            ? info.WorkingDirectory!
            : Path.GetDirectoryName(info.ExePath)!;
        _logger.LogInformation("Start custom game ({Id})\r\npath: {exe}\r\narg: {arg}", info.Id, info.ExePath, info.Arguments);
        ProcessStartInfo psi = new()
        {
            FileName = info.ExePath,
            Arguments = info.Arguments,
            WorkingDirectory = workDir,
            UseShellExecute = true,
        };
        return Process.Start(psi);
    }


    #region 图标


    /// <summary>
    /// 从可执行文件提取图标并转成方形 PNG 存盘。
    /// <para>
    /// 先按 256 尺寸取 exe 里最大的图标资源（<c>PrivateExtractIcons</c>，尽量拿到原生的 256px 大图标），
    /// 拿不到再退到 shell 缩略图。两路都失败时返回 <see langword="null"/>，界面用内置图标。
    /// </para>
    /// </summary>
    /// <param name="exePath">可执行文件路径。</param>
    /// <param name="id">自定义游戏 id。</param>
    /// <returns>保存后的图标完整路径；提取失败时为 <see langword="null"/>。</returns>
    public static async Task<string?> ExtractIconAsync(string exePath, string id)
    {
        try
        {
            byte[]? png = await BuildIconPngAsync(exePath);
            if (png is null)
            {
                _logger.LogWarning("No icon could be extracted from {Path}", exePath);
                return null;
            }
            string path = GetIconPath(id);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await File.WriteAllBytesAsync(path, png);
            return path;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Extract icon ({Path})", exePath);
            return null;
        }
    }


    /// <summary>
    /// 取一个文件的图标并转成方形 PNG 字节（不落盘），供对话框预览。
    /// </summary>
    /// <param name="path">exe / dll / .ico / 图片。</param>
    /// <returns>PNG 字节；取不到时为 <see langword="null"/>。</returns>
    public static async Task<byte[]?> BuildIconPngAsync(string path)
    {
        if (!File.Exists(path))
        {
            return null;
        }
        byte[]? png = await TryExtractIconPngAsync(path);
        if (png is not null)
        {
            return png;
        }
        if (Path.GetExtension(path).Equals(".exe", StringComparison.OrdinalIgnoreCase)
            || Path.GetExtension(path).Equals(".dll", StringComparison.OrdinalIgnoreCase))
        {
            return await TryExtractThumbnailPngAsync(path);
        }
        // 普通图片：直接裁剪成方形
        try
        {
            await using FileStream fs = File.OpenRead(path);
            BitmapDecoder decoder = await BitmapDecoder.CreateAsync(fs.AsRandomAccessStream());
            return await ToSquarePngAsync(decoder);
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Read icon image ({Path})", path);
            return null;
        }
    }


    /// <summary>
    /// 把一个文件的图标导出成临时 PNG 供预览。
    /// </summary>
    /// <param name="path">图标来源（exe / ico / 图片）。</param>
    /// <returns>预览图的绝对路径（不是 <c>file:///</c> 地址，理由见 <see cref="GetIconFilePath"/>）；取不到时为 <see langword="null"/>。</returns>
    public static async Task<string?> CreateIconPreviewFileAsync(string path)
    {
        try
        {
            byte[]? png = await BuildIconPngAsync(path);
            if (png is null)
            {
                return null;
            }
            string folder = Path.Join(AppConfig.CacheFolder, "custom_game", "preview");
            Directory.CreateDirectory(folder);
            string file = Path.Join(folder, $"{Guid.NewGuid():N}.png");
            await File.WriteAllBytesAsync(file, png);
            return file;
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Create icon preview ({Path})", path);
            return null;
        }
    }


    /// <summary>
    /// 视频首帧缩略图的存放目录。
    /// </summary>
    public static string GetCoverFolder() => Path.Join(AppConfig.CacheFolder, "custom_game", "covers");


    /// <summary>
    /// 取视频首帧并落成 PNG，返回图片路径；已有缓存直接返回。
    /// <para>
    /// 走 shell 缩略图（与抽卡、好感壁纸取视频封面的同一条路），不自己起 <c>MediaPlayer</c>：
    /// 卡片只需要一张静帧，解码器重建代价太大。
    /// </para>
    /// </summary>
    /// <param name="videoFile">视频文件完整路径。</param>
    /// <returns>首帧 PNG 路径；取不到时为 <see langword="null"/>。</returns>
    public static async Task<string?> GetVideoCoverAsync(string videoFile)
    {
        try
        {
            if (!File.Exists(videoFile))
            {
                return null;
            }
            string folder = GetCoverFolder();
            Directory.CreateDirectory(folder);
            // 缓存名按视频路径 + 长度 + 写入时间算：换了背景或视频更新都会重新生成
            FileInfo info = new(videoFile);
            string key = $"{videoFile.ToLowerInvariant()}|{info.Length}|{info.LastWriteTimeUtc.Ticks}";
            string hash = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(key)))[..16];
            string target = Path.Join(folder, hash + ".jpg");
            if (File.Exists(target))
            {
                return target;
            }
            StorageFile file = await StorageFile.GetFileFromPathAsync(videoFile);
            using StorageItemThumbnail thumb = await file.GetThumbnailAsync(ThumbnailMode.SingleItem, 480, ThumbnailOptions.UseCurrentScale);
            if (thumb is null || thumb.Size == 0)
            {
                return null;
            }
            // 先写临时文件再改名：正式名一出现就是完整图，卡片不会读到半张
            string temp = target + ".tmp";
            await using (FileStream fs = new(temp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                await thumb.AsStreamForRead().CopyToAsync(fs);
            }
            File.Move(temp, target, true);
            return target;
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Get video cover ({Path})", videoFile);
            return null;
        }
    }



    /// <summary>
    /// 把图标来源（用户选的图片 / .ico / exe）转成方形 PNG 存到数据目录。
    /// </summary>
    /// <param name="imagePath">图标来源路径：png / jpg / webp / bmp / ico / exe。</param>
    /// <param name="id">自定义游戏 id。</param>
    /// <returns>保存后的图标完整路径；解码失败时为 <see langword="null"/>。</returns>
    public static async Task<string?> ImportIconAsync(string imagePath, string id)
    {
        try
        {
            byte[]? png = await BuildIconPngAsync(imagePath);
            if (png is null)
            {
                _logger.LogWarning("Cannot read icon from {Path}", imagePath);
                return null;
            }
            string path = GetIconPath(id);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await File.WriteAllBytesAsync(path, png);
            return path;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Import icon ({Path})", imagePath);
            return null;
        }
    }


    /// <summary>
    /// 把任意图片压成 <see cref="IconSize"/> 见方的 PNG：等比缩放后居中，四周补透明，
    /// 这样非正方形的图标在 40×40 的图标栏里不会被拉变形。
    /// </summary>
    /// <param name="decoder">已打开的图片解码器。</param>
    /// <returns>PNG 字节。</returns>
    private static async Task<byte[]> ToSquarePngAsync(BitmapDecoder decoder)
    {
        double w = decoder.PixelWidth, h = decoder.PixelHeight;
        double scale = Math.Min(IconSize / w, IconSize / h);
        int dw = Math.Max(1, (int)Math.Round(w * scale));
        int dh = Math.Max(1, (int)Math.Round(h * scale));
        BitmapTransform transform = new()
        {
            ScaledWidth = (uint)dw,
            ScaledHeight = (uint)dh,
            InterpolationMode = BitmapInterpolationMode.Fant,
        };
        using SoftwareBitmap scaled = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied,
                                                                           transform, ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.DoNotColorManage);
        return await ComposeSquarePngAsync(scaled);
    }


    /// <summary>
    /// 把位图居中画到 <see cref="IconSize"/> 见方的透明画布上并编码成 PNG。
    /// </summary>
    /// <param name="bitmap">源位图（边长不超过 <see cref="IconSize"/>）。</param>
    /// <returns>PNG 字节。</returns>
    private static async Task<byte[]> ComposeSquarePngAsync(SoftwareBitmap bitmap)
    {
        int w = Math.Min(bitmap.PixelWidth, IconSize);
        int h = Math.Min(bitmap.PixelHeight, IconSize);
        byte[] source = new byte[w * h * 4];
        bitmap.CopyToBuffer(source.AsBuffer());
        int stride = w * 4;
        int offsetX = (IconSize - w) / 2;
        int offsetY = (IconSize - h) / 2;
        byte[] canvas = new byte[IconSize * IconSize * 4];
        int canvasStride = IconSize * 4;
        for (int y = 0; y < h; y++)
        {
            System.Buffer.BlockCopy(source, y * stride, canvas, (y + offsetY) * canvasStride + offsetX * 4, stride);
        }
        // 用系统编码器（WIC）写 PNG：与项目里截图、缩略图落盘走同一条链路，WinUI 一定能解回来
        using SoftwareBitmap square = SoftwareBitmap.CreateCopyFromBuffer(canvas.AsBuffer(), BitmapPixelFormat.Bgra8, IconSize, IconSize, BitmapAlphaMode.Premultiplied);
        return await EncodePngAsync(square);
    }


    /// <summary>
    /// 用系统 PNG 编码器把位图编码成字节。
    /// </summary>
    /// <param name="bitmap">待编码位图。</param>
    /// <returns>PNG 字节。</returns>
    private static async Task<byte[]> EncodePngAsync(SoftwareBitmap bitmap)
    {
        InMemoryRandomAccessStream stream = new();
        BitmapEncoder encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, stream);
        encoder.SetSoftwareBitmap(bitmap);
        await encoder.FlushAsync();
        stream.Seek(0);
        using var ms = new MemoryStream();
        await stream.AsStreamForRead().CopyToAsync(ms);
        return ms.ToArray();
    }


    /// <summary>
    /// 用 <c>PrivateExtractIcons</c> 取 exe / ico / dll 里尺寸最接近 <see cref="IconSize"/> 的图标，
    /// 转成方形 PNG。失败时返回 <see langword="null"/>。
    /// </summary>
    /// <param name="path">图标来源文件。</param>
    /// <returns>PNG 字节。</returns>
    private static async Task<byte[]?> TryExtractIconPngAsync(string path)
    {
        // 从大到小试：能拿到 256 就直接用，否则用 64 之类的中等图标放大，避免 32 像素糊成一片
        foreach (int size in (int[])[IconSize, 128, 64, 48, 32])
        {
            nint[] hIcons = new nint[1];
            try
            {
                uint count = PrivateExtractIcons(path, 0, size, size, hIcons, null, 1, LR_DEFAULTCOLOR);
                if (count == 0 || hIcons[0] == 0)
                {
                    continue;
                }
                byte[]? png = await HIconToSquarePngAsync(hIcons[0]);
                if (png is not null)
                {
                    return png;
                }
            }
            finally
            {
                if (hIcons[0] != 0)
                {
                    DestroyIcon(hIcons[0]);
                }
            }
        }
        return null;
    }


    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint PrivateExtractIcons(string szFileName, int nIconIndex, int cxIcon, int cyIcon,
                                                   nint[] phicon, uint[]? piconid, uint nIcons, uint flags);


    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(nint hIcon);


    private const uint LR_DEFAULTCOLOR = 0x00000000;


    [StructLayout(LayoutKind.Sequential)]
    private struct ICONINFO
    {
        public bool fIcon;
        public int xHotspot;
        public int yHotspot;
        public nint hbmMask;
        public nint hbmColor;
    }


    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAP
    {
        public int bmType;
        public int bmWidth;
        public int bmHeight;
        public int bmWidthBytes;
        public ushort bmPlanes;
        public ushort bmBitsPixel;
        public nint bmBits;
    }


    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFOHEADER
    {
        public uint biSize;
        public int biWidth;
        public int biHeight;
        public ushort biPlanes;
        public ushort biBitCount;
        public uint biCompression;
        public uint biSizeImage;
        public int biXPelsPerMeter;
        public int biYPelsPerMeter;
        public uint biClrUsed;
        public uint biClrImportant;
    }


    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool GetIconInfo(nint hIcon, out ICONINFO piconinfo);


    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern int GetObject(nint h, int c, out BITMAP pv);


    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern nint CreateCompatibleDC(nint hdc);


    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern bool DeleteDC(nint hdc);


    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern nint SelectObject(nint hdc, nint h);


    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern bool DeleteObject(nint ho);


    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern int GetDIBits(nint hdc, nint hbm, uint start, uint cLines, byte[] lpvBits, ref BITMAPINFOHEADER lpbmi, uint usage);


    /// <summary>
    /// 把 HICON 转成方形 PNG（居中补透明）。图标没有 alpha 通道时按「黑底即透明」处理——32 位图标
    /// 通常已带 alpha，少数老格式靠掩码；这里只处理带 alpha 的情况，其余按原色保留。
    /// </summary>
    /// <param name="hIcon">图标句柄，由调用方负责 DestroyIcon。</param>
    /// <returns>PNG 字节；读取失败时为 <see langword="null"/>。</returns>
    private static async Task<byte[]?> HIconToSquarePngAsync(nint hIcon)
    {
        if (!GetIconInfo(hIcon, out ICONINFO info))
        {
            return null;
        }
        nint hdc = 0, old = 0;
        try
        {
            if (GetObject(info.hbmColor, Marshal.SizeOf<BITMAP>(), out BITMAP bmp) == 0 || bmp.bmWidth <= 0 || bmp.bmHeight <= 0)
            {
                return null;
            }
            int w = bmp.bmWidth, h = bmp.bmHeight;
            BITMAPINFOHEADER header = new()
            {
                biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
                biWidth = w,
                biHeight = -h,
                biPlanes = 1,
                biBitCount = 32,
                biCompression = 0,
            };
            byte[] pixels = new byte[w * h * 4];
            hdc = CreateCompatibleDC(0);
            if (hdc == 0)
            {
                return null;
            }
            old = SelectObject(hdc, info.hbmColor);
            if (GetDIBits(hdc, info.hbmColor, 0, (uint)h, pixels, ref header, 0) == 0)
            {
                return null;
            }
            // 没有 alpha 的图标（全 0）按不透明处理，否则会被画成完全透明
            bool hasAlpha = false;
            for (int i = 3; i < pixels.Length; i += 4)
            {
                if (pixels[i] != 0)
                {
                    hasAlpha = true;
                    break;
                }
            }
            if (!hasAlpha)
            {
                for (int i = 0; i < pixels.Length; i += 4)
                {
                    pixels[i + 3] = 255;
                }
            }
            // 居中贴到方形画布
            int offsetX = (IconSize - w) / 2;
            int offsetY = (IconSize - h) / 2;
            byte[] canvas = new byte[IconSize * IconSize * 4];
            int stride = w * 4;
            int canvasStride = IconSize * 4;
            for (int y = 0; y < h; y++)
            {
                int dy = y + offsetY;
                if (dy < 0 || dy >= IconSize)
                {
                    continue;
                }
                int copyW = Math.Min(w, IconSize);
                System.Buffer.BlockCopy(pixels, y * stride, canvas, dy * canvasStride + offsetX * 4, copyW * 4);
            }
            using SoftwareBitmap square = SoftwareBitmap.CreateCopyFromBuffer(canvas.AsBuffer(), BitmapPixelFormat.Bgra8, IconSize, IconSize, BitmapAlphaMode.Premultiplied);
            return await EncodePngAsync(square);
        }
        finally
        {
            if (hdc != 0)
            {
                if (old != 0)
                {
                    SelectObject(hdc, old);
                }
                DeleteDC(hdc);
            }
            if (info.hbmColor != 0)
            {
                DeleteObject(info.hbmColor);
            }
            if (info.hbmMask != 0)
            {
                DeleteObject(info.hbmMask);
            }
        }
    }


    /// <summary>
    /// 兜底：用 shell 缩略图取图标（部分 exe 没有图标资源，shell 会返回默认程序图标）。
    /// </summary>
    /// <param name="exePath">可执行文件路径。</param>
    /// <returns>PNG 字节；取不到时为 <see langword="null"/>。</returns>
    private static async Task<byte[]?> TryExtractThumbnailPngAsync(string exePath)
    {
        try
        {
            StorageFile file = await StorageFile.GetFileFromPathAsync(exePath);
            using StorageItemThumbnail thumb = await file.GetThumbnailAsync(ThumbnailMode.SingleItem, IconSize, ThumbnailOptions.UseCurrentScale);
            if (thumb is null || thumb.Size == 0)
            {
                return null;
            }
            BitmapDecoder decoder = await BitmapDecoder.CreateAsync(thumb);
            return await ToSquarePngAsync(decoder);
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Extract thumbnail icon ({Path})", exePath);
            return null;
        }
    }


    #endregion


}
