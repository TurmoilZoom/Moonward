using CommunityToolkit.Mvvm.ComponentModel;
using Starward.Features.Codec;
using Starward.Features.ScreenRecord;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Windows.Storage;
using Windows.Storage.FileProperties;

namespace Starward.Features.Screenshot;

public partial class ScreenshotItem : ObservableObject
{

    public string Name { get; set; }

    public string FilePath { get; set; }

    public string FileName { get; set; }

    public string FileInfo { get; set => SetProperty(ref field, value); }

    public DateTime CreationTime { get; set; }

    public string CreationTimeText { get; set; }

    public string TimeMonthDay { get; set; }

    /// <summary>是否为录像。录像不能用图片查看器打开，也不能转换格式。</summary>
    public bool IsVideo { get; }

    public bool IsImage => !IsVideo;


    /// <summary>录像时长。绑定到界面时才读取，列表是虚拟化的，不会一次读完所有录像。</summary>
    public string? DurationText
    {
        get
        {
            if (IsVideo && !_videoInfoRequested)
            {
                _videoInfoRequested = true;
                _ = UpdateVideoInfoAsync();
            }
            return field;
        }
        private set => SetProperty(ref field, value);
    }


    public ScreenshotItem(string file)
    {
        FilePath = file;
        FileName = Path.GetFileName(file);
        Name = Path.GetFileNameWithoutExtension(file);
        IsVideo = ScreenshotHelper.IsRecording(file);
        if (TryParseCreationTime(Name, out var time))
        {
            CreationTime = time;
        }
        else
        {
            var info = new FileInfo(file);
            CreationTime = info.CreationTime;
            FileInfo = GetFileInfo(info);
            _fileInfoSet = true;
        }
        CreationTimeText = CreationTime.ToString("yyyy-MM-dd HH:mm:ss");
        TimeMonthDay = CreationTime.ToString("yyyy-MM-dd");
    }



    public static bool TryParseCreationTime(string name, out DateTime time)
    {
        // starward
        if (DateTime.TryParseExact(StarwardNameRegex().Match(name).Value, "yyyyMMdd_HHmmssff", null, DateTimeStyles.None, out time))
        {
            return true;
        }
        // genshin zzz
        if (DateTime.TryParseExact(name, "yyyyMMddHHmmss", null, DateTimeStyles.None, out time))
        {
            return true;
        }
        // star rail
        if (name.StartsWith("StarRail_Image_"))
        {
            if (int.TryParse(name["StarRail_Image_".Length..], out int ts))
            {
                time = DateTimeOffset.FromUnixTimeSeconds(ts).LocalDateTime;
                return true;
            }
        }
        // honkai 3rd
        if (DateTime.TryParseExact(name[..Math.Min(19, name.Length)], "yyyy-MM-dd-HH-mm-ss", null, DateTimeStyles.None, out time))
        {
            return true;
        }
        // cloud genshin
        if (name.StartsWith("GenshinlmpactPhoto "))
        {
            return DateTime.TryParseExact(name["GenshinlmpactPhoto ".Length..], "yyyy_MM_dd HH_mm_ss", null, DateTimeStyles.None, out time);
        }
        // nvidia
        if (DateTime.TryParseExact(NvidiaNameRegex().Match(name).Value, "yyyy.MM.dd - HH.mm.ss.ff", null, DateTimeStyles.None, out time))
        {
            return true;
        }
        // xbox
        if (DateTime.TryParseExact(XBoxNameRegex().Match(name).Value, "yyyy_M_d H_mm_ss", null, DateTimeStyles.None, out time))
        {
            return true;
        }

        return false;
    }


    [GeneratedRegex(@"\d{8}_\d{8}")]
    private static partial Regex StarwardNameRegex();


    [GeneratedRegex(@"\d{4}\.\d{2}\.\d{2} - \d{2}\.\d{2}\.\d{2}\.\d+")]
    private static partial Regex NvidiaNameRegex();


    [GeneratedRegex(@"\d{4}_\d{1,2}_\d{1,2} \d{1,2}_\d{2}_\d{2}")]
    private static partial Regex XBoxNameRegex();




    private static string GetFileInfo(FileInfo info)
    {
        const double KB = 1 << 10, MB = 1 << 20;
        string ext = info.Extension.Replace(".", "").ToUpper();
        string size = info.Length >= MB ? $"{info.Length / MB:F2} MB" : $"{info.Length / KB:F2} KB";
        return $"{ext}  {size}".Trim();
    }


    private bool _fileInfoSet = false;

    private bool _updatedPixelSize = false;

    private bool _videoInfoRequested = false;


    /// <summary>读取录像的时长和分辨率。须在 UI 线程调用，读完后更新绑定的属性。</summary>
    private async Task UpdateVideoInfoAsync()
    {
        try
        {
            StorageFile file = await StorageFile.GetFileFromPathAsync(FilePath);
            VideoProperties properties = await file.Properties.GetVideoPropertiesAsync();
            if (properties.Duration > TimeSpan.Zero)
            {
                DurationText = ScreenRecordService.FormatDuration(properties.Duration);
            }
            if (properties.Width > 0 && properties.Height > 0 && !_updatedPixelSize)
            {
                FileInfo = $"{FileInfo ?? GetFileInfo(new FileInfo(FilePath))}  {properties.Width} x {properties.Height}";
                _fileInfoSet = true;
                _updatedPixelSize = true;
            }
        }
        catch { }
    }


    public async void UpdatePixelSize()
    {
        try
        {
            if (_updatedPixelSize)
            {
                return;
            }
            if (!_fileInfoSet)
            {
                var info = new FileInfo(FilePath);
                FileInfo = GetFileInfo(info);
                _fileInfoSet = true;
            }
            if (IsVideo)
            {
                await UpdateVideoInfoAsync();
                return;
            }
            (uint width, uint height) = await ImageLoader.GetImagePixelSizeAsync(FilePath);
            if (width > 0 && height > 0)
            {
                FileInfo = $"{FileInfo}  {width} x {height}";
                _updatedPixelSize = true;
            }
        }
        catch { }
    }

}


public class ScreenshotItemGroup : ObservableCollection<ScreenshotItem>
{

    public string Header { get; set; }


    public ScreenshotItemGroup(string header, IEnumerable<ScreenshotItem> list) : base(list)
    {
        Header = header;
    }

    public ScreenshotItemGroup(string header) : base()
    {
        Header = header;
    }

}