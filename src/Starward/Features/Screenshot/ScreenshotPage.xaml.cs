using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using CommunityToolkit.WinUI;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Navigation;
using Starward.Core;
using Starward.Features.CustomGame;
using Starward.Features.GameLauncher;
using Starward.Features.HoYoPlay;
using Starward.Features.ScreenRecord;
using Starward.Features.VideoTrim;
using Starward.Frameworks;
using Starward.Helpers;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Windows.ApplicationModel.DataTransfer;
using Windows.Foundation.Collections;
using Windows.Storage;
using Windows.System;


namespace Starward.Features.Screenshot;

public sealed partial class ScreenshotPage : PageBase
{


    private readonly ILogger<ScreenshotPage> _logger = AppConfig.GetLogger<ScreenshotPage>();


    private readonly HoYoPlayService _hoyoplayService = AppConfig.GetService<HoYoPlayService>();




    private readonly ShellFileDragSource _fileDragSource;


    public ScreenshotPage()
    {
        this.InitializeComponent();
        _fileDragSource = new ShellFileDragSource(GridView_Images, x => (x as ScreenshotItem)?.FilePath);
    }


    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        if (CurrentGameBiz.IsCustom)
        {
            // 自定义游戏没有表情图，用它自己的图标，缩小到图标合适的大小
            Image_Emoji.Width = Image_Emoji.Height = 80;
            string? icon = CustomGameService.GetIconFilePath(CustomGameService.Get(CurrentGameBiz));
            Image_Emoji.Source = new BitmapImage(icon is null ? new Uri("ms-appx:///static/custom_game.png") : new Uri(icon));
            return;
        }
        Image_Emoji.Source = CurrentGameBiz.ToGame().Value switch
        {
            GameBiz.hk4e => new BitmapImage(AppConfig.EmojiPaimon),
            GameBiz.hkrpg => new BitmapImage(AppConfig.EmojiPom),
            GameBiz.bh3 => new BitmapImage(AppConfig.EmojiAI),
            GameBiz.nap => new BitmapImage(AppConfig.EmojiBangboo),
            GameBiz.hyg => new BitmapImage(AppConfig.EmojiHyg),
            _ => null,
        };
    }



    protected override async void OnLoaded()
    {
        await Task.Delay(16);
        WeakReferenceMessenger.Default.Register<ScreenRecordSavedMessage>(this, OnScreenRecordSaved);
        Initialize();
        _imagesScrollViewer = GridView_Images.FindDescendant<ScrollViewer>();
        if (_imagesScrollViewer is not null)
        {
            _imagesScrollViewer.ViewChanged += ScrollViewer_Images_ViewChanged;
        }
        GridView_Images.SizeChanged += GridView_Images_SizeChanged;
        GridView_Images.Items.VectorChanged += GridView_Images_Items_VectorChanged;
        QueueUpdateCurrentDate();
    }



    protected override void OnUnloaded()
    {
        try
        {
            WeakReferenceMessenger.Default.UnregisterAll(this);
            if (_imagesScrollViewer is not null)
            {
                _imagesScrollViewer.ViewChanged -= ScrollViewer_Images_ViewChanged;
                _imagesScrollViewer = null;
            }
            GridView_Images.SizeChanged -= GridView_Images_SizeChanged;
            GridView_Images.Items.VectorChanged -= GridView_Images_Items_VectorChanged;
            foreach (var item in _watchers)
            {
                item.Dispose();
            }
            _watchers.Clear();
            _folders.Clear();
            _folders = null!;
            _screenshotDict.Clear();
            _screenshotDict = null!;
            _screenshotItems = null;
            _recordItems.Clear();
            ScreenshotGroups = null!;
            ScreenshotViewSource.Source = null;
        }
        catch { }
    }



    public bool MutliSelect
    {
        get; set
        {
            field = value;
            GridView_Images.SelectionMode = value ? ListViewSelectionMode.Multiple : ListViewSelectionMode.None;
        }
    }


    public string SelectCountText { get; set => SetProperty(ref field, value); }


    private List<FileSystemWatcher> _watchers = new();

    private List<ScreenshotFolder> _folders = new();

    private Dictionary<string, ScreenshotItem> _screenshotDict = new();

    /// <summary>全部截图，不含录像：图片查看器直接用它翻页。</summary>
    private ObservableCollection<ScreenshotItem>? _screenshotItems;

    private readonly List<ScreenshotItem> _recordItems = new();


    /// <summary>是否有录像，没有时不显示筛选。</summary>
    public bool HasRecording { get; set => SetProperty(ref field, value); }


    /// <summary>筛选：0 全部，1 截图，2 录像。</summary>
    public int FilterIndex
    {
        get; set
        {
            // 控件重建选项时会先写回 -1
            if (value >= 0 && SetProperty(ref field, value) && _screenshotsLoaded)
            {
                UpdateGroups();
                UpdateSelectCountText();
            }
        }
    }


    public CollectionViewSource ScreenshotViewSource { get; set => SetProperty(ref field, value); } = new() { IsSourceGrouped = true };

    public ObservableCollection<ScreenshotItemGroup> ScreenshotGroups
    {
        get;
        set
        {
            var old = field;
            if (SetProperty(ref field, value))
            {
                if (old is not null)
                {
                    old.CollectionChanged -= ScreenshotGroups_CollectionChanged;
                }
                if (value is not null)
                {
                    value.CollectionChanged += ScreenshotGroups_CollectionChanged;
                }
                ScreenshotViewSource.Source = value;
                UpdateEmptyState();
            }
        }
    }


    // 分组变空时都会被移除，所以分组数为 0 就是没有截图；监听分组而不是列表项，因为移除空分组不一定触发列表的 VectorChanged
    private void ScreenshotGroups_CollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        UpdateEmptyState();
    }


    /// <summary>
    /// 首次扫描截图文件夹是否已完成。扫描期间列表本来就是空的，不能把这段时间当成「没有截图」。
    /// </summary>
    private bool _screenshotsLoaded;


    private async void Initialize()
    {
        _screenshotsLoaded = false;
        UpdateEmptyState();
        try
        {
            foreach (var item in _watchers)
            {
                item.Dispose();
            }
            _watchers.Clear();
            _folders.Clear();
            _screenshotDict.Clear();
            _recordItems.Clear();
            ScreenshotGroups = null!;

            (string? defaultFolder, string? inGameFolder) = await GetGameScreenshotPathAsync();
            if (defaultFolder is not null)
            {
                string folder = Path.GetFullPath(defaultFolder);
                if (_folders.FirstOrDefault(x => x.Folder == folder) is null)
                {
                    var watcher = CreateFileSystemWatcher(folder);
                    _watchers.Add(watcher);
                    _folders.Add(new(folder) { Default = true });
                }
            }
            if (inGameFolder is not null)
            {
                string folder = Path.GetFullPath(inGameFolder);
                if (_folders.FirstOrDefault(x => x.Folder == folder) is null)
                {
                    var watcher = CreateFileSystemWatcher(folder);
                    _watchers.Add(watcher);
                    _folders.Add(new(folder) { InGame = true });
                }
            }

            string? externalFolder = AppConfig.GetExternalScreenshotFolder(CurrentGameBiz);
            if (!string.IsNullOrWhiteSpace(externalFolder))
            {
                foreach (var item in externalFolder.Split(';'))
                {
                    string folder = item.Trim();
                    if (Directory.Exists(folder))
                    {
                        folder = Path.GetFullPath(folder);
                        if (_folders.FirstOrDefault(x => x.Folder == folder) is null)
                        {
                            var watcher = CreateFileSystemWatcher(folder);
                            _watchers.Add(watcher);
                            _folders.Add(new(folder));
                        }
                    }
                }
            }

            List<ScreenshotItem> screenshots = new();
            foreach (var folderItem in _folders)
            {
                var files = Directory.GetFiles(folderItem.Folder);
                foreach (var file in files)
                {
                    string name = Path.GetFileName(file);
                    if (_screenshotDict.ContainsKey(name))
                    {
                        continue;
                    }
                    // todo 优化加载速度
                    if (ScreenshotHelper.IsSupportedExtension(file) /*&& !File.GetAttributes(file).HasFlag((System.IO.FileAttributes)0x440000)*/)
                    {
                        var item = new ScreenshotItem(file);
                        screenshots.Add(item);
                        _screenshotDict[name] = item;
                    }
                    else if (ScreenshotHelper.IsRecording(file) && !ScreenRecordService.IsWriting(file))
                    {
                        var item = new ScreenshotItem(file);
                        _recordItems.Add(item);
                        _screenshotDict[name] = item;
                    }
                }
            }

            _screenshotItems = new(screenshots.OrderByDescending(x => x.CreationTime).ToList());
            UpdateHasRecording();
            UpdateGroups();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Initialize");
        }
        _screenshotsLoaded = true;
        UpdateEmptyState();
    }


    /// <summary>录像写完、剪辑完成后加入列表。开始录制时文件就已创建，但那时还不能播放，所以不能只靠文件监视。</summary>
    private void OnScreenRecordSaved(object recipient, ScreenRecordSavedMessage message)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            try
            {
                // 不在显示的文件夹里的是别的游戏的录像
                string? folder = Path.GetDirectoryName(message.FilePath);
                if (_folders?.Exists(x => string.Equals(x.Folder, folder, StringComparison.OrdinalIgnoreCase)) is true)
                {
                    // 剪辑后覆盖了已有的文件：时长、大小和缩略图都变了，换成新的一项
                    if (_screenshotDict.TryGetValue(Path.GetFileName(message.FilePath), out ScreenshotItem? old) && VideoTrimService.IsSamePath(old.FilePath, message.FilePath))
                    {
                        RemoveItem(old);
                    }
                    AddItem(new ScreenshotItem(message.FilePath));
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Add saved recording");
            }
        });
    }


    /// <summary>按时间顺序插入一项，已存在时忽略。须在 UI 线程调用。</summary>
    private void AddItem(ScreenshotItem item)
    {
        // 页面卸载后为 null
        if (_screenshotDict is null || !_screenshotDict.TryAdd(item.FileName, item))
        {
            return;
        }
        if (item.IsVideo)
        {
            _recordItems.Add(item);
            UpdateHasRecording();
        }
        else
        {
            _screenshotItems ??= new();
            _screenshotItems.Insert(GetInsertIndex(_screenshotItems, item), item);
        }
        if (FilterIndex == 0 || item.IsVideo == (FilterIndex == 2))
        {
            ScreenshotGroups ??= new();
            if (ScreenshotGroups.FirstOrDefault(x => x.Header == item.TimeMonthDay) is ScreenshotItemGroup group)
            {
                group.Insert(GetInsertIndex(group, item), item);
            }
            else
            {
                int index = ScreenshotGroups.TakeWhile(x => string.CompareOrdinal(x.Header, item.TimeMonthDay) > 0).Count();
                ScreenshotGroups.Insert(index, new ScreenshotItemGroup(item.TimeMonthDay, [item]));
            }
        }
        UpdateSelectCountText();
    }


    /// <summary>在按时间倒序的列表里的插入位置。录像按开始时间排，录完时可能已有更新的截图。</summary>
    private static int GetInsertIndex(IEnumerable<ScreenshotItem> items, ScreenshotItem item)
    {
        return items.TakeWhile(x => x.CreationTime > item.CreationTime).Count();
    }


    /// <summary>从列表移除一项，不删除文件。须在 UI 线程调用。</summary>
    private void RemoveItem(ScreenshotItem item)
    {
        _screenshotDict?.Remove(item.FileName);
        _screenshotItems?.Remove(item);
        if (ScreenshotGroups?.FirstOrDefault(x => x.Header == item.TimeMonthDay) is ScreenshotItemGroup group)
        {
            group.Remove(item);
            if (group.Count == 0)
            {
                ScreenshotGroups.Remove(group);
            }
        }
        if (_recordItems.Remove(item))
        {
            UpdateHasRecording();
        }
    }


    private void UpdateHasRecording()
    {
        HasRecording = _recordItems.Count > 0;
        if (!HasRecording)
        {
            // 筛选控件会随之隐藏，停在「录像」就切不回来了
            FilterIndex = 0;
        }
    }


    /// <summary>按当前筛选重新分组。</summary>
    private void UpdateGroups()
    {
        IEnumerable<ScreenshotItem> items = FilterIndex switch
        {
            1 => _screenshotItems ?? [],
            2 => _recordItems,
            _ => _recordItems.Concat(_screenshotItems ?? []),
        };
        var groups = items.OrderByDescending(x => x.CreationTime).GroupBy(x => x.TimeMonthDay).Select(x => new ScreenshotItemGroup(x.Key, x)).ToList();
        ScreenshotGroups = new(groups);
    }


    /// <summary>
    /// 扫描完成且一张截图都没有时显示空状态。
    /// </summary>
    private void UpdateEmptyState()
    {
        bool empty = _screenshotsLoaded && (ScreenshotGroups is null || ScreenshotGroups.Count == 0);
        StackPanel_Emoji.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
    }


    /// <summary>
    /// 当前游戏的截图文件夹。
    /// </summary>
    /// <returns>
    /// BackupFolder：本软件保存截图与录像的文件夹，不存在时会创建；ScreenshotFolder：游戏自己的截图文件夹。取不到的为 <see langword="null"/>。
    /// </returns>
    public async Task<(string? BackupFolder, string? ScreenshotFolder)> GetGameScreenshotPathAsync()
    {
        try
        {
            if (CurrentGameBiz.IsCustom)
            {
                // 不知道自定义游戏把截图存在哪：安装目录只是 exe 所在的文件夹，扫它会列出游戏自带的图片。
                // 游戏自己的截图文件夹由用户在「管理文件夹」里添加
                string? processName = Path.GetFileNameWithoutExtension(CustomGameService.GetExeName(CurrentGameBiz));
                if (string.IsNullOrWhiteSpace(processName))
                {
                    return (null, null);
                }
                string customFolder = Path.Join(ScreenshotHelper.GetScreenshotFolder(), processName);
                Directory.CreateDirectory(customFolder);
                return (customFolder, null);
            }
            string? backupFolder = null, screenshotFolder = null;
            string? name = GameLauncherService.GetGameExeName(CurrentGameBiz)?.Replace(".exe", "");
            string? relativePath = CurrentGameBiz.Game switch
            {
                GameBiz.hk4e => "ScreenShot",
                GameBiz.hkrpg => @"StarRail_Data\ScreenShots",
                GameBiz.bh3 => @"ScreenShot",
                GameBiz.nap => @"ScreenShot",
                // 星布谷地的游戏内相册叫 PhotoAlbum，不是其他游戏的 ScreenShot
                GameBiz.hyg => "PhotoAlbum",
                _ => null,
            };
            if (name is null || relativePath is null)
            {
                var config = await _hoyoplayService.GetGameConfigAsync(CurrentGameId);
                if (config is not null)
                {
                    name ??= config.ExeFileName.Replace(".exe", "");
                    relativePath ??= config.GameScreenshotDir;
                }
            }
            string folder = Path.Join(ScreenshotHelper.GetScreenshotFolder(), name);
            Directory.CreateDirectory(folder);
            backupFolder = folder;
            string? installPath = GameLauncherService.GetGameInstallPath(CurrentGameId);
            folder = Path.Join(installPath, relativePath);
            if (Directory.Exists(folder))
            {
                screenshotFolder = folder;
            }
            return (backupFolder, screenshotFolder);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Get game screenshot path");
        }
        return (null, null);
    }


    private FileSystemWatcher CreateFileSystemWatcher(string folder)
    {
        var watcher = new FileSystemWatcher(folder);
        watcher.NotifyFilter = NotifyFilters.FileName;
        foreach (var item in ScreenshotHelper.WatcherFilters)
        {
            watcher.Filters.Add(item);
        }
        watcher.Created += FileSystemWatcher_Created;
        watcher.Deleted += FileSystemWatcher_Deleted;
        watcher.EnableRaisingEvents = true;
        return watcher;
    }


    private async void FileSystemWatcher_Created(object sender, FileSystemEventArgs e)
    {
        try
        {
            if (e.ChangeType == WatcherChangeTypes.Created)
            {
                string name = Path.GetFileName(e.FullPath);
                if (_screenshotDict.ContainsKey(name))
                {
                    return;
                }
                // 正在录制的录像写完后由 OnScreenRecordSaved 加入
                bool supported = ScreenshotHelper.IsSupportedExtension(e.FullPath) || (ScreenshotHelper.IsRecording(e.FullPath) && !ScreenRecordService.IsWriting(e.FullPath));
                if (supported && File.Exists(e.FullPath))
                {
                    await ScreenshotHelper.WaitForFileReleaseAsync(e.FullPath, CancellationToken.None);
                    var item = new ScreenshotItem(e.FullPath);
                    DispatcherQueue.TryEnqueue(() => AddItem(item));
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "File system watcher created event");
        }
    }


    private void FileSystemWatcher_Deleted(object sender, FileSystemEventArgs e)
    {
        try
        {
            string name = Path.GetFileName(e.FullPath);
            if (_screenshotDict.TryGetValue(name, out ScreenshotItem? item))
            {
                if (e.FullPath == item.FilePath)
                {
                    DispatcherQueue.TryEnqueue(() =>
                    {
                        // 被同名文件覆盖时也会通知删除
                        if (File.Exists(item.FilePath))
                        {
                            return;
                        }
                        RemoveItem(item);
                        UpdateSelectCountText();
                    });
                }
            }
        }
        catch { }
    }



    [RelayCommand]
    private void OpenImageBatchConvertWindow()
    {
        try
        {
            var list = MutliSelect ? GridView_Images.SelectedItems.Cast<ScreenshotItem>().Where(x => x.IsImage).ToList() : [];
            new ImageBatchConvertWindow().Activate(list);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Open image batch convert window");
        }
    }


    [RelayCommand]
    private async Task ManageScreenshotFolderAsync()
    {
        try
        {
            var dialog = new ScreenshotFolderManageDialog
            {
                Folders = _folders,
                CurrentGameId = this.CurrentGameId,
                XamlRoot = this.XamlRoot,
            };
            await dialog.ShowAsync();
            if (dialog.FolderChanged)
            {
                string folder = string.Join(';', dialog.Folders.Where(x => x.CanRemove).Select(x => x.Folder));
                AppConfig.SetExternalScreenshotFolder(CurrentGameBiz, folder);
                Initialize();
                UpdateSelectCountText();
            }
        }
        catch { }
    }


    private void GridView_Images_ItemClick(object sender, ItemClickEventArgs e)
    {
        try
        {
            if (GridView_Images.SelectionMode is ListViewSelectionMode.None)
            {
                if (e.ClickedItem is ScreenshotItem item)
                {
                    OpenItem(item);
                }
            }
        }
        catch (Exception ex)
        {
            OnOpenItemFailed(ex);
        }
    }


    /// <summary>截图用图片查看器打开，录像用系统默认的播放器打开。</summary>
    private void OpenItem(ScreenshotItem item)
    {
        if (item.IsVideo)
        {
            _ = OpenWithDefaultAppAsync(item);
        }
        else
        {
            // 先取窗口 ID 再建窗口：反过来的话，取 ID 失败会留下一个看不见的窗口
            var windowId = this.XamlRoot.ContentIslandEnvironment.AppWindowId;
            _ = new ImageViewWindow2().ShowWindowAsync(windowId, item, _screenshotItems);
        }
    }


    /// <summary>打开截图或录像失败时写日志并提示，不能让点击看起来毫无反应。</summary>
    /// <param name="ex">失败原因。</param>
    private void OnOpenItemFailed(Exception ex)
    {
        _logger.LogError(ex, "Open screenshot item");
        InAppToast.MainWindow?.Error(ex);
    }


    private async void GridView_Images_DragItemsStarting(object sender, DragItemsStartingEventArgs e)
    {
        try
        {
            var list = new List<StorageFile>();
            foreach (var dragItem in e.Items)
            {
                if (dragItem is ScreenshotItem item)
                {
                    if (File.Exists(item.FilePath))
                    {
                        var file = await StorageFile.GetFileFromPathAsync(item.FilePath);
                        list.Add(file);
                    }
                }
            }
            if (list.Count > 0)
            {
                e.Data.RequestedOperation = DataPackageOperation.Copy;
                e.Data.SetStorageItems(list, true);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Drag image starting");
        }
    }


    private void GridView_Images_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        UpdateSelectCountText();
    }



    #region Current Date


    private ScrollViewer? _imagesScrollViewer;

    private bool _currentDateUpdateQueued;


    private void ScrollViewer_Images_ViewChanged(object? sender, ScrollViewerViewChangedEventArgs e)
    {
        UpdateCurrentDate();
        // 跳转式滚动（回到顶部、键盘翻页）触发时容器还在旧位置，算出的是跳转前的日期，且之后不会再触发；布局后再算一次
        QueueUpdateCurrentDate();
    }


    private void GridView_Images_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        QueueUpdateCurrentDate();
    }


    private void GridView_Images_Items_VectorChanged(IObservableVector<object> sender, IVectorChangedEventArgs e)
    {
        QueueUpdateCurrentDate();
    }


    /// <summary>
    /// 等下一轮布局完成后再刷新当前日期。增删截图、改变列表宽度后，容器位置要到下一轮布局才更新，立即计算会拿到旧位置。
    /// </summary>
    private void QueueUpdateCurrentDate()
    {
        if (_currentDateUpdateQueued)
        {
            return;
        }
        _currentDateUpdateQueued = true;
        GridView_Images.LayoutUpdated += OnLayoutUpdated;

        void OnLayoutUpdated(object? sender, object e)
        {
            GridView_Images.LayoutUpdated -= OnLayoutUpdated;
            // 不在布局回调里同步读写界面，推到本轮布局之后
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
            {
                _currentDateUpdateQueued = false;
                UpdateCurrentDate();
            });
        }
    }


    /// <summary>
    /// 刷新按钮栏左侧的当前日期：显示最后一个已滚出列表顶边的分组标题。
    /// 第一个分组的标题还在列表里时隐藏，免得同一个日期上下各出现一次。
    /// </summary>
    private void UpdateCurrentDate()
    {
        try
        {
            string? date = null;
            if (_imagesScrollViewer is not null
                && ScreenshotGroups is { Count: > 0 } groups
                && GridView_Images.ItemsPanelRoot is ItemsWrapGrid panel
                && panel.FirstVisibleIndex >= 0
                && GridView_Images.ContainerFromIndex(panel.FirstVisibleIndex) is DependencyObject container
                && GridView_Images.ItemFromContainer(container) is ScreenshotItem item)
            {
                int groupIndex = -1;
                for (int i = 0; i < groups.Count; i++)
                {
                    if (groups[i].Header == item.TimeMonthDay)
                    {
                        groupIndex = i;
                        break;
                    }
                }
                if (groupIndex >= 0)
                {
                    // 首个可见项所在分组的标题过半滚出顶边，才算进入这一组；之前仍显示上一组，交接时机和原来的吸顶一致。
                    // 标题容器没有实现时说明它早已远离视口（标题总在本组项目上方），按已滚出处理。
                    bool headerPassed = true;
                    if (GridView_Images.GroupHeaderContainerFromItemContainer(container) is FrameworkElement header)
                    {
                        double top = header.TransformToVisual(_imagesScrollViewer).TransformPoint(default).Y;
                        headerPassed = top + header.ActualHeight / 2 <= 0;
                    }
                    if (headerPassed)
                    {
                        date = groups[groupIndex].Header;
                    }
                    else if (groupIndex > 0)
                    {
                        date = groups[groupIndex - 1].Header;
                    }
                }
            }
            if (date is null)
            {
                TextBlock_CurrentDate.Visibility = Visibility.Collapsed;
            }
            else
            {
                if (TextBlock_CurrentDate.Text != date)
                {
                    TextBlock_CurrentDate.Text = date;
                }
                TextBlock_CurrentDate.Visibility = Visibility.Visible;
            }
        }
        catch (Exception ex)
        {
            // 滚动中每帧都会调用，用 Debug 级别避免刷屏
            _logger.LogDebug(ex, "Update current date");
        }
    }


    #endregion


    private void UpdateSelectCountText()
    {
        try
        {
            int count = ScreenshotGroups?.Sum(x => x.Count) ?? 0;
            if (MutliSelect)
            {
                SelectCountText = $"{GridView_Images.SelectedItems.Count}/{count}";
            }
            else
            {
                SelectCountText = $"{count}";
            }
        }
        catch { }
    }



    private void MenuFlyoutItem_ScreenshotInfo_Loading(FrameworkElement sender, object args)
    {
        try
        {
            if (sender.DataContext is ScreenshotItem item)
            {
                item.UpdatePixelSize();
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Get image pixel size");
        }
    }


    private void MenuFlyoutItem_Open_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (sender is FrameworkElement { DataContext: ScreenshotItem item })
            {
                OpenItem(item);
            }
        }
        catch (Exception ex)
        {
            OnOpenItemFailed(ex);
        }
    }


    private void MenuFlyoutItem_Trim_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (sender is FrameworkElement { DataContext: ScreenshotItem item })
            {
                var window = new VideoTrimWindow();
                window.Activate();
                _ = window.OpenAsync(item.FilePath);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Open video trim window");
        }
    }


    private async void MenuFlyoutItem_LosslessCut_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (sender is FrameworkElement { DataContext: ScreenshotItem item })
            {
                if (File.Exists(item.FilePath))
                {
                    await LosslessCutLauncher.OpenAsync(item.FilePath, this.XamlRoot);
                }
                else
                {
                    InAppToast.MainWindow?.Warning(Lang.ImageViewWindow2_FileDoesNotExist, item.FilePath, 3000);
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Open recording with LosslessCut");
            InAppToast.MainWindow?.Error(Lang.LosslessCut_CannotStart, ex.Message);
        }
    }


    private async void MenuFlyoutItem_CopyFile_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (GridView_Images.SelectionMode is ListViewSelectionMode.Multiple && GridView_Images.SelectedItems.Count > 0)
            {
                var list = new List<StorageFile>();
                foreach (ScreenshotItem item in GridView_Images.SelectedItems.Cast<ScreenshotItem>())
                {
                    if (File.Exists(item.FilePath))
                    {
                        var file = await StorageFile.GetFileFromPathAsync(item.FilePath);
                        list.Add(file);
                    }
                }
                if (list.Count > 0)
                {
                    ClipboardHelper.SetStorageItems(DataPackageOperation.Copy, list.ToArray());
                    InAppToast.MainWindow?.Success(Lang.ImageViewWindow2_CopiedToClipboard, string.Format(Lang.ScreenshotPage_Total0Files, list.Count), 1500);
                }
            }
            else if (sender is FrameworkElement fe && fe.DataContext is ScreenshotItem item)
            {
                if (File.Exists(item.FilePath))
                {
                    var file = await StorageFile.GetFileFromPathAsync(item.FilePath);
                    ClipboardHelper.SetStorageItems(DataPackageOperation.Copy, file);
                    InAppToast.MainWindow?.Success(Lang.ImageViewWindow2_CopiedToClipboard, null, 1500);
                }
                else
                {
                    InAppToast.MainWindow?.Warning(Lang.ImageViewWindow2_FileDoesNotExist, item.FilePath, 3000);
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to copy file to clipboard");
        }
    }


    private async void MenuFlyoutItem_CopyAsJPG_Click(object sender, RoutedEventArgs e)
    {
        static string GetSizeString(long size)
        {
            const double KB = 1 << 10;
            const double MB = 1 << 20;
            if (size >= MB)
            {
                return $"{size / MB:F2} MB";
            }
            else
            {
                return $"{size / KB:F2} KB";
            }
        }
        try
        {
            if (sender is FrameworkElement fe && fe.DataContext is ScreenshotItem item)
            {
                if (File.Exists(item.FilePath))
                {
                    string jpgFilePath = await ScreenshotHelper.ConvertToJpgAsync(item.FilePath);
                    var file = await StorageFile.GetFileFromPathAsync(jpgFilePath);
                    ClipboardHelper.SetStorageItems(DataPackageOperation.Copy, file);
                    InAppToast.MainWindow?.Success($"{Lang.ImageViewWindow2_CopiedToClipboard} ({GetSizeString(new FileInfo(jpgFilePath).Length)})", null, 1500);
                }
                else
                {
                    InAppToast.MainWindow?.Warning(Lang.ImageViewWindow2_FileDoesNotExist, item.FilePath, 3000);
                }
            }
        }
        catch (Exception ex)
        {
            InAppToast.MainWindow?.Error(Lang.ImageViewWindow2_CopyAsJPG, ex.Message, 3000);
            _logger.LogError(ex, "Failed to copy file as JPG to clipboard");
        }
    }


    /// <summary>
    /// 复制文件名（含扩展名）到剪贴板；多选模式下复制全部选中项，每行一个。
    /// </summary>
    private void MenuFlyoutItem_CopyFileName_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (GridView_Images.SelectionMode is ListViewSelectionMode.Multiple && GridView_Images.SelectedItems.Count > 0)
            {
                var names = GridView_Images.SelectedItems.Cast<ScreenshotItem>().Select(x => x.FileName).ToList();
                ClipboardHelper.SetText(string.Join(Environment.NewLine, names));
                InAppToast.MainWindow?.Success(Lang.ImageViewWindow2_CopiedToClipboard, string.Format(Lang.ScreenshotPage_Total0Files, names.Count), 1500);
            }
            else if (sender is FrameworkElement { DataContext: ScreenshotItem item })
            {
                ClipboardHelper.SetText(item.FileName);
                InAppToast.MainWindow?.Success(Lang.ImageViewWindow2_CopiedToClipboard, item.FileName, 1500);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to copy file name to clipboard");
        }
    }


    private async void MenuFlyoutItem_OpenInExplorer_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (sender is FrameworkElement fe && fe.DataContext is ScreenshotItem item)
            {
                if (File.Exists(item.FilePath))
                {
                    var file = await StorageFile.GetFileFromPathAsync(item.FilePath);
                    var options = new FolderLauncherOptions();
                    options.ItemsToSelect.Add(file);
                    await Launcher.LaunchFolderAsync(await file.GetParentAsync(), options);
                }
                else
                {
                    InAppToast.MainWindow?.Warning(Lang.ImageViewWindow2_FileDoesNotExist, item.FilePath, 3000);
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to open file in explorer");
        }
    }


    private async void MenuFlyoutItem_OpenWithDefault_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: ScreenshotItem item })
        {
            await OpenWithDefaultAppAsync(item);
        }
    }


    /// <summary>用系统默认应用打开。</summary>
    private async Task OpenWithDefaultAppAsync(ScreenshotItem item)
    {
        try
        {
            if (File.Exists(item.FilePath))
            {
                var file = await StorageFile.GetFileFromPathAsync(item.FilePath);
                await Launcher.LaunchFileAsync(file);
            }
            else
            {
                InAppToast.MainWindow?.Warning(Lang.ImageViewWindow2_FileDoesNotExist, item.FilePath, 3000);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to open file with default application");
        }
    }


    private async void MenuFlyoutItem_OpenWith_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (sender is FrameworkElement fe && fe.DataContext is ScreenshotItem item)
            {
                if (File.Exists(item.FilePath))
                {
                    var file = await StorageFile.GetFileFromPathAsync(item.FilePath);
                    var options = new LauncherOptions { DisplayApplicationPicker = true };
                    await Launcher.LaunchFileAsync(file, options);
                }
                else
                {
                    InAppToast.MainWindow?.Warning(Lang.ImageViewWindow2_FileDoesNotExist, item.FilePath, 3000);
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to open file with application picker");
        }
    }


    private async void MenuFlyoutItem_Delete_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (GridView_Images.SelectionMode is ListViewSelectionMode.Multiple && GridView_Images.SelectedItems.Count > 0)
            {
                var list = GridView_Images.SelectedItems.Cast<ScreenshotItem>().ToList();
                foreach (ScreenshotItem item in list)
                {
                    if (File.Exists(item.FilePath))
                    {
                        var file = await StorageFile.GetFileFromPathAsync(item.FilePath);
                        await file.DeleteAsync();
                    }
                    RemoveItem(item);
                }
            }
            else if (sender is FrameworkElement fe && fe.DataContext is ScreenshotItem item)
            {
                if (File.Exists(item.FilePath))
                {
                    var file = await StorageFile.GetFileFromPathAsync(item.FilePath);
                    await file.DeleteAsync();
                }
                RemoveItem(item);
            }
        }
        catch (UnauthorizedAccessException ex)
        {
            // TODO 使用 RPC 删除
            InAppToast.MainWindow?.Warning(Lang.ImageViewWindow2_UnableToDeleteTheFile, Lang.ImageViewWindow2_InsufficientPermissionsOrTheFileIsInUse, 5000);
            _logger.LogError(ex, "Failed to delete image file");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to delete image file");
        }
    }


}
