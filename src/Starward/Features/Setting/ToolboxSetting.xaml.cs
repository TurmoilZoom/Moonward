using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml;
using Starward.Features.Gacha.ZZZGachaToolbox;
using Starward.Features.LanTransfer;
using Starward.Features.Screenshot;
using Starward.Features.VideoTrim;
using Starward.Frameworks;
using Starward.Helpers;
using System;
using System.Collections.Generic;


namespace Starward.Features.Setting;

public sealed partial class ToolboxSetting : PageBase
{


    private readonly ILogger<ToolboxSetting> _logger = AppConfig.GetLogger<ToolboxSetting>();


    public ToolboxSetting()
    {
        this.InitializeComponent();
    }



    protected override void OnLoaded()
    {
        ToolboxItems =
         [
            new ToolboxItem(null,
                            "ms-appx:///Assets/Image/GachaTicket2Big.png",
                            nameof(ZZZGachaInfoWindow),
                            nameof(Lang.ToolboxSetting_ZZZGachaItemImages),
                            nameof(Lang.ToolboxSetting_DisplayItemImagesInZZZGachaRecordPage)),
            new ToolboxItem("\xE91B",
                            null,
                            nameof(ImageViewWindow2),
                            nameof(Lang.ToolboxSetting_ImageViewer),
                            nameof(Lang.ToolboxSetting_ViewOrEditImage)),
            new ToolboxItem("\xE8C6",
                            null,
                            nameof(VideoTrimWindow),
                            nameof(Lang.VideoTrimWindow_Title),
                            nameof(Lang.ToolboxSetting_VideoTrimDescription)),
            new ToolboxItem("\xEC27",
                            null,
                            nameof(LanTransferWindow),
                            nameof(Lang.LanTransfer_Title),
                            nameof(Lang.ToolboxSetting_LanTransferDescription)),
        ];
    }



    protected override void OnUnloaded()
    {
        ToolboxItems = null!;
    }



    public List<ToolboxItem> ToolboxItems { get; set => SetProperty(ref field, value); }



    private void OnLanguageChanged(object _, LanguageChangedMessage __)
    {
        foreach (var item in ToolboxItems)
        {
            item.UpdateLanguage();
        }
    }




    private void Button_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (sender is FrameworkElement { DataContext: ToolboxItem item })
            {
                if (item.Tag is nameof(ZZZGachaInfoWindow))
                {
                    new ZZZGachaInfoWindow().Activate();
                }
                if (item.Tag is nameof(ImageViewWindow2))
                {
                    var windowId = XamlRoot.ContentIslandEnvironment.AppWindowId;
                    new ImageViewWindow2().ShowWindow(windowId);
                }
                if (item.Tag is nameof(VideoTrimWindow))
                {
                    new VideoTrimWindow().Activate();
                }
                if (item.Tag is nameof(LanTransferWindow))
                {
                    LanTransferWindow.OpenFiles();
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Open toolbox item");
            InAppToast.MainWindow?.Error(ex);
        }
    }



}
