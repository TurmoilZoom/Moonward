using CommunityToolkit.Mvvm.Messaging;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml;
using Starward.Features.ComputerInfo;
using Starward.Features.ViewHost;
using Starward.Frameworks;
using Starward.Helpers;
using System;
using System.Collections.Generic;
using System.Linq;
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


    /// <summary>
    /// 硬件加速 GPU 调度所在的设置页。Win10 直接在「图形设置」里；Win11 在它的下一级，
    /// 这里用的是下一级的地址，但 26300 上实测只会打开「图形设置」，还要再点「高级图形设置」。
    /// </summary>
    private string GraphicsSettingsUri => System.OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000) ? "ms-settings:display-advancedgraphics-default" : "ms-settings:display-advancedgraphics";

    private string GraphicsSettingsDescription => ComputerInfoReader.HasWindowedGameOptimization ? Lang.ComputerInfoSetting_ChangeGraphics : Lang.ComputerInfoSetting_ChangeHardwareScheduling;



    protected override async void OnLoaded()
    {
        // 去 Windows 设置改完窗口化游戏优化、刷新率或 HDR 回来时更新对应的卡片
        WeakReferenceMessenger.Default.Register<MainWindowStateChangedMessage>(this, (_, message) =>
        {
            if (message.Activate)
            {
                _ = RefreshAsync(ComputerInfoReader.GetOperatingSystem, () => OperatingSystem, x => OperatingSystem = x);
                _ = RefreshAsync(ComputerInfoReader.GetDisplays, () => Displays, x => Displays = x);
            }
        });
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



    protected override void OnUnloaded()
    {
        WeakReferenceMessenger.Default.UnregisterAll(this);
    }



    /// <summary>
    /// 重新读取一个类别，有变化才更新界面；还没有显示过或读不到时保留原来的内容。
    /// </summary>
    /// <param name="read">读取方法，在后台线程执行</param>
    /// <param name="current">取得正在显示的内容，在 UI 线程执行</param>
    /// <param name="apply">把结果赋给对应属性，在 UI 线程执行</param>
    private async Task RefreshAsync(Func<List<ComputerInfoItem>> read, Func<List<ComputerInfoItem>?> current, Action<List<ComputerInfoItem>> apply)
    {
        List<ComputerInfoItem> items = await ReadAsync(read);
        if (items.Count > 0 && current() is { } shown && !items.Select(x => (x.Name, x.Detail)).SequenceEqual(shown.Select(x => (x.Name, x.Detail))))
        {
            apply(items);
        }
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
