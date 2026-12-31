using CommunityToolkit.Mvvm.Messaging;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Starward.Features.PerformanceOverlay;
using Starward.Features.ViewHost;
using Starward.Frameworks;
using Starward.Helpers;
using Starward.Setup.Core;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using Windows.System;

namespace Starward.Features.Setting;

/// <summary>
/// 「性能监控」设置页。改动立即保存，游戏正在运行时，游戏上的面板跟着变。
/// </summary>
public sealed partial class PerformanceOverlaySetting : PageBase
{

    private readonly ILogger<PerformanceOverlaySetting> _logger = AppConfig.GetLogger<PerformanceOverlaySetting>();


    public PerformanceOverlaySetting()
    {
        InitializeComponent();
        HotkeyManager.InitializeHotkeyInput(HotkeyInput_PerformanceOverlay);
        InitializeItems();
        LoadStyles();
    }


    protected override void OnLoaded()
    {
        PerformanceOverlayService.OnSettingPageOpened(this);
        // 主窗口收进托盘后本页还在，预览不能一直开着
        WeakReferenceMessenger.Default.Register<MainWindowStateChangedMessage>(this, (_, message) =>
        {
            if (message.Hide)
            {
                IsPreviewing = false;
            }
        });
        // 本页开着时也可能在游戏里按快捷键
        WeakReferenceMessenger.Default.Register<PerformanceOverlayStateChangedMessage>(this, (_, _) => IsPanelHidden = PerformanceOverlayService.IsHidden);
        RefreshOnlineStyles();
    }


    protected override void OnUnloaded()
    {
        WeakReferenceMessenger.Default.UnregisterAll(this);
        IsPreviewing = false;
        PerformanceOverlayService.OnSettingPageClosed(this);
    }


    #region Hotkey


    private void HotkeyInput_HotkeyEditing(object sender, HotkeyInputEventArg e)
    {
        try
        {
            HotkeyManager.UnregisterHotkey(e.HotkeyId);
        }
        catch { }
    }


    private void HotkeyInput_HotkeyDeleted(object sender, HotkeyInputEventArg e)
    {
        try
        {
            HotkeyManager.DeleteHotkey(e.HotkeyId);
        }
        catch { }
    }


    private void HotkeyInput_HotkeyEditFinished(object sender, HotkeyEditFinishedEventArg e)
    {
        try
        {
            HotkeyManager.ApplyEditedHotkey((HotkeyInput)sender, e);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Hotkey edit finished");
            InAppToast.MainWindow?.Error(ex, Lang.HotkeySetting_FailedToRegisterTheShortcutKeys);
        }
    }


    #endregion



    /// <summary>页面底部的限制说明。单键快捷键需要管理员权限这一条与其他设置快捷键的页面共用文案。</summary>
    public string Notes => $"{Lang.PerformanceOverlay_Notes}\n• {Lang.HotkeySetting_SingleKeyShortcutsTips}";


    /// <summary>「记录每次游戏的硬件数据」的说明，写明在哪里看。</summary>
    public string RecordHardwareDescription => string.Format(Lang.PerformanceOverlay_RecordHardwareDescription, Lang.PlayTimeStatsDialog_PlaytimeStatistics, Lang.PlayTimeStatsDialog_Sessions);


    /// <summary>是否记录每次游戏的硬件数据，由时长记录进程读取，不依赖面板是否开启。</summary>
    public bool IsRecordingHardware
    {
        get; set
        {
            if (SetProperty(ref field, value))
            {
                AppConfig.EnablePlayTimeHardware = value;
            }
        }
    } = AppConfig.EnablePlayTimeHardware;


    /// <summary>功能开关，同时启用或停用它的快捷键。</summary>
    public bool IsOverlayEnabled
    {
        get; set
        {
            if (SetProperty(ref field, value))
            {
                HotkeyManager.SetEnabled(HotkeyManager.PerformanceOverlay.Id, value);
                // 切换会注册或注销热键，按最新结果刷新冲突警告
                HotkeyManager.InitializeHotkeyInput(HotkeyInput_PerformanceOverlay);
            }
        }
    } = HotkeyManager.IsEnabled(HotkeyManager.PerformanceOverlay.Id);


    /// <summary>面板是否被快捷键或手柄按键隐藏了。开关仍是开着的，不提示的话会以为功能坏了。</summary>
    public bool IsPanelHidden { get; private set => SetProperty(ref field, value); } = PerformanceOverlayService.IsHidden;


    private void Button_ShowPanel_Click(object sender, RoutedEventArgs e)
    {
        PerformanceOverlayService.Show();
    }


    /// <summary>是否正在把面板预览在本窗口上，离开本页时结束，不保存。</summary>
    public bool IsPreviewing
    {
        get; set
        {
            if (SetProperty(ref field, value))
            {
                if (value)
                {
                    PerformanceOverlayService.StartPreview((nint)XamlRoot.ContentIslandEnvironment.AppWindowId.Value);
                }
                else
                {
                    PerformanceOverlayService.StopPreview();
                }
            }
        }
    }


    public int PositionIndex
    {
        get; set
        {
            // 控件重建选项时会先写回 -1，不能存进设置
            if (value >= 0 && SetProperty(ref field, value))
            {
                AppConfig.PerformanceOverlayPosition = (PerformanceOverlayPosition)value;
                OnPropertyChanged(nameof(IsMarginXAvailable));
            }
        }
    } = (int)AppConfig.PerformanceOverlayPosition;


    /// <summary>左右边距是否起作用。</summary>
    public bool IsMarginXAvailable => (PerformanceOverlayPosition)PositionIndex is not (PerformanceOverlayPosition.TopCenter or PerformanceOverlayPosition.BottomCenter);


    public double MarginX
    {
        get; set
        {
            if (SetProperty(ref field, value))
            {
                AppConfig.PerformanceOverlayMarginX = (int)value;
            }
        }
    } = AppConfig.PerformanceOverlayMarginX;


    public double MarginY
    {
        get; set
        {
            if (SetProperty(ref field, value))
            {
                AppConfig.PerformanceOverlayMarginY = (int)value;
            }
        }
    } = AppConfig.PerformanceOverlayMarginY;


    /// <summary>面板背景的不透明度（%）。</summary>
    public double BackgroundOpacity
    {
        get; set
        {
            if (SetProperty(ref field, value))
            {
                AppConfig.PerformanceOverlayOpacity = (int)value;
                OnPropertyChanged(nameof(BackgroundOpacityText));
                UpdatePreview();
            }
        }
    } = AppConfig.PerformanceOverlayOpacity;


    public string BackgroundOpacityText => $"{BackgroundOpacity:0}%";


    /// <summary>文字大小（逻辑像素）。</summary>
    public double TextSize
    {
        get; set
        {
            if (SetProperty(ref field, value))
            {
                AppConfig.PerformanceOverlayFontSize = (int)value;
                UpdatePreview();
            }
        }
    } = AppConfig.PerformanceOverlayFontSize;


    #region Style


    /// <summary>每行几个缩略图，与页面里列表的 MaximumRowsOrColumns 一致。</summary>
    private const int ThumbnailColumns = 3;

    /// <summary>每页几行缩略图，与上面的预览一起放得进默认大小的窗口。</summary>
    private const int ThumbnailRows = 2;

    private const int StylesPerPage = ThumbnailColumns * ThumbnailRows;

    private const double ThumbnailHeight = 106;

    /// <summary>全部样式，列表里只有其中一页。</summary>
    private List<PerformanceOverlayStyleItem> _styles = [];

    /// <summary>正在由代码设置列表的内容、选中项和页码，不是用户点的。</summary>
    private bool _isLoadingStyles;


    /// <summary>用的是不是用户自己的样式。</summary>
    public bool IsCustomStyle => PerformanceOverlayStyleStore.Current.IsCustom;


    /// <summary>内置样式不能直接改，点了会另存一份。</summary>
    public string EditStyleText => IsCustomStyle ? Lang.Common_Edit : Lang.PerformanceOverlay_StyleCustomize;


    /// <summary>重新读取全部样式，翻到正在使用的那一页。</summary>
    /// <param name="keepPage">留在现在这一页，不要翻走。</param>
    private void LoadStyles(bool keepPage = false)
    {
        try
        {
            _styles = PerformanceOverlayStyleStore.GetAll();
            int pageCount = (_styles.Count + StylesPerPage - 1) / StylesPerPage;
            int page = keepPage ? PipsPager_Styles.SelectedPageIndex : _styles.FindIndex(x => x.Id == PerformanceOverlayStyleStore.Current.Id) / StylesPerPage;
            _isLoadingStyles = true;
            PipsPager_Styles.NumberOfPages = pageCount;
            PipsPager_Styles.SelectedPageIndex = Math.Clamp(page, 0, pageCount - 1);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Load performance overlay styles");
        }
        finally
        {
            _isLoadingStyles = false;
        }
        ShowStylePage();
        OnStyleChanged();
    }


    /// <summary>列出当前这一页的样式，正在使用的在这一页时选中它。</summary>
    private void ShowStylePage()
    {
        _isLoadingStyles = true;
        try
        {
            GridView_Styles.Items.Clear();
            foreach (PerformanceOverlayStyleItem item in _styles.Skip(PipsPager_Styles.SelectedPageIndex * StylesPerPage).Take(StylesPerPage))
            {
                var thumbnail = new PerformanceOverlayPreview { Height = ThumbnailHeight };
                // 项目少才看得清，各样式也好比较
                thumbnail.Show(PerformanceOverlayPresets.Compact, item.Style, AppConfig.DefaultPerformanceOverlayFontSize, item.Style.BackgroundOpacity);
                var name = new TextBlock { Text = item.Name, HorizontalAlignment = HorizontalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
                var gridViewItem = new GridViewItem
                {
                    Content = new StackPanel { Margin = new Thickness(6), Spacing = 6, Children = { thumbnail, name } },
                    HorizontalContentAlignment = HorizontalAlignment.Stretch,
                    Tag = item,
                };
                AutomationProperties.SetName(gridViewItem, item.Name);
                GridView_Styles.Items.Add(gridViewItem);
                if (item.Id == PerformanceOverlayStyleStore.Current.Id)
                {
                    GridView_Styles.SelectedItem = gridViewItem;
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Show performance overlay styles");
        }
        finally
        {
            _isLoadingStyles = false;
        }
    }


    private void PipsPager_Styles_SelectedIndexChanged(PipsPager sender, PipsPagerSelectedIndexChangedEventArgs args)
    {
        if (!_isLoadingStyles)
        {
            ShowStylePage();
        }
    }


    /// <summary>更新在线样式，有变化时重新列出来。</summary>
    private async void RefreshOnlineStyles()
    {
        // 不会抛出异常
        if (await PerformanceOverlayStyleStore.RefreshOnlineAsync() && IsLoaded)
        {
            LoadStyles(keepPage: true);
        }
    }


    private void GridView_Styles_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (e.NewSize.Width != e.PreviousSize.Width)
        {
            // 布局回调里不能同步改布局
            DispatcherQueue.TryEnqueue(UpdateThumbnailWidth);
        }
        if (e.NewSize.Height != e.PreviousSize.Height)
        {
            DispatcherQueue.TryEnqueue(UpdateStylesHeight);
        }
    }


    /// <summary>最后一页不满时也留出整页的高度，翻页时下面的内容不会上下跳。</summary>
    private void UpdateStylesHeight()
    {
        if (GridView_Styles.Items.FirstOrDefault() is GridViewItem { ActualHeight: > 0 } item)
        {
            GridView_Styles.MinHeight = (item.ActualHeight + item.Margin.Top + item.Margin.Bottom) * ThumbnailRows + GridView_Styles.Padding.Top + GridView_Styles.Padding.Bottom;
        }
    }


    /// <summary>让一行缩略图铺满整行，右侧不留空白。</summary>
    private void UpdateThumbnailWidth()
    {
        if (GridView_Styles.ItemsPanelRoot is ItemsWrapGrid panel && XamlRoot is not null)
        {
            // 列表的 ActualWidth 取整后可能比真正可用的宽一两个像素；加起来超出一点就会少排一个，所以取可用宽度，再向下取到整个物理像素
            double width = LayoutInformation.GetAvailableSize(panel).Width;
            double scale = XamlRoot.RasterizationScale;
            double itemWidth = Math.Floor(width * scale / ThumbnailColumns) / scale;
            if (itemWidth > 0 && double.IsFinite(itemWidth))
            {
                panel.ItemWidth = itemWidth;
            }
        }
    }


    /// <summary>当前样式变了，更新页面上与它有关的内容。</summary>
    private void OnStyleChanged()
    {
        // 选用样式时背景不透明度会跟着变
        BackgroundOpacity = AppConfig.PerformanceOverlayOpacity;
        OnPropertyChanged(nameof(IsCustomStyle));
        OnPropertyChanged(nameof(EditStyleText));
        UpdatePreview();
    }


    private void UpdatePreview()
    {
        Preview_Current.Show(AppConfig.PerformanceOverlayItems, PerformanceOverlayStyleStore.Current.Style, AppConfig.PerformanceOverlayFontSize, AppConfig.PerformanceOverlayOpacity, PerformanceOverlayOrder.Parse(AppConfig.PerformanceOverlayItemOrder));
    }


    private void GridView_Styles_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_isLoadingStyles && GridView_Styles.SelectedItem is GridViewItem { Tag: PerformanceOverlayStyleItem item })
        {
            PerformanceOverlayStyleStore.Select(item);
            OnStyleChanged();
        }
    }


    private async void Button_EditStyle_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var dialog = new PerformanceOverlayStyleDialog(PerformanceOverlayStyleStore.Current) { XamlRoot = this.XamlRoot };
            await dialog.ShowAsync();
            if (dialog.SavedStyle is PerformanceOverlayStyleItem item)
            {
                PerformanceOverlayStyleStore.Select(item);
                LoadStyles();
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Edit performance overlay style");
        }
        finally
        {
            // 取消时面板恢复原样，保存时上面已经换成新的样式
            PerformanceOverlayService.EditingStyle = null;
        }
    }


    private async void Button_ImportStyle_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            string? path = await FileDialogHelper.PickSingleFileAsync(this.XamlRoot, (Lang.PerformanceOverlay_StyleFile, ".json"), ("MangoHud", ".conf"));
            if (!File.Exists(path))
            {
                return;
            }
            PerformanceOverlayStyleItem item = PerformanceOverlayStyleStore.Save(await PerformanceOverlayStyleStore.ReadFileAsync(path));
            PerformanceOverlayStyleStore.Select(item);
            LoadStyles();
        }
        catch (PerformanceOverlayStyleException ex)
        {
            _logger.LogWarning(ex, "Import performance overlay style");
            InAppToast.MainWindow?.Error(Lang.PerformanceOverlay_StyleImportFailed, GetErrorMessage(ex), 8000);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Import performance overlay style");
            InAppToast.MainWindow?.Error(ex, Lang.PerformanceOverlay_StyleImportFailed);
        }
    }


    private static string GetErrorMessage(PerformanceOverlayStyleException ex)
    {
        if (ex.IsNewerVersion)
        {
            return Lang.PerformanceOverlay_StyleErrorVersion;
        }
        return (ex.Property, ex.Line) switch
        {
            (null, null) => Lang.PerformanceOverlay_StyleErrorFile,
            (null, _) => string.Format(Lang.PerformanceOverlay_StyleErrorSyntax, ex.Line),
            (_, null) => string.Format(Lang.PerformanceOverlay_StyleErrorProperty, ex.Property),
            _ => string.Format(Lang.PerformanceOverlay_StyleErrorLine, ex.Line, ex.Property),
        };
    }


    private async void MenuFlyoutItem_ExportStyle_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            PerformanceOverlayStyleItem item = PerformanceOverlayStyleStore.Current;
            byte[] content = PerformanceOverlayStyleStore.Export(item, AppConfig.PerformanceOverlayOpacity);
            string? path = await FileDialogHelper.OpenSaveFileDialogAsync(this.XamlRoot, PerformanceOverlayStyleStore.GetSafeFileName(item.Name), (Lang.PerformanceOverlay_StyleFile, ".json"));
            if (!string.IsNullOrWhiteSpace(path))
            {
                await File.WriteAllBytesAsync(path, content);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Export performance overlay style");
            InAppToast.MainWindow?.Error(ex, Lang.PerformanceOverlay_StyleSaveFailed);
        }
    }


    private async void MenuFlyoutItem_DeleteStyle_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            PerformanceOverlayStyleItem item = PerformanceOverlayStyleStore.Current;
            var dialog = new ContentDialog
            {
                Title = Lang.PerformanceOverlay_StyleDelete,
                Content = string.Format(Lang.PerformanceOverlay_StyleDeleteConfirm, item.Name),
                PrimaryButtonText = Lang.Common_Delete,
                SecondaryButtonText = Lang.Common_Cancel,
                DefaultButton = ContentDialogButton.Secondary,
                XamlRoot = this.XamlRoot,
            };
            if (await dialog.ShowAsync() is ContentDialogResult.Primary)
            {
                PerformanceOverlayStyleStore.Delete(item);
                LoadStyles();
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Delete performance overlay style");
            InAppToast.MainWindow?.Error(ex);
        }
    }


    private async void MenuFlyoutItem_OpenStyleFolder_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(PerformanceOverlayStyleStore.Folder);
            await Launcher.LaunchFolderPathAsync(PerformanceOverlayStyleStore.Folder);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Open performance overlay style folder");
        }
    }


    private async void MenuFlyoutItem_StyleHelp_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            string file = CultureInfo.CurrentUICulture.Name.StartsWith("zh", StringComparison.OrdinalIgnoreCase) ? "PerformanceOverlayStyle.zh-CN.md" : "PerformanceOverlayStyle.md";
            await Launcher.LaunchUriAsync(new Uri($"https://github.com/{ReleaseClient.Repository}/blob/rebase/develop/docs/{file}"));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Open performance overlay style document");
        }
    }


    #endregion


    /// <summary>生成各项目的勾选框，每行三个。始终按默认顺序，调整过显示顺序也不变，免得每次都要重新找。</summary>
    private void InitializeItems()
    {
        PerformanceOverlayItems enabled = AppConfig.PerformanceOverlayItems;
        PerformanceOverlayItems[] items = PerformanceOverlayOrder.Default;
        for (int i = 0; i < items.Length; i++)
        {
            var checkBox = new CheckBox
            {
                Content = new TextBlock { Text = PerformanceOverlayPanel.GetItemName(items[i]), TextWrapping = TextWrapping.Wrap },
                IsChecked = enabled.HasFlag(items[i]),
                Tag = items[i],
            };
            checkBox.Click += CheckBox_Item_Click;
            if (i % 3 == 0)
            {
                Grid_Items.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            }
            Grid.SetRow(checkBox, i / 3);
            Grid.SetColumn(checkBox, i % 3);
            Grid_Items.Children.Add(checkBox);
        }
        // 最后一行只有一个勾选框时，按钮放在它右边的空处，否则另起一行
        if (items.Length % 3 != 1)
        {
            Grid_Items.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        }
        Grid.SetRow(Button_AdjustOrder, Grid_Items.RowDefinitions.Count - 1);
    }


    private void CheckBox_Item_Click(object sender, RoutedEventArgs e)
    {
        PerformanceOverlayItems items = PerformanceOverlayItems.None;
        foreach (CheckBox checkBox in Grid_Items.Children.OfType<CheckBox>())
        {
            if (checkBox.IsChecked is true)
            {
                items |= (PerformanceOverlayItems)checkBox.Tag;
            }
        }
        AppConfig.PerformanceOverlayItems = items;
        OnPropertyChanged(nameof(IsFrameRateUnavailable));
        OnPropertyChanged(nameof(CanAdjustOrder));
        _presetIndex = PerformanceOverlayPresets.IndexOf(items);
        OnPropertyChanged(nameof(PresetIndex));
        UpdatePreview();
    }


    /// <summary>勾选了两项以上才有顺序可调。</summary>
    public bool CanAdjustOrder => BitOperations.PopCount((uint)AppConfig.PerformanceOverlayItems) > 1;


    private async void Button_AdjustOrder_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            await new PerformanceOverlayOrderDialog { XamlRoot = this.XamlRoot }.ShowAsync();
            UpdatePreview();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Adjust performance overlay order");
        }
    }


    #region Frame Rate


    private FrameRateAccessState _frameRateAccess = FrameRateAccess.GetState();


    /// <summary>勾选了帧率，但现在读不到。</summary>
    public bool IsFrameRateUnavailable => _frameRateAccess is not FrameRateAccessState.Granted && (AppConfig.PerformanceOverlayItems & PerformanceOverlayPresets.FrameRates) != 0;


    /// <summary>还没有授权；为 false 时可能已经授权，只是还没重新登录。</summary>
    public bool IsFrameRateNotGranted => _frameRateAccess is FrameRateAccessState.NotGranted;


    public string FrameRateAccessTitle => IsFrameRateNotGranted ? Lang.PerformanceOverlay_FrameRateAccess : Lang.PerformanceOverlay_FrameRateSignOut;


    /// <summary>写明会把账户加入哪个组，以后想撤销时也知道去哪里找。</summary>
    public string? FrameRateAccessDescription => IsFrameRateNotGranted ? string.Format(Lang.PerformanceOverlay_FrameRateAccessDescription, FrameRateAccess.GroupName) : null;


    /// <summary>正在等用户处理 UAC。</summary>
    public bool IsRequestingFrameRateAccess { get; private set => SetProperty(ref field, value); }


    private async void Button_FrameRateAccess_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            IsRequestingFrameRateAccess = true;
            if (await FrameRateAccess.RequestAsync())
            {
                _frameRateAccess = FrameRateAccess.GetState();
                OnPropertyChanged(nameof(IsFrameRateUnavailable));
                OnPropertyChanged(nameof(IsFrameRateNotGranted));
                OnPropertyChanged(nameof(FrameRateAccessTitle));
                OnPropertyChanged(nameof(FrameRateAccessDescription));
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Request frame rate access");
            InAppToast.MainWindow?.Error(ex, Lang.PerformanceOverlay_FrameRateAccessFailed);
        }
        finally
        {
            IsRequestingFrameRateAccess = false;
        }
    }


    #endregion


    private int _presetIndex = PerformanceOverlayPresets.IndexOf(AppConfig.PerformanceOverlayItems);

    /// <summary>选中的预设，自己勾选的组合与哪个都不一样时为 -1。</summary>
    public int PresetIndex
    {
        get => _presetIndex;
        set
        {
            // 控件重建选项时会先写回 -1，不能当成用户的选择
            if (value >= 0 && SetProperty(ref _presetIndex, value))
            {
                PerformanceOverlayItems items = PerformanceOverlayPresets.All[value];
                AppConfig.PerformanceOverlayItems = items;
                OnPropertyChanged(nameof(IsFrameRateUnavailable));
                OnPropertyChanged(nameof(CanAdjustOrder));
                foreach (CheckBox checkBox in Grid_Items.Children.OfType<CheckBox>())
                {
                    checkBox.IsChecked = items.HasFlag((PerformanceOverlayItems)checkBox.Tag);
                }
                UpdatePreview();
            }
        }
    }


}
