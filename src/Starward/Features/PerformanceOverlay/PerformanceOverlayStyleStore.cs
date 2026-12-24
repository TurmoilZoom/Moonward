using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace Starward.Features.PerformanceOverlay;

/// <summary>可以选用的一个样式。</summary>
/// <param name="Id">标识，存进设置。</param>
/// <param name="Name">显示名称。</param>
/// <param name="Style">样式内容，不要改动，要改先 <see cref="PerformanceOverlayStyle.Clone"/>。</param>
/// <param name="IsCustom">是否为用户自己的样式，可以编辑和删除。</param>
internal sealed record PerformanceOverlayStyleItem(string Id, string Name, PerformanceOverlayStyle Style, bool IsCustom);


/// <summary>
/// 内置样式和用户自己的样式。用户的样式每个一份文件，放在数据目录下的 PerformanceOverlayStyles 文件夹。
/// 除 <see cref="ReadFileAsync"/> 外都在 UI 线程调用。
/// </summary>
internal sealed class PerformanceOverlayStyleStore
{

    /// <summary>用户样式的标识是它加上文件名（不含扩展名），与内置样式区分开。</summary>
    private const string CustomPrefix = "custom:";

    private const string Extension = ".json";

    private static readonly ILogger<PerformanceOverlayStyleStore> _logger = AppConfig.GetLogger<PerformanceOverlayStyleStore>();

    private static PerformanceOverlayStyleItem? _current;


    private PerformanceOverlayStyleStore() { }


    /// <summary>存放用户样式的文件夹，不一定存在。</summary>
    public static string Folder => Path.Join(AppConfig.UserDataFolder, "PerformanceOverlayStyles");


    /// <summary>正在使用的样式。选用的样式文件不见了或读不懂时，用默认样式。</summary>
    public static PerformanceOverlayStyleItem Current => _current ??= Find(AppConfig.PerformanceOverlayStyle) ?? CreateBuiltInItem(PerformanceOverlayBuiltInStyles.All[0]);


    /// <summary>全部样式，内置的在前，用户的按名称排列。每次都重新读文件，用户可能直接改了文件夹里的内容。</summary>
    public static List<PerformanceOverlayStyleItem> GetAll()
    {
        List<PerformanceOverlayStyleItem> items = [.. PerformanceOverlayBuiltInStyles.All.Select(CreateBuiltInItem)];
        if (Directory.Exists(Folder))
        {
            items.AddRange(Directory.EnumerateFiles(Folder, "*" + Extension)
                .Select(x => Find(CustomPrefix + Path.GetFileNameWithoutExtension(x)))
                .OfType<PerformanceOverlayStyleItem>()
                .OrderBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase));
        }
        _current = items.Find(x => string.Equals(x.Id, AppConfig.PerformanceOverlayStyle, StringComparison.OrdinalIgnoreCase));
        return items;
    }


    /// <summary>选用一个样式，背景不透明度一并改成它的。</summary>
    public static void Select(PerformanceOverlayStyleItem item)
    {
        AppConfig.PerformanceOverlayStyle = item.Id;
        AppConfig.PerformanceOverlayOpacity = item.Style.BackgroundOpacity;
        _current = item;
    }


    /// <summary>
    /// 保存用户的样式。
    /// </summary>
    /// <param name="style">样式，名称不能为空。</param>
    /// <param name="id">要覆盖的样式，新建时为 null。</param>
    /// <exception cref="PerformanceOverlayStyleException">有的项目超出了范围。</exception>
    public static PerformanceOverlayStyleItem Save(PerformanceOverlayStyle style, string? id = null)
    {
        byte[] content = style.ToJson();
        PerformanceOverlayStyle saved = PerformanceOverlayStyle.Parse(content);
        Directory.CreateDirectory(Folder);
        id ??= CustomPrefix + GetNewFileName(saved.Name);
        File.WriteAllBytes(GetPath(id), content);
        if (string.Equals(_current?.Id, id, StringComparison.OrdinalIgnoreCase))
        {
            _current = null;
        }
        return new PerformanceOverlayStyleItem(id, saved.Name, saved, true);
    }


    /// <summary>删除用户的样式，正在使用时改用默认样式。</summary>
    public static void Delete(PerformanceOverlayStyleItem item)
    {
        File.Delete(GetPath(item.Id));
        if (string.Equals(AppConfig.PerformanceOverlayStyle, item.Id, StringComparison.OrdinalIgnoreCase))
        {
            Select(CreateBuiltInItem(PerformanceOverlayBuiltInStyles.All[0]));
        }
    }


    /// <summary>
    /// 读取要导入的文件，支持哪些软件的见 <see cref="PerformanceOverlayImport"/>。
    /// </summary>
    /// <exception cref="PerformanceOverlayStyleException">内容不正确。</exception>
    public static async Task<PerformanceOverlayStyle> ReadFileAsync(string path)
    {
        if (new FileInfo(path).Length > PerformanceOverlayImport.MaxFileSize)
        {
            throw new PerformanceOverlayStyleException(null, null);
        }
        byte[] content = await File.ReadAllBytesAsync(path).ConfigureAwait(false);
        return PerformanceOverlayImport.Parse(content, Path.GetFileName(path));
    }


    /// <summary>可以给别人用的样式文件内容。内置样式的名称不在样式里，要补上。</summary>
    /// <param name="item">要导出的样式。</param>
    /// <param name="opacity">现在的背景不透明度（%），选用样式后可能又调整过。</param>
    public static byte[] Export(PerformanceOverlayStyleItem item, int opacity)
    {
        PerformanceOverlayStyle style = item.Style.Clone();
        style.Name = item.Name;
        style.BackgroundOpacity = Math.Clamp(opacity, 0, 100);
        return style.ToJson();
    }


    /// <summary>名称里能用作文件名的部分。</summary>
    public static string GetSafeFileName(string name)
    {
        string fileName = string.Concat(name.Select(x => Array.IndexOf(Path.GetInvalidFileNameChars(), x) < 0 ? x : '_')).Trim(' ', '.');
        // CON、NUL 这些是系统保留的设备名，加上下划线就没有问题
        return fileName.Length == 0 || fileName.Length <= 4 && fileName.All(char.IsAsciiLetterOrDigit) ? "_" + fileName : fileName;
    }


    private static string GetNewFileName(string name)
    {
        string baseName = GetSafeFileName(name);
        string fileName = baseName;
        for (int i = 2; File.Exists(Path.Join(Folder, fileName + Extension)); i++)
        {
            fileName = $"{baseName} ({i})";
        }
        return fileName;
    }


    /// <summary>按标识找样式。</summary>
    /// <returns>没有或读不懂时为 null。</returns>
    private static PerformanceOverlayStyleItem? Find(string id)
    {
        if (!id.StartsWith(CustomPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return PerformanceOverlayBuiltInStyles.Find(id) is PerformanceOverlayStyle builtIn ? CreateBuiltInItem((id, builtIn)) : null;
        }
        try
        {
            var file = new FileInfo(GetPath(id));
            if (file.Exists && file.Length <= PerformanceOverlayStyle.MaxFileSize)
            {
                PerformanceOverlayStyle style = PerformanceOverlayStyle.Parse(File.ReadAllBytes(file.FullName));
                return new PerformanceOverlayStyleItem(id, style.Name, style, true);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Read performance overlay style {id}", id);
        }
        return null;
    }


    private static string GetPath(string id) => Path.Join(Folder, Path.GetFileName(id[CustomPrefix.Length..]) + Extension);


    private static PerformanceOverlayStyleItem CreateBuiltInItem((string Id, PerformanceOverlayStyle Style) builtIn)
    {
        string name = builtIn.Id switch
        {
            "Horizontal" => Lang.PerformanceOverlay_StyleHorizontal,
            "Vertical" => Lang.PerformanceOverlay_StyleVertical,
            "Grouped" => Lang.PerformanceOverlay_StyleGrouped,
            "Bars" => Lang.PerformanceOverlay_StyleBars,
            "Tiles" => Lang.PerformanceOverlay_StyleTiles,
            "Graph" => Lang.PerformanceOverlay_StyleGraph,
            "Outline" => Lang.PerformanceOverlay_StyleOutline,
            "Light" => Lang.PerformanceOverlay_StyleLight,
            "Terminal" => Lang.PerformanceOverlay_StyleTerminal,
            "Sakura" => Lang.PerformanceOverlay_StyleSakura,
            "Aurora" => Lang.PerformanceOverlay_StyleAurora,
            "Crimson" => Lang.PerformanceOverlay_StyleCrimson,
            "Ice" => Lang.PerformanceOverlay_StyleIce,
            "Gold" => Lang.PerformanceOverlay_StyleGold,
            "Indigo" => Lang.PerformanceOverlay_StyleIndigo,
            _ => builtIn.Id,
        };
        return new PerformanceOverlayStyleItem(builtIn.Id, name, builtIn.Style, false);
    }

}
