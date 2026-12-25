using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml;
using Starward.Features.ComputerInfo;
using Starward.Frameworks;
using Starward.Helpers;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;


namespace Starward.Features.Setting;

/// <summary>
/// 「我的配置」页：只展示本机硬件信息，每次进入时重新读取。
/// </summary>
public sealed partial class ComputerInfoSetting : PageBase
{

    private readonly ILogger<ComputerInfoSetting> _logger = AppConfig.GetLogger<ComputerInfoSetting>();


    public ComputerInfoSetting()
    {
        InitializeComponent();
    }



    public List<ComputerInfoItem>? OperatingSystem { get; set => SetProperty(ref field, value); }

    public List<ComputerInfoItem>? DeviceModel { get; set => SetProperty(ref field, value); }

    public bool HasDeviceModel { get; set => SetProperty(ref field, value); }

    public List<ComputerInfoItem>? Processor { get; set => SetProperty(ref field, value); }

    public List<ComputerInfoItem>? GraphicsCards { get; set => SetProperty(ref field, value); }

    public List<ComputerInfoItem>? Memory { get; set => SetProperty(ref field, value); }

    public List<ComputerInfoItem>? Motherboard { get; set => SetProperty(ref field, value); }

    public List<ComputerInfoItem>? Displays { get; set => SetProperty(ref field, value); }

    public List<ComputerInfoItem>? Disks { get; set => SetProperty(ref field, value); }

    /// <summary>
    /// 全部类别都读取完才能复制，避免复制出不完整的内容
    /// </summary>
    public bool CanCopy { get; set => SetProperty(ref field, value); }



    protected override async void OnLoaded()
    {
        // 各类别分开读取、读到一项显示一项，某个设备响应慢或读取失败不影响其他类别
        await Task.WhenAll(
            LoadAsync(ComputerInfoReader.GetOperatingSystem, x => OperatingSystem = x),
            LoadDeviceModelAsync(),
            LoadAsync(ComputerInfoReader.GetProcessor, x => Processor = x),
            LoadAsync(ComputerInfoReader.GetGraphicsCards, x => GraphicsCards = x),
            LoadAsync(ComputerInfoReader.GetMemory, x => Memory = x),
            LoadAsync(ComputerInfoReader.GetMotherboard, x => Motherboard = x),
            LoadAsync(ComputerInfoReader.GetDisplays, x => Displays = x),
            LoadAsync(ComputerInfoReader.GetDisks, x => Disks = x));
        CanCopy = true;
    }



    /// <summary>
    /// 读取一个类别并显示，读不到时显示「未识别到」。
    /// </summary>
    /// <param name="read">读取方法，在后台线程执行</param>
    /// <param name="apply">把结果赋给对应属性，在 UI 线程执行</param>
    private async Task LoadAsync(Func<List<ComputerInfoItem>> read, Action<List<ComputerInfoItem>> apply)
    {
        List<ComputerInfoItem> items = await ReadAsync(read);
        if (items.Count == 0)
        {
            items = [new ComputerInfoItem { Name = Lang.ComputerInfoSetting_NotDetected }];
        }
        apply(items);
    }



    private async Task LoadDeviceModelAsync()
    {
        DeviceModel = await ReadAsync(ComputerInfoReader.GetDeviceModel);
        HasDeviceModel = DeviceModel.Count > 0;
    }



    private async Task<List<ComputerInfoItem>> ReadAsync(Func<List<ComputerInfoItem>> read)
    {
        try
        {
            return await Task.Run(read);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Read computer info: {Method}", read.Method.Name);
            return [];
        }
    }



    /// <summary>
    /// 把整页内容复制成纯文本，顺序与页面一致。
    /// </summary>
    private async void Button_Copy_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            string text = ComputerInfoText.FormatPlainText(
                (Lang.ComputerInfoSetting_OperatingSystem, OperatingSystem),
                (Lang.ComputerInfoSetting_DeviceModel, DeviceModel),
                (Lang.ComputerInfoSetting_Processor, Processor),
                (Lang.ComputerInfoSetting_GraphicsCard, GraphicsCards),
                (Lang.ComputerInfoSetting_Memory, Memory),
                (Lang.ComputerInfoSetting_Motherboard, Motherboard),
                (Lang.ComputerInfoSetting_Display, Displays),
                (Lang.ComputerInfoSetting_Storage, Disks));
            if (!await ClipboardHelper.SetTextAndFlushAsync(text))
            {
                InAppToast.MainWindow?.Error(Lang.ComputerInfoSetting_CopyFailed);
                return;
            }
            // 图标变成对勾约 1 秒，与其他复制按钮的反馈一致
            FontIcon_Copy.Glyph = "\uF78C";
            await Task.Delay(1000);
            FontIcon_Copy.Glyph = "\uE8C8";
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Copy computer info");
        }
    }


}
