using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Starward.Core;
using Starward.Core.HoYoPlay;
using Starward.Features.Background;
using Starward.Features.CustomGame;
using Starward.Features.GameInstall;
using Starward.Features.GameLauncher;
using Starward.Features.HoYoPlay;
using Starward.Features.Setting;
using Starward.Features.ViewHost;
using Starward.Helpers;
using Starward.RPC;
using Starward.RPC.GameInstall;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Windows.Foundation;


namespace Starward.Features.GameSelector;

[INotifyPropertyChanged]
public sealed partial class GameSelector : UserControl
{


    public event EventHandler<(GameId, bool DoubleTapped)>? CurrentGameChanged;


    private readonly ILogger<GameSelector> _logger = AppConfig.GetLogger<GameSelector>();


    private readonly HoYoPlayService _hoyoplayService = AppConfig.GetService<HoYoPlayService>();


    private readonly GameLauncherService _gameLauncherService = AppConfig.GetService<GameLauncherService>();

    private readonly GameInstallService _gameInstallService = AppConfig.GetService<GameInstallService>();

    private readonly GamePackageService _gamePackageService = AppConfig.GetService<GamePackageService>();


    private readonly GameIconDragReorder _gameIconDragReorder;


    private readonly GameCardSwitchAnimator _gameCardSwitchAnimator = new();



    public GameSelector()
    {
        this.InitializeComponent();
        _gameIconDragReorder = new GameIconDragReorder(ListView_GameIcons, MoveGameBizIcon);
        _gameIconDragReorder.DragEnded += GameIconDragReorder_DragEnded;
        InitializeGameSelector();
        this.Loaded += GameSelector_Loaded;
        WeakReferenceMessenger.Default.Register<LanguageChangedMessage>(this, OnLanguageChanged);
        WeakReferenceMessenger.Default.Register<MainWindowStateChangedMessage>(this, OnMainWindowStateChanged);
        WeakReferenceMessenger.Default.Register<MainWindowDragRectAdaptToGameIconMessage>(this, OnMainWindowStateChanged);
        WeakReferenceMessenger.Default.Register<SelectGameBizMessage>(this, OnSelectGameBiz);
        WeakReferenceMessenger.Default.Register<GameInstallPathChangedMessage>(this, OnGameInstallPathChanged);
        _installedGamesMotion = new InstalledGamesPanelMotion(Border_InstalledGames,
                                                              ScrollViewer_InstalledGameRows,
                                                              ItemsControl_InstalledGameRows,
                                                              ItemsControl_InstalledGameChips,
                                                              Border_InstalledGamesChevron,
                                                              Button_RefreshInstalledGames,
                                                              Border_InstalledGameHover,
                                                              Grid_InstalledGameRowsHost,
                                                              () => InstalledGamesExpanded,
                                                              ApplyInstalledGamesLayout);
        // 行内按钮可能把移动事件标记为已处理
        ScrollViewer_InstalledGameRows.AddHandler(PointerMovedEvent, new Microsoft.UI.Xaml.Input.PointerEventHandler(ScrollViewer_InstalledGameRows_PointerMoved), true);
        _installedGamesExpandedTarget = AppConfig.IsInstalledGamesSummaryExpanded;
        ApplyInstalledGamesLayout(_installedGamesExpandedTarget);
        FontIcon_InstalledGamesChevron.Rotation = _installedGamesExpandedTarget ? 180 : 0;
    }



    /// <summary>
    /// 切到指定游戏（点击系统通知打开主窗口时），效果同单击该游戏图标。不在已选图标里时按初始化的做法临时建一个图标。
    /// </summary>
    /// <param name="_">消息发送方（未使用）。</param>
    /// <param name="message">要切到的游戏区服。</param>
    private void OnSelectGameBiz(object _, SelectGameBizMessage message)
    {
        GameBiz target = SelectGameBizMessage.ResolveTarget(CurrentGameBiz, message.GameBiz);
        if (target == CurrentGameBiz)
        {
            return;
        }
        GameBizIcon? icon = GameBizIcons.FirstOrDefault(x => x.GameBiz == target);
        if (icon is null)
        {
            if (!CustomGameService.IsAvailable(target))
            {
                return;
            }
            icon = new GameBizIcon(target);
        }
        if (CurrentGameBizIcon is not null)
        {
            CurrentGameBizIcon.IsSelected = false;
        }
        CurrentGameBizIcon = icon;
        CurrentGameBiz = icon.GameBiz;
        CurrentGameId = icon.GameId;
        icon.IsSelected = true;
        CurrentGameChanged?.Invoke(this, (icon.GameId, false));
        AppConfig.CurrentGameBiz = icon.GameBiz;
    }



    public GameBiz CurrentGameBiz { get; set; }


    public GameId? CurrentGameId { get; set; }


    public ObservableCollection<GameBizIcon> GameBizIcons { get; set => SetProperty(ref field, value); } = new();


    public GameBizIcon? CurrentGameBizIcon
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                OnPropertyChanged(nameof(ShowCachedCurrentIcon));
                OnPropertyChanged(nameof(ShowLocalCurrentIcon));
            }
        }
    }


    /// <summary>
    /// 左上角当前游戏图标：官方游戏走 <c>CachedImage</c>。
    /// </summary>
    public bool ShowCachedCurrentIcon => !IsPinned && CurrentGameBizIcon is { IsCustom: false };


    /// <summary>
    /// 左上角当前游戏图标：自定义游戏走本地 <see cref="Microsoft.UI.Xaml.Media.Imaging.BitmapImage"/>。
    /// </summary>
    public bool ShowLocalCurrentIcon => !IsPinned && CurrentGameBizIcon is { IsCustom: true };


    /// <summary>
    /// 待选图标栏是否固定。固定时左上角显示箭头图标而不是当前游戏图标，两个图标属性要一起刷新。
    /// </summary>
    public bool IsPinned
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                OnPropertyChanged(nameof(ShowCachedCurrentIcon));
                OnPropertyChanged(nameof(ShowLocalCurrentIcon));
            }
        }
    }


    private bool ignoreDpiChanged = false;

    private double lastScale = 1;



    public void InitializeGameSelector()
    {
        List<GameInfo> gameInfos = GetCachedGameInfos();
        InitializeGameIconsArea(gameInfos);
        UnpinReservationGames(gameInfos);
        InitializeGameServerArea(gameInfos);
    }



    /// <summary>
    /// 把预约中的游戏从顶部图标栏取消固定。固定与取消固定都在区服菜单里，而预约游戏已经没有区服菜单，
    /// 之前固定过的就再也取消不了；游戏上线（不再是预约状态）后照常可以固定。
    /// 移除会触发 <see cref="GameBizIcons_CollectionChanged"/> 写回 <see cref="AppConfig.SelectedGameBizs"/>。
    /// </summary>
    /// <param name="gameInfos">各游戏的基本信息（含预约状态）</param>
    private void UnpinReservationGames(List<GameInfo> gameInfos)
    {
        try
        {
            HashSet<GameBiz> reservationBizs = gameInfos.Where(x => x.DisplayStatus is GameInfoDisplayStatus.LAUNCHER_GAME_DISPLAY_STATUS_RESERVATION_ENABLED)
                                                        .Select(x => x.GameBiz)
                                                        .ToHashSet();
            if (reservationBizs.Count == 0)
            {
                return;
            }
            foreach (GameBizIcon icon in GameBizIcons.Where(x => reservationBizs.Contains(x.GameBiz)).ToList())
            {
                GameBizIcons.Remove(icon);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Unpin reservation games");
        }
    }



    private async void GameSelector_Loaded(object sender, RoutedEventArgs e)
    {
        this.XamlRoot.Changed -= XamlRoot_Changed;
        this.XamlRoot.Changed += XamlRoot_Changed;
        _installedGamesMotion.OnRasterizationScaleChanged(this.XamlRoot.RasterizationScale);
        await Task.Delay(1000);
        await UpdateGameInfoAsync();
    }



    private void XamlRoot_Changed(XamlRoot sender, XamlRootChangedEventArgs args)
    {
        // 窗口尺寸变化也会触发此事件，图标区的最大宽度需要跟着窗口走
        UpdateGameIconsAreaMaxWidth();
        _installedGamesMotion.OnRasterizationScaleChanged(sender.RasterizationScale);
        if (ignoreDpiChanged)
        {
            return;
        }
        if (lastScale != sender.RasterizationScale)
        {
            lastScale = sender.RasterizationScale;
            UpdateDragRectangles();
        }
    }





    private async void OnLanguageChanged(object? _, LanguageChangedMessage __)
    {
        this.Bindings.Update();
        UpdateInstalledGamesTexts();
        await UpdateGameInfoAsync();
    }




    private async void OnMainWindowStateChanged(object? _, MainWindowStateChangedMessage message)
    {
        try
        {
            if (message.Activate && (message.ElapsedOver(TimeSpan.FromMinutes(10)) || message.IsCrossingHour))
            {
                await UpdateGameInfoAsync();
            }
        }
        catch { }
    }



    private void OnMainWindowStateChanged(object? _, MainWindowDragRectAdaptToGameIconMessage message)
    {
        if (!message.IgnoreDpiChanged)
        {
            UpdateDragRectangles();
        }
        ignoreDpiChanged = message.IgnoreDpiChanged;
    }




    private List<GameInfo> GetCachedGameInfos()
    {
        try
        {
            string? json = AppConfig.CachedGameInfo;
            if (!string.IsNullOrWhiteSpace(json))
            {
                return JsonSerializer.Deserialize<List<GameInfo>>(json) ?? [];
            }
        }
        catch { }
        return [];
    }




    #region Game Icon


    /// <summary>
    /// 初始化游戏图标区域
    /// </summary>
    private void InitializeGameIconsArea(List<GameInfo> gameInfos)
    {
        try
        {
            GameBizIcons.CollectionChanged -= GameBizIcons_CollectionChanged;
            GameBizIcons.Clear();

            // 从配置文件读取已选的 GameBiz
            string? bizs = AppConfig.SelectedGameBizs;
            foreach (string str in bizs?.Split(',')?.Distinct() ?? [])
            {
                // 自定义游戏只看格式会被当成已知，删掉的要排除
                if (GameBiz.TryParse(str, out GameBiz biz) && CustomGameService.IsAvailable(biz))
                {
                    // 已知的 GameBiz
                    GameBizIcons.Add(new GameBizIcon(biz));
                }
                else if (gameInfos.FirstOrDefault(x => x.GameBiz == biz) is GameInfo info)
                {
                    // 由 HoYoPlay API 获取，但未适配的 GameBiz
                    GameBizIcons.Add(new GameBizIcon(info));
                }
            }
            // 自定义游戏不进游戏卡片，图标栏是唯一入口：已选列表里漏掉的（如手改过配置）补在末尾，免得再也找不回来
            foreach (CustomGameInfo custom in CustomGameService.GetAll())
            {
                if (!GameBizIcons.Any(x => x.GameBiz == custom.GameBiz))
                {
                    GameBizIcons.Add(new GameBizIcon(custom.GameBiz));
                }
            }

            // 选取当前游戏。先清空：GameBizIcon 按区服判等，运行中重建（自定义游戏增删改、自动查找）时把同一区服的新实例
            // 赋给 CurrentGameBizIcon 会被 SetProperty 当成没变而丢掉，选中态落在旧实例上，图标栏里的新图标一直是暗的
            CurrentGameBizIcon = null;
            GameBiz lastSelectedGameBiz = AppConfig.CurrentGameBiz;
            if (GameBizIcons.FirstOrDefault(x => x.GameBiz == lastSelectedGameBiz) is GameBizIcon icon)
            {
                CurrentGameBizIcon = icon;
                CurrentGameBizIcon.IsSelected = true;
                CurrentGameBiz = lastSelectedGameBiz;
            }
            else if (gameInfos.FirstOrDefault(x => x.GameBiz == lastSelectedGameBiz) is GameInfo info)
            {
                CurrentGameBizIcon = new GameBizIcon(info);
                CurrentGameBizIcon.IsSelected = true;
                CurrentGameBiz = lastSelectedGameBiz;
            }

            CurrentGameId = CurrentGameBizIcon?.GameId;
            if (CurrentGameId is not null)
            {
                CurrentGameChanged?.Invoke(this, (CurrentGameId, false));
            }

            // Pin 是切换：添加、编辑、删除自定义游戏后会在运行中重建，已固定时再调就成了取消固定
            if (AppConfig.IsGameBizSelectorPinned && !IsPinned)
            {
                Pin();
            }

            GameBizIcons.CollectionChanged += GameBizIcons_CollectionChanged;
        }
        catch { }
        if (GameBizIcons.Count == 0 && CurrentGameBizIcon is null)
        {
            TeachTip_SelectGame.IsOpen = true;
        }
    }



    /// <summary>
    /// 游戏图标区域是否可见
    /// </summary>
    public bool GameIconsAreaVisible
    {
        get => Grid_GameIconsArea.Translation == Vector3.Zero;
        set
        {
            if (value)
            {
                Grid_GameIconsArea.Translation = Vector3.Zero;
            }
            else
            {
                Grid_GameIconsArea.Translation = new Vector3(0, -100, 0);
            }
            UpdateDragRectangles();
        }
    }


    /// <summary>
    /// 更新窗口拖拽区域：从游戏图标右侧起，到右上角自绘最小化/关闭按钮左侧止。
    /// 不得用超宽矩形盖住标题栏按钮；否则跨显示器后若 Passthrough 未及时刷新，关闭按钮会无法点击。
    /// </summary>
    public void UpdateDragRectangles()
    {
        try
        {
            if (this.XamlRoot is null)
            {
                return;
            }

            UpdateGameIconsAreaMaxWidth();

            double x = Border_CurrentGameIcon.ActualWidth;
            if (GameIconsAreaVisible)
            {
                x = Border_CurrentGameIcon.ActualWidth + Grid_GameIconsArea.ActualWidth;
            }

            // 窗口客户区逻辑宽度；右上角两个 48 DIP 按钮不参与拖动
            double windowWidthDip = GetWindowWidthDip();
            double dragWidth = Math.Max(0, windowWidthDip - MainWindow.CaptionButtonsWidthDip - x);
            this.XamlRoot.SetWindowDragRectangles([new Rect(x, 0, dragWidth, 48)]);
        }
        catch { }
    }



    /// <summary>
    /// 窗口客户区的逻辑宽度（DIP），XamlRoot 未就绪时返回 0
    /// </summary>
    private double GetWindowWidthDip()
    {
        if (this.XamlRoot is null)
        {
            return 0;
        }
        double width = this.XamlRoot.Size.Width;
        if (width <= 0)
        {
            width = AppWindow.GetFromWindowId(this.XamlRoot.ContentIslandEnvironment.AppWindowId).Size.Width
                / this.XamlRoot.RasterizationScale;
        }
        return width;
    }



    /// <summary>
    /// 限制横排游戏图标区域的最大宽度，固定的游戏过多时超出部分改为横向滚动，
    /// 避免图标被窗口右边缘裁掉或压在标题栏按钮下面。
    /// 最大宽度只由窗口宽度决定，不读取图标区自身尺寸，避免尺寸联动造成布局回环。
    /// </summary>
    private void UpdateGameIconsAreaMaxWidth()
    {
        try
        {
            double windowWidthDip = GetWindowWidthDip();
            if (windowWidthDip <= 0)
            {
                return;
            }
            // 左侧让开当前游戏图标（Margin.Left），右侧让开自绘的最小化/关闭按钮
            double maxWidth = windowWidthDip - Grid_GameIconsArea.Margin.Left - MainWindow.CaptionButtonsWidthDip;
            Grid_GameIconsArea.MaxWidth = Math.Max(0, maxWidth);
        }
        catch { }
    }



    /// <summary>
    /// 鼠标移入到当前游戏图标
    /// </summary>
    /// <param name="sender"></param>
    /// <param name="e"></param>
    private void Border_CurrentGameIcon_PointerEntered(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        // 显示所有游戏图标
        GameIconsAreaVisible = true;
    }



    /// <summary>
    /// 鼠标移出当前游戏图标
    /// </summary>
    /// <param name="sender"></param>
    /// <param name="e"></param>
    private void Border_CurrentGameIcon_PointerExited(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        if (FullBackgroundVisible || IsPinned)
        {
            // 当前游戏图标被固定或者全屏显示时，不隐藏所有游戏图标
            return;
        }
        if (sender is UIElement ele)
        {
            var postion = e.GetCurrentPoint(sender as UIElement).Position;
            if (postion.X > ele.ActualSize.X - 1 && postion.Y > 0 && postion.Y < ele.ActualSize.Y)
            {
                // 从右侧移出，此时进入到所有游戏图标区域，不隐藏
                return;
            }
        }
        // 其他方向移出，隐藏所有游戏图标
        GameIconsAreaVisible = false;
    }



    /// <summary>
    /// 鼠标移出所有游戏图标区域
    /// </summary>
    /// <param name="sender"></param>
    /// <param name="e"></param>
    private void Grid_GameIconsArea_PointerExited(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        if (FullBackgroundVisible || IsPinned || _gameIconDragReorder.IsDragging)
        {
            return;
        }
        GameIconsAreaVisible = false;
    }



    /// <summary>
    /// 图标拖动结束。拖动期间指针移出图标区域不会收起，松手时指针已在区域外就在这里补上
    /// </summary>
    /// <param name="e">结束拖动的指针事件</param>
    private void GameIconDragReorder_DragEnded(Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        if (FullBackgroundVisible || IsPinned)
        {
            return;
        }
        Point point = e.GetCurrentPoint(Grid_GameIconsArea).Position;
        if (point.X < 0 || point.Y < 0 || point.X >= Grid_GameIconsArea.ActualWidth || point.Y >= Grid_GameIconsArea.ActualHeight)
        {
            GameIconsAreaVisible = false;
        }
    }



    /// <summary>
    /// 点击没有被选择的游戏图标
    /// </summary>
    /// <param name="sender"></param>
    /// <param name="e"></param>
    private void Grid_GameIcon_Tapped(object sender, Microsoft.UI.Xaml.Input.TappedRoutedEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.DataContext is GameBizIcon icon)
        {
            if (SelectIfCurrentGame(icon))
            {
                return;
            }

            if (CurrentGameBizIcon is not null)
            {
                CurrentGameBizIcon.IsSelected = false;
            }

            CurrentGameBizIcon = icon;
            CurrentGameBiz = icon.GameBiz;
            CurrentGameId = icon.GameId;
            icon.IsSelected = true;

            CurrentGameChanged?.Invoke(this, (icon.GameId, false));
            AppConfig.CurrentGameBiz = icon.GameBiz;
        }
    }



    /// <summary>
    /// 双击没有被选择的游戏图标
    /// </summary>
    /// <param name="sender"></param>
    /// <param name="e"></param>
    private void Grid_GameIcon_DoubleTapped(object sender, Microsoft.UI.Xaml.Input.DoubleTappedRoutedEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.DataContext is GameBizIcon icon)
        {
            // 双击时第一下的 Tapped 已经切过游戏，这里通常命中当前游戏，只收起全屏选择层
            if (SelectIfCurrentGame(icon))
            {
                HideFullBackground();
                return;
            }

            if (CurrentGameBizIcon is not null)
            {
                CurrentGameBizIcon.IsSelected = false;
            }

            CurrentGameBizIcon = icon;
            CurrentGameBiz = icon.GameBiz;
            CurrentGameId = icon.GameId;
            icon.IsSelected = true;
            HideFullBackground();

            CurrentGameChanged?.Invoke(this, (icon.GameId, true));
            AppConfig.CurrentGameBiz = icon.GameBiz;
        }
    }



    /// <summary>
    /// 点到的若是当前游戏，不再触发 <see cref="CurrentGameChanged"/>（否则当前页会整页重新导航），
    /// 只把选中态同步到被点的图标：当前图标可能是选中未固定区服时的另一个实例，之后才固定了同一区服。
    /// </summary>
    /// <param name="icon">被点击的图标。</param>
    /// <returns>是当前游戏时返回 <see langword="true"/>，调用方应跳过切换。</returns>
    private bool SelectIfCurrentGame(GameBizIcon icon)
    {
        if (CurrentGameBizIcon is null || icon.GameBiz != CurrentGameBiz)
        {
            return false;
        }
        if (!ReferenceEquals(icon, CurrentGameBizIcon))
        {
            CurrentGameBizIcon.IsSelected = false;
            CurrentGameBizIcon = icon;
            icon.IsSelected = true;
        }
        return true;
    }


    /// <summary>
    /// 鼠标移入到游戏图标
    /// </summary>
    /// <param name="sender"></param>
    /// <param name="e"></param>
    private void Grid_GameIcon_PointerEntered(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.DataContext is GameBizIcon icon)
        {
            if (!icon.IsSelected)
            {
                icon.MaskOpacity = 0;
            }
        }
    }



    /// <summary>
    /// 鼠标移出游戏图标
    /// </summary>
    /// <param name="sender"></param>
    /// <param name="e"></param>
    private void Grid_GameIcon_PointerExited(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.DataContext is GameBizIcon icon)
        {
            if (!icon.IsSelected)
            {
                icon.MaskOpacity = 1;
            }
        }
    }



    /// <summary>
    /// 游戏图标区域大小变化
    /// </summary>
    /// <param name="sender"></param>
    /// <param name="e"></param>
    private void Grid_GameIconsArea_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        // 拖拽区被其他内容（原神 HDR 亮度设置对话框）接管时不得覆盖，接管结束后会重新计算
        if (ignoreDpiChanged)
        {
            return;
        }
        UpdateDragRectangles();
    }



    /// <summary>
    /// 固定游戏待选区
    /// </summary>
    [RelayCommand]
    private void Pin()
    {
        IsPinned = !IsPinned;
        if (IsPinned)
        {
            GameIconsAreaVisible = true;
        }
        else
        {
            // 避免在固定时更换当前游戏，取消固定后，左上角的图标不改变的问题
            var temp = CurrentGameBizIcon;
            CurrentGameBizIcon = null;
            CurrentGameBizIcon = temp;
            if (!FullBackgroundVisible)
            {
                GameIconsAreaVisible = false;
            }
        }
        AppConfig.IsGameBizSelectorPinned = IsPinned;
    }



    /// <summary>
    /// 待选游戏变更时，保存配置
    /// </summary>
    /// <param name="sender"></param>
    /// <param name="e"></param>
    private void GameBizIcons_CollectionChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
    {
        try
        {
            var sb = new StringBuilder();
            foreach (var icon in GameBizIcons)
            {
                sb.Append(icon.GameBiz);
                sb.Append(',');
            }
            AppConfig.SelectedGameBizs = sb.ToString().TrimEnd(',');
        }
        catch { }
    }



    /// <summary>
    /// 拖拽松手后移动待选游戏。用移除再插入而不是 Move：Move 会被 WinUI 折叠成 Reset，重建全部图标。
    /// </summary>
    /// <param name="oldIndex">旧索引</param>
    /// <param name="newIndex">新索引</param>
    private void MoveGameBizIcon(int oldIndex, int newIndex)
    {
        GameBizIcon icon = GameBizIcons[oldIndex];
        // 只在插回后保存一次，缺了这个图标的中间状态不写入配置
        GameBizIcons.CollectionChanged -= GameBizIcons_CollectionChanged;
        GameBizIcons.RemoveAt(oldIndex);
        GameBizIcons.CollectionChanged += GameBizIcons_CollectionChanged;
        GameBizIcons.Insert(newIndex, icon);
    }



    #endregion





    #region Full Background 黑色半透明背景


    public bool FullBackgroundVisible => Border_FullBackground.Opacity > 0;


    [RelayCommand]
    private void ShowFullBackground()
    {
        Border_FullBackground.Opacity = 1;
        Border_FullBackground.IsHitTestVisible = true;
        Border_FullBackground.Visibility = Visibility.Visible;
        SetPanelActionsVisible(true);
        GameIconsAreaVisible = true;
        // 卡片刚变为可见时还没布局，选中态要按布局槽位计算让位，推到本轮布局之后
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, SelectCurrentGameCard);
        // 已安装游戏的统计排在卡片之后，不拖慢面板打开（30 秒内同一组目录不重扫）
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => _ = UpdateInstalledGamesAsync(force: false));
    }


    private void HideFullBackground()
    {
        Border_FullBackground.Opacity = 0;
        Border_FullBackground.IsHitTestVisible = false;
        Border_FullBackground.Visibility = Visibility.Collapsed;
        SetPanelActionsVisible(false);
        CloseReservationView();
        StopInstalledGamesMotion();
        CloseGameServerFlyout();
        if (!IsPinned)
        {
            GameIconsAreaVisible = false;
        }
    }


    private void Border_FullBackground_Tapped(object sender, Microsoft.UI.Xaml.Input.TappedRoutedEventArgs e)
    {
        var position = e.GetPosition(sender as UIElement);
        if (position.X <= Border_CurrentGameIcon.ActualWidth && position.Y <= Border_CurrentGameIcon.ActualHeight)
        {
            Border_FullBackground.Opacity = 0;
            Border_FullBackground.IsHitTestVisible = false;
            Border_FullBackground.Visibility = Visibility.Collapsed;
            SetPanelActionsVisible(false);
            CloseReservationView();
            StopInstalledGamesMotion();
            CloseGameServerFlyout();
        }
        else
        {
            HideFullBackground();
        }
    }


    /// <summary>
    /// 显示或隐藏图标栏右侧随游戏选择面板出现的按钮（固定、自动查找、添加自定义游戏）
    /// </summary>
    /// <param name="visible">是否显示。</param>
    private void SetPanelActionsVisible(bool visible)
    {
        foreach (Border border in (Border[])[Border_Pin, Border_AutoSearch, Border_AddCustomGame])
        {
            border.Opacity = visible ? 1 : 0;
            border.IsHitTestVisible = visible;
            border.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        }
    }


    #endregion





    #region Reservation 预约中的游戏



    /// <summary>
    /// 详情页取消显示后延迟折叠，保证淡出过渡播完
    /// </summary>
    private int _reservationViewCloseVersion;



    /// <summary>
    /// 打开预约游戏的详情页，叠在游戏卡片上方
    /// </summary>
    /// <param name="display">被点击的预约游戏卡片</param>
    private async void OpenReservationView(GameBizDisplay display)
    {
        try
        {
            if (ReservationView is null)
            {
                FindName(nameof(ReservationView));
            }
            if (ReservationView is null)
            {
                return;
            }
            _reservationViewCloseVersion++;
            ReservationView.Visibility = Visibility.Visible;
            ReservationView.IsHitTestVisible = true;
            ReservationView.Opacity = 1;
            GameInfo gameInfo = display.GameInfo;
            await ReservationView.ShowAsync(gameInfo, async () =>
            {
                try
                {
                    return await _hoyoplayService.GetGameReservationContentAsync(gameInfo);
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Get reservation content ({GameBiz})", gameInfo.GameBiz);
                    return null;
                }
            });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Open reservation view ({GameBiz})", display.GameInfo?.GameBiz);
        }
    }



    /// <summary>
    /// 收起详情页，回到游戏卡片
    /// </summary>
    private async void CloseReservationView()
    {
        if (ReservationView is null || !ReservationView.IsHitTestVisible)
        {
            return;
        }
        ReservationView.Close();
        ReservationView.IsHitTestVisible = false;
        ReservationView.Opacity = 0;
        int version = ++_reservationViewCloseVersion;
        await Task.Delay(400);
        if (version == _reservationViewCloseVersion && ReservationView is not null && !ReservationView.IsHitTestVisible)
        {
            ReservationView.Visibility = Visibility.Collapsed;
        }
    }



    private void ReservationView_BackRequested(object? sender, EventArgs e)
    {
        CloseReservationView();
    }



    #endregion





    #region Game Server



    public List<GameBizDisplay> GameBizDisplays { get; set => SetProperty(ref field, value); }




    /// <summary>
    /// 初始化游戏服务器选择区域
    /// </summary>
    private void InitializeGameServerArea(List<GameInfo> gameInfos)
    {
        try
        {
            var list = new List<GameBizDisplay>();

            if (LanguageUtil.FilterLanguage(CultureInfo.CurrentUICulture.Name) is "zh-cn")
            {
                // 当前语言为简体中文时，游戏信息显示从中国官服获取的内容
                foreach (var info in gameInfos)
                {
                    if (info.GameBiz.IsChinaServer() && !info.IsBilibiliServer())
                    {
                        list.Add(new GameBizDisplay { GameInfo = info });
                    }
                }
            }
            else
            {
                // 当前语言不为简体中文时，游戏信息显示从国际服获取的内容
                foreach (var info in gameInfos)
                {
                    if (info.GameBiz.IsGlobalServer())
                    {
                        list.Add(new GameBizDisplay { GameInfo = info });
                    }
                }
            }

            // 分类每个游戏的服务器信息
            foreach (var item in list)
            {
                if (item.IsReservation)
                {
                    // 预约中的游戏还没上线，不提供区服选择，点击卡片打开预约详情页
                    continue;
                }
                string game = item.GameInfo.GameBiz.Game;
                foreach (string suffix in (string[])["_cn", "_global", "_bilibili"])
                {
                    GameBiz biz = game + suffix;
                    if (biz.IsKnown())
                    {
                        var server = new GameBizIcon(biz)
                        {
                            IsPinned = GameBizIcons.Any(x => x.GameBiz == biz),
                        };
                        item.Servers.Add(server);
                    }
                    else if (gameInfos.FirstOrDefault(x => x.GameBiz == biz) is GameInfo info)
                    {
                        var server = new GameBizIcon(info)
                        {
                            IsPinned = GameBizIcons.Any(x => x.GameBiz == biz),
                        };
                        item.Servers.Add(server);
                    }
                }
            }
            // 预约中的游戏排在已上线游戏后面，其余保持接口返回的顺序（OrderBy 是稳定排序）
            GameBizDisplays = list.OrderBy(x => x.IsReservation).ToList();
        }
        catch { }
    }



    /// <summary>
    /// 更新所有游戏服务器信息，更新游戏图标
    /// </summary>
    /// <returns></returns>
    private async Task UpdateGameInfoAsync()
    {
        try
        {
            List<GameInfo> gameInfos = await _hoyoplayService.UpdateGameInfoListAsync();
            // 首次运行没有缓存的游戏信息时，启动那一次查不到预约状态，拿到最新信息后再取消固定一次
            UnpinReservationGames(gameInfos);
            InitializeGameServerArea(gameInfos);
            foreach (GameBizIcon icon in GameBizIcons)
            {
                if (icon.GameBiz.IsKnown())
                {
                    icon.UpdateInfo();
                }
                else
                {
                    GameInfo info = await _hoyoplayService.GetGameInfoAsync(icon.GameId);
                    icon.UpdateInfo(info);
                }
            }
        }
        catch { }
    }




    /// <summary>
    /// 当前打开的区服菜单。指针移到另一张卡片时收起它，照常切换选中
    /// </summary>
    private FlyoutBase? _openGameServerFlyout;


    /// <summary>
    /// 最近一次弹出区服菜单的卡片的命中容器
    /// </summary>
    private FrameworkElement? _gameServerFlyoutHitArea;


    /// <summary>
    /// 区服菜单打开期间指针进入、还没离开的下一行卡片的命中容器：为免指针移进菜单途中误关菜单，暂不切换，菜单关闭后补选
    /// </summary>
    private FrameworkElement? _hoveredGameCardWhileFlyoutOpen;


    /// <summary>
    /// 点击游戏卡片：弹出区服菜单，预约中的游戏打开详情页。悬停不弹菜单，只切换选中的卡片
    /// </summary>
    /// <param name="sender">卡片 <c>Grid_GameBizDisplay</c>。</param>
    /// <param name="e">事件参数，置为已处理以免点到下层的半透明背景收起面板。</param>
    private void Grid_GameBizDisplay_Tapped(object sender, Microsoft.UI.Xaml.Input.TappedRoutedEventArgs e)
    {
        if (sender is not FrameworkElement card)
        {
            return;
        }
        e.Handled = true;
        if (card.DataContext is GameBizDisplay { IsReservation: true } display)
        {
            OpenReservationView(display);
            return;
        }
        ShowGameServerFlyout(card);
    }


    /// <summary>
    /// 选中卡片并在它下方弹出区服菜单。
    /// </summary>
    /// <remarks>
    /// 菜单按卡片选中后放大到位的尺寸定位：另一张卡片的菜单开着时直接点击这张卡片，它才开始放大、让位，
    /// 按它此刻的边界定位，菜单会压住放大后的下沿、横向也会错开。
    /// </remarks>
    /// <param name="card">卡片 <c>Grid_GameBizDisplay</c>，区服菜单挂在它的 <c>FlyoutBase.AttachedFlyout</c> 上。</param>
    private void ShowGameServerFlyout(FrameworkElement card)
    {
        if (FlyoutBase.GetAttachedFlyout(card) is not FlyoutBase flyout)
        {
            return;
        }
        var options = new FlyoutShowOptions
        {
            Placement = FlyoutPlacementMode.Bottom,
            ShowMode = FlyoutShowMode.Transient,
        };
        // 卡片外是命中容器（让位平移），再外层是 ItemsControl 生成的 ContentPresenter（没有渲染变换）：
        // 以后者为目标，按选中卡片的最终位置（命中容器平移为 0、卡片以左上角为原点放大）给出卡片下沿中点
        if (VisualTreeHelper.GetParent(card) is Border hitArea && VisualTreeHelper.GetParent(hitArea) is FrameworkElement container)
        {
            _hoveredGameCardWhileFlyoutOpen = null;
            _gameServerFlyoutHitArea = hitArea;
            _gameCardSwitchAnimator.Select(hitArea);
            double scale = GameCardSwitchAnimator.SelectedScale;
            options.Position = new Point(hitArea.Padding.Left + (card.ActualWidth * scale / 2), hitArea.Padding.Top + (card.ActualHeight * scale));
            flyout.ShowAt(container, options);
        }
        else
        {
            _gameServerFlyoutHitArea = null;
            flyout.ShowAt(card, options);
        }
    }


    /// <summary>
    /// 关闭打开着的区服菜单（收起游戏选择面板时调用）。
    /// </summary>
    private void CloseGameServerFlyout()
    {
        _hoveredGameCardWhileFlyoutOpen = null;
        _openGameServerFlyout?.Hide();
        _openGameServerFlyout = null;
    }


    /// <summary>
    /// 区服菜单打开：记下它，指针移到另一张卡片时收起
    /// </summary>
    /// <param name="sender">区服菜单。</param>
    /// <param name="e">事件参数（未使用）。</param>
    private void Flyout_GameServers_Opened(object sender, object e)
    {
        _openGameServerFlyout = sender as FlyoutBase;
    }


    /// <summary>
    /// 区服菜单关闭：选中菜单打开期间指针移到、仍停在上面的下一行卡片，其他情况保持当前选中
    /// </summary>
    /// <param name="sender">区服菜单。</param>
    /// <param name="e">事件参数（未使用）。</param>
    private void Flyout_GameServers_Closed(object sender, object e)
    {
        // 点另一张卡片时它的菜单可能先于本菜单的 Closed 打开，这时不动选中
        if (_openGameServerFlyout != sender)
        {
            return;
        }
        _openGameServerFlyout = null;
        FrameworkElement? hovered = _hoveredGameCardWhileFlyoutOpen;
        _hoveredGameCardWhileFlyoutOpen = null;
        if (hovered is not null && FullBackgroundVisible)
        {
            _gameCardSwitchAnimator.Select(hovered);
        }
    }


    /// <summary>
    /// 指针进入游戏卡片的命中区（卡片加四周半个间距）：切换选中的卡片
    /// </summary>
    /// <param name="sender">卡片外层的命中容器。</param>
    /// <param name="e">事件参数（未使用）。</param>
    private void Border_GameBizDisplayHitArea_PointerEntered(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        if (sender is not FrameworkElement hitArea)
        {
            return;
        }
        if (_openGameServerFlyout is { IsOpen: true } flyout && _gameServerFlyoutHitArea is { } owner && hitArea != owner)
        {
            // 下一行的卡片：放大后的卡片下沿与菜单之间有一道细缝，缝下正是下一行的命中容器，指针从卡片移进菜单时会擦过它。
            // 这时不关菜单，只记下，菜单关闭后再选中
            if (GameCardSwitchAnimator.IsInLowerRow(hitArea, owner))
            {
                _hoveredGameCardWhileFlyoutOpen = hitArea;
                return;
            }
            // 移到另一张卡片：收起菜单，照常切换选中。先清掉记下的卡片，免得 Closed 里把它补选回来
            _hoveredGameCardWhileFlyoutOpen = null;
            flyout.Hide();
        }
        _gameCardSwitchAnimator.Select(hitArea);
    }


    /// <summary>
    /// 指针离开游戏卡片的命中区：离开的卡片不再在区服菜单关闭后补选
    /// </summary>
    /// <param name="sender">卡片外层的命中容器。</param>
    /// <param name="e">事件参数（未使用）。</param>
    private void Border_GameBizDisplayHitArea_PointerExited(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        if (sender == _hoveredGameCardWhileFlyoutOpen)
        {
            _hoveredGameCardWhileFlyoutOpen = null;
        }
    }


    /// <summary>
    /// 游戏卡片加载：登记到切换动画，面板正显示且还没有选中卡片时（如切换语言后卡片重建）选中当前游戏
    /// </summary>
    /// <param name="sender">卡片外层的命中容器。</param>
    /// <param name="e">事件参数（未使用）。</param>
    private void Border_GameBizDisplayHitArea_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement hitArea && hitArea.FindName("Grid_GameBizDisplay") is FrameworkElement card)
        {
            _gameCardSwitchAnimator.Register(hitArea, card, hitArea.FindName("Border_GameBizDisplay_Dim") as UIElement, hitArea.FindName("Path_GameBizDisplay_Border") as Microsoft.UI.Xaml.Shapes.Shape);
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
            {
                if (FullBackgroundVisible && !_gameCardSwitchAnimator.HasSelection)
                {
                    SelectCurrentGameCard();
                }
                else
                {
                    _gameCardSwitchAnimator.Refresh();
                }
            });
        }
    }


    /// <summary>
    /// 游戏卡片卸载：从切换动画注销
    /// </summary>
    /// <param name="sender">卡片外层的命中容器。</param>
    /// <param name="e">事件参数（未使用）。</param>
    private void Border_GameBizDisplayHitArea_Unloaded(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement hitArea)
        {
            _gameCardSwitchAnimator.Unregister(hitArea);
            if (_hoveredGameCardWhileFlyoutOpen == hitArea)
            {
                _hoveredGameCardWhileFlyoutOpen = null;
            }
        }
    }


    /// <summary>
    /// 卡片列表尺寸变化（窗口缩放）可能改变换行，让位要按新布局重算；不在布局回调里同步改，推到本轮布局之后
    /// </summary>
    /// <param name="sender">卡片列表。</param>
    /// <param name="e">事件参数（未使用）。</param>
    private void ItemsControl_GameBizDisplays_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, _gameCardSwitchAnimator.Refresh);
    }


    /// <summary>
    /// 选中当前游戏对应的卡片（不播放过渡），打开游戏选择面板时调用
    /// </summary>
    private void SelectCurrentGameCard()
    {
        string game = CurrentGameBiz.Game;
        _gameCardSwitchAnimator.SelectByData(data => data is GameBizDisplay display && !string.IsNullOrEmpty(game) && display.GameInfo?.GameBiz.Game == game);
    }


    /// <summary>
    /// 点击服务器图标
    /// </summary>
    /// <param name="sender"></param>
    /// <param name="e"></param>
    private void Button_GameServer_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (sender is FrameworkElement fe && fe.DataContext is GameBizIcon server)
            {
                SwitchToServer(server);

                // 关闭弹出的服务器选择菜单
                if (VisualTreeHelper.GetOpenPopupsForXamlRoot(this.XamlRoot).FirstOrDefault() is Popup popup)
                {
                    popup.IsOpen = false;
                }
                HideFullBackground();
            }
        }
        catch { }
    }


    /// <summary>
    /// 切换到指定区服（游戏卡片的区服菜单、已安装的游戏列表），不收起游戏选择面板
    /// </summary>
    /// <param name="server">要切换到的区服</param>
    private void SwitchToServer(GameBizIcon server)
    {
        // 已固定的区服用待选区里的那个实例，选中态才会显示在图标栏上
        GameBizIcon icon = GameBizIcons.FirstOrDefault(x => x.GameId == server.GameId) ?? server;
        if (SelectIfCurrentGame(icon))
        {
            return;
        }
        if (CurrentGameBizIcon is not null)
        {
            CurrentGameBizIcon.IsSelected = false;
        }

        // 未固定的区服也要更新 CurrentGameBiz，否则之后点回原游戏会被当成「已是当前游戏」而忽略
        CurrentGameBizIcon = icon;
        CurrentGameBiz = icon.GameBiz;
        CurrentGameId = icon.GameId;
        icon.IsSelected = true;

        CurrentGameChanged?.Invoke(this, (server.GameId, false));
        AppConfig.CurrentGameBiz = server.GameBiz;
    }


    /// <summary>
    /// 固定游戏服务器图标到待选区
    /// </summary>
    /// <param name="sender"></param>
    /// <param name="e"></param>
    private void Button_PinGameBiz_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.DataContext is GameBizIcon server)
        {
            var biz = server.GameBiz;
            if (GameBizIcons.FirstOrDefault(x => x.GameBiz == biz) is GameBizIcon icon)
            {
                GameBizIcons.Remove(icon);
                server.IsPinned = false;
            }
            else
            {
                GameBizIcons.Add(server);
                server.IsPinned = true;
            }
        }
    }




    #endregion





    #region Installed Games 已安装的游戏



    /// <summary>
    /// 已安装的区服，按游戏卡片的顺序排列
    /// </summary>
    public ObservableCollection<InstalledGameItem> InstalledGames { get; } = new();


    /// <summary>
    /// 有已安装的区服时才在卡片下方显示汇总
    /// </summary>
    public bool HasInstalledGames { get; set => SetProperty(ref field, value); }


    public string InstalledGamesCountText { get; set => SetProperty(ref field, value); } = "0";


    /// <summary>
    /// 汇总展开为详细列表；收起时是每个区服一枚小标签的迷你汇总
    /// </summary>
    public bool InstalledGamesExpanded { get; set => SetProperty(ref field, value); }


    /// <summary>
    /// 实际占用与硬链接节省的空间，第一次统计完成前为 <see langword="null"/>
    /// </summary>
    public string? InstalledGamesSummary { get; set => SetProperty(ref field, value); }


    /// <summary>
    /// 第一次统计还没完成，标题行显示「计算中」
    /// </summary>
    public bool InstalledGamesCalculating { get; set => SetProperty(ref field, value); }


    private CancellationTokenSource? _installedGamesCancellationTokenSource;


    /// <summary>
    /// 上次统计的目录（拼接成一个字符串），与 <see cref="_installedGamesScanTimestamp"/> 一起避免短时间内重复统计
    /// </summary>
    private string? _installedGamesScanKey;

    private long _installedGamesScanTimestamp;


    /// <summary>
    /// 上次统计的实际占用与硬链接节省的空间，切换语言时重新生成文字
    /// </summary>
    private (long Unique, long Saved)? _installedGamesTotal;


    /// <summary>
    /// 统计同一组目录的最短间隔：目录枚举本身很快（本机约 0.1 秒），只防止反复开关面板时连续统计
    /// </summary>
    private static readonly TimeSpan InstalledGamesRescanInterval = TimeSpan.FromSeconds(30);



    /// <summary>
    /// 迷你汇总的最大宽度，比详细列表窄：每行放 4 枚小标签
    /// </summary>
    private const double InstalledGamesCollapsedMaxWidth = 520;

    /// <summary>
    /// 详细列表的最大宽度
    /// </summary>
    private const double InstalledGamesExpandedMaxWidth = 680;


    private readonly InstalledGamesPanelMotion _installedGamesMotion;


    /// <summary>
    /// 用户选择的展开状态。收起动画播完之前布局（<see cref="InstalledGamesExpanded"/>）仍是展开的，再次点击要按这个判断
    /// </summary>
    private bool _installedGamesExpandedTarget;



    /// <summary>
    /// 点击汇总的标题行：在迷你汇总与详细列表之间切换（带揭示动画），并记住选择
    /// </summary>
    private void Button_ToggleInstalledGames_Click(object sender, RoutedEventArgs e)
    {
        _installedGamesExpandedTarget = !_installedGamesExpandedTarget;
        AppConfig.IsInstalledGamesSummaryExpanded = _installedGamesExpandedTarget;
        FontIcon_InstalledGamesChevron.Rotation = _installedGamesExpandedTarget ? 180 : 0;
        _installedGamesMotion.SetExpanded(_installedGamesExpandedTarget);
    }



    /// <summary>
    /// 切换汇总的布局：显示迷你汇总或详细列表，最大宽度跟着变。须同步生效，展开 / 收起动画要立刻量新尺寸
    /// </summary>
    /// <param name="expanded">是否显示详细列表</param>
    private void ApplyInstalledGamesLayout(bool expanded)
    {
        InstalledGamesExpanded = expanded;
        Border_InstalledGames.MaxWidth = expanded ? InstalledGamesExpandedMaxWidth : InstalledGamesCollapsedMaxWidth;
    }



    /// <summary>
    /// 游戏选择面板隐藏时：展开 / 收起动画直接落到终态，悬停高亮收起（隐藏后收不到指针离开）
    /// </summary>
    private void StopInstalledGamesMotion()
    {
        _installedGamesMotion.Complete();
        _installedGamesMotion.HideHover(animate: false);
    }



    /// <summary>
    /// 指针进入详细列表的一行：悬停高亮移过去
    /// </summary>
    /// <param name="sender">行的命中区</param>
    /// <param name="e">事件参数（未使用）。</param>
    private void Grid_InstalledGameRow_PointerEntered(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        if (sender is FrameworkElement row)
        {
            _installedGamesMotion.MoveHover(row);
        }
    }



    /// <summary>
    /// 记录指针在详细列表上的位置，滚动结束后据此找行
    /// </summary>
    /// <param name="sender">详细列表</param>
    /// <param name="e">事件参数</param>
    private void ScrollViewer_InstalledGameRows_PointerMoved(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        _installedGamesMotion.TrackPointer(e.GetCurrentPoint(null).Position);
    }



    /// <summary>
    /// 指针离开详细列表：隐藏悬停高亮。子元素的离开也会冒泡上来，指针还在列表范围内时不算
    /// </summary>
    /// <param name="sender">详细列表</param>
    /// <param name="e">事件参数</param>
    private void ScrollViewer_InstalledGameRows_PointerExited(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        Point point = e.GetCurrentPoint(ScrollViewer_InstalledGameRows).Position;
        if (point.X >= 0 && point.Y >= 0 && point.X < ScrollViewer_InstalledGameRows.ActualWidth && point.Y < ScrollViewer_InstalledGameRows.ActualHeight)
        {
            return;
        }
        _installedGamesMotion.ClearPointer();
    }



    /// <summary>
    /// 详细列表滚动结束：指针下面可能换了一行，高亮跟过去
    /// </summary>
    /// <param name="sender">详细列表</param>
    /// <param name="e">事件参数</param>
    private void ScrollViewer_InstalledGameRows_ViewChanged(object? sender, ScrollViewerViewChangedEventArgs e)
    {
        if (!e.IsIntermediate)
        {
            _installedGamesMotion.RefreshHoverAfterScroll();
        }
    }



    /// <summary>
    /// 刷新按钮：立即重新统计
    /// </summary>
    [RelayCommand]
    private async Task RefreshInstalledGamesAsync()
    {
        await UpdateInstalledGamesAsync(force: true);
    }



    /// <summary>
    /// 安装目录被修改（定位、删除路径等）后，面板正显示时立即刷新，否则等下次打开面板
    /// </summary>
    /// <param name="_">消息发送方（未使用）。</param>
    /// <param name="__">消息（未使用）。</param>
    private void OnGameInstallPathChanged(object _, GameInstallPathChangedMessage __)
    {
        _installedGamesScanKey = null;
        if (FullBackgroundVisible)
        {
            _ = UpdateInstalledGamesAsync(force: false);
        }
    }



    /// <summary>
    /// 更新已安装的游戏列表：先按设置列出已安装的区服，再在后台读取版本、安装时间，最后统计占用空间与硬链接。
    /// 区服或目录没变时原地更新，不重建列表，重新打开面板时不闪烁。
    /// </summary>
    /// <param name="force">为 <see langword="false"/> 时，<see cref="InstalledGamesRescanInterval"/> 内统计过同一组目录就不再统计</param>
    private async Task UpdateInstalledGamesAsync(bool force)
    {
        CancellationTokenSource? cts = null;
        try
        {
            List<InstalledGameItem> found = CollectInstalledGames();
            bool changed = !found.Select(x => (x.GameBiz, x.InstallPath, x.StorageRemoved))
                                 .SequenceEqual(InstalledGames.Select(x => (x.GameBiz, x.InstallPath, x.StorageRemoved)));
            if (changed)
            {
                // 行要重建，高亮停在旧位置没有意义；旧行上还在飞的图标、淡入一并停掉
                _installedGamesMotion.HideHover(animate: false);
                _installedGamesMotion.ResetRowMotion();
                InstalledGames.Clear();
                for (int i = 0; i < found.Count; i++)
                {
                    found[i].ShowDivider = i > 0;
                    InstalledGames.Add(found[i]);
                }
                InstalledGamesCountText = found.Count.ToString();
                HasInstalledGames = found.Count > 0;
                InstalledGamesSummary = null;
                _installedGamesTotal = null;
            }
            List<InstalledGameItem> items = InstalledGames.ToList();
            List<string> folders = items.Where(x => !x.StorageRemoved)
                                        .Select(x => x.InstallPath)
                                        .Distinct(StringComparer.OrdinalIgnoreCase)
                                        .ToList();
            string scanKey = string.Join('|', folders);
            if (!force && !changed && scanKey == _installedGamesScanKey && Stopwatch.GetElapsedTime(_installedGamesScanTimestamp) < InstalledGamesRescanInterval)
            {
                return;
            }

            _installedGamesCancellationTokenSource?.Cancel();
            cts = _installedGamesCancellationTokenSource = new CancellationTokenSource();
            CancellationToken token = cts.Token;
            if (items.Count == 0)
            {
                InstalledGamesCalculating = false;
                _installedGamesScanKey = null;
                return;
            }
            InstalledGamesCalculating = InstalledGamesSummary is null;

            // 版本与安装时间很快，先显示；网络位置等可能卡住的读取都放到后台线程
            var basics = await Task.Run(() => ReadInstalledGameBasicsAsync(items, token), token);
            for (int i = 0; i < items.Count; i++)
            {
                items[i].LocalVersion = basics[i].Version;
                items[i].CreationTime = basics[i].CreationTime;
                items[i].UpdateTexts();
            }

            // 读文件系统格式也可能卡在网络位置，与统计一起放到后台线程
            InstalledGameScanResult scan = await Task.Run(() => InstalledGameScanner.Scan(folders, GetHardLinkGroups(items, folders), token), token);
            token.ThrowIfCancellationRequested();
            ApplyInstalledGamesScan(items, folders, scan);
            _installedGamesScanKey = scanKey;
            _installedGamesScanTimestamp = Stopwatch.GetTimestamp();
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Update installed games");
        }
        finally
        {
            if (cts is not null && ReferenceEquals(cts, _installedGamesCancellationTokenSource))
            {
                InstalledGamesCalculating = false;
            }
        }
    }



    /// <summary>
    /// 按设置列出已安装的区服（安装目录存在，或在未连接的可移动存储设备上），按游戏卡片的顺序、同一游戏按区服顺序排列。
    /// </summary>
    /// <returns>新建的列表项，只有图标、名称与安装目录</returns>
    private List<InstalledGameItem> CollectInstalledGames()
    {
        Dictionary<string, int> gameOrder = new();
        if (GameBizDisplays is { } displays)
        {
            for (int i = 0; i < displays.Count; i++)
            {
                if (displays[i].GameInfo?.GameBiz.Game is string game)
                {
                    gameOrder.TryAdd(game, i);
                }
            }
        }
        List<(int Order, int Index, InstalledGameItem Item)> list = new();
        for (int i = 0; i < GameBiz.AllGameBizs.Count; i++)
        {
            GameBiz biz = GameBiz.AllGameBizs[i];
            if (GameId.FromGameBiz(biz) is not GameId gameId)
            {
                continue;
            }
            string? path = GameLauncherService.GetGameInstallPath(gameId, out bool storageRemoved);
            if (string.IsNullOrWhiteSpace(path))
            {
                continue;
            }
            path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
            int order = gameOrder.TryGetValue(biz.Game, out int value) ? value : int.MaxValue;
            list.Add((order, i, new InstalledGameItem(new GameBizIcon(biz), path, storageRemoved)));
        }
        return list.OrderBy(x => x.Order).ThenBy(x => x.Index).Select(x => x.Item).ToList();
    }



    /// <summary>
    /// 读取各区服的本地版本与安装目录创建时间，可移动存储设备未连接的跳过。
    /// </summary>
    /// <param name="items">已安装的区服</param>
    /// <param name="cancellationToken">取消读取</param>
    /// <returns>与 <paramref name="items"/> 一一对应的版本与创建时间</returns>
    private async Task<List<(Version? Version, DateTime? CreationTime)>> ReadInstalledGameBasicsAsync(List<InstalledGameItem> items, CancellationToken cancellationToken)
    {
        List<(Version?, DateTime?)> result = new();
        foreach (InstalledGameItem item in items)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Version? version = null;
            DateTime? creationTime = null;
            if (!item.StorageRemoved)
            {
                try
                {
                    version = await _gameLauncherService.GetLocalGameVersionAsync(item.GameBiz, item.InstallPath);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
                try
                {
                    creationTime = Directory.GetCreationTime(item.InstallPath);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
            result.Add((version, creationTime));
        }
        return result;
    }



    /// <summary>
    /// 把统计结果填到列表：每个区服的大小、共用部分、共用文件的区服与身份（本体 / 硬链接 / 同一文件夹），以及总占用。
    /// </summary>
    /// <param name="items">已安装的区服</param>
    /// <param name="folders">统计过的目录，与 <paramref name="scan"/> 的数组一一对应</param>
    /// <param name="scan">统计结果</param>
    private void ApplyInstalledGamesScan(List<InstalledGameItem> items, List<string> folders, InstalledGameScanResult scan)
    {
        foreach (InstalledGameItem item in items)
        {
            int index = folders.FindIndex(x => string.Equals(x, item.InstallPath, StringComparison.OrdinalIgnoreCase));
            if (item.StorageRemoved || index < 0)
            {
                item.UpdateTexts();
                continue;
            }
            item.TotalBytes = scan.TotalBytes[index];
            // 同一目录（或其中）的区服用的是同一批文件，不是硬链接
            List<InstalledGameItem> sameFolder = items.Where(x => x != item && !x.StorageRemoved && IsSameOrNestedFolder(x.InstallPath, item.InstallPath)).ToList();
            List<InstalledGameItem> linked = items.Where(x => x != item && !x.StorageRemoved && !sameFolder.Contains(x)
                                                         && folders.FindIndex(f => string.Equals(f, x.InstallPath, StringComparison.OrdinalIgnoreCase)) is int other
                                                         && other is >= 0 and < 64
                                                         && (scan.PartnerMasks[index] & (1UL << other)) != 0)
                                                  .ToList();
            bool samePath = sameFolder.Any(x => string.Equals(x.InstallPath, item.InstallPath, StringComparison.OrdinalIgnoreCase));
            item.SharedBytes = samePath ? scan.TotalBytes[index] : scan.SharedBytes[index];
            item.Partners = sameFolder.Concat(linked).Select(x => x.Icon).ToList();
            if (sameFolder.Count > 0)
            {
                item.LinkRole = InstalledGameLinkRole.SameFolder;
            }
            else if (linked.Count > 0)
            {
                // 与 GameInstallService.GetHardLinkSourceFolder 相同：没有来源记录，安装目录创建得最早的是本体
                InstalledGameItem source = linked.Append(item).MinBy(x => x.CreationTime ?? DateTime.MaxValue)!;
                item.LinkRole = source == item ? InstalledGameLinkRole.Source : InstalledGameLinkRole.HardLink;
            }
            else
            {
                item.LinkRole = InstalledGameLinkRole.None;
            }
            item.UpdateTexts();
        }
        AssignHardLinkTargets(items, folders, scan);

        long saved = Math.Max(0, scan.TotalBytes.Sum() - scan.UniqueBytes);
        _installedGamesTotal = (scan.UniqueBytes, saved);
        InstalledGamesSummary = GetInstalledGamesSummary(scan.UniqueBytes, saved);
    }



    /// <summary>
    /// 改为硬链接后至少能节省这么多才在硬链接列显示问号，避免因网页缓存等零碎文件提示
    /// </summary>
    private const long HardLinkHintMinBytes = 1L << 30;



    /// <summary>
    /// 统计时各目录的硬链接分组：支持硬链接的游戏按游戏分组，同组、同卷的目录之间估算还能共用多少。
    /// 硬链接要求 NTFS（与 RPC 的条件一致），其他文件系统不估算。要读文件系统格式，在后台线程调用。
    /// </summary>
    /// <param name="items">已安装的区服</param>
    /// <param name="folders">要统计的目录</param>
    /// <returns>与 <paramref name="folders"/> 一一对应的分组，不估算的为 <see langword="null"/></returns>
    private static List<string?> GetHardLinkGroups(List<InstalledGameItem> items, List<string> folders)
    {
        Dictionary<string, bool> ntfs = new(StringComparer.OrdinalIgnoreCase);
        List<string?> groups = new();
        foreach (string folder in folders)
        {
            // 同一目录可能对应多个区服（国服与 B 服共用目录），不是同一游戏时无法判断，不估算
            List<string> games = items.Where(x => string.Equals(x.InstallPath, folder, StringComparison.OrdinalIgnoreCase))
                                      .Select(x => x.GameBiz)
                                      .Where(x => GameFeatureConfig.FromGameBiz(x).SupportHardLink)
                                      .Select(x => x.Game)
                                      .Distinct()
                                      .ToList();
            string root = Path.GetPathRoot(folder) ?? folder;
            if (!ntfs.TryGetValue(root, out bool isNtfs))
            {
                isNtfs = ntfs[root] = DriveHelper.GetDriveFormat(folder) is "NTFS";
            }
            groups.Add(games.Count == 1 && isNtfs ? games[0] : null);
        }
        return groups;
    }



    /// <summary>
    /// 为还没有与任何区服共用文件的区服找一个可以改为硬链接共用的区服，找到的在硬链接列显示问号。
    /// 同一游戏、同一 NTFS 卷、预计至少节省 <see cref="HardLinkHintMinBytes"/>；两边都没共用时只提示安装得较晚的那个
    /// （链接后它成为「硬链接」、较早的成为「本体」，与本体判定一致）；对方已在某组共用文件中时优先选它，其次选节省最多的。
    /// </summary>
    /// <param name="items">已安装的区服，身份（<see cref="InstalledGameItem.LinkRole"/>）已填好</param>
    /// <param name="folders">统计过的目录，与 <paramref name="scan"/> 的数组一一对应</param>
    /// <param name="scan">统计结果</param>
    private static void AssignHardLinkTargets(List<InstalledGameItem> items, List<string> folders, InstalledGameScanResult scan)
    {
        int IndexOf(InstalledGameItem item) => folders.FindIndex(x => string.Equals(x, item.InstallPath, StringComparison.OrdinalIgnoreCase));
        for (int i = 0; i < items.Count; i++)
        {
            InstalledGameItem item = items[i];
            InstalledGameItem? target = null;
            long targetBytes = 0;
            int index = IndexOf(item);
            if (!item.StorageRemoved && index >= 0 && item.LinkRole is InstalledGameLinkRole.None && item.LocalVersion is not null)
            {
                for (int j = 0; j < items.Count; j++)
                {
                    InstalledGameItem other = items[j];
                    int otherIndex = IndexOf(other);
                    if (other == item || other.StorageRemoved || otherIndex < 0 || other.LocalVersion is null
                        || other.GameBiz.Game != item.GameBiz.Game || IsSameOrNestedFolder(other.InstallPath, item.InstallPath))
                    {
                        continue;
                    }
                    long bytes = scan.GetLinkableBytes(index, otherIndex);
                    if (bytes < HardLinkHintMinBytes)
                    {
                        continue;
                    }
                    if (other.LinkRole is InstalledGameLinkRole.None)
                    {
                        // 两边都没共用：只在安装得较晚的一边提示，创建时间相同时按列表顺序取后面的
                        DateTime mine = item.CreationTime ?? DateTime.MinValue;
                        DateTime theirs = other.CreationTime ?? DateTime.MinValue;
                        if (mine < theirs || (mine == theirs && i < j))
                        {
                            continue;
                        }
                    }
                    bool better = target is null
                        || (other.LinkRole is not InstalledGameLinkRole.None && target.LinkRole is InstalledGameLinkRole.None)
                        || ((other.LinkRole is InstalledGameLinkRole.None) == (target.LinkRole is InstalledGameLinkRole.None) && bytes > targetBytes);
                    if (better)
                    {
                        target = other;
                        targetBytes = bytes;
                    }
                }
            }
            item.HardLinkTarget = target;
            item.HardLinkSavableBytes = targetBytes;
            item.HardLinkBlock = target is not null && target.LocalVersion != item.LocalVersion ? InstalledGameHardLinkBlock.VersionMismatch : InstalledGameHardLinkBlock.None;
            item.UpdateHardLinkTexts();
        }
    }



    /// <summary>
    /// 两个目录相同，或其中一个位于另一个之中
    /// </summary>
    /// <param name="a">完整路径</param>
    /// <param name="b">完整路径</param>
    /// <returns>相同或嵌套时为 <see langword="true"/></returns>
    private static bool IsSameOrNestedFolder(string a, string b)
    {
        static bool IsUnder(string child, string parent)
        {
            return child.StartsWith(parent, StringComparison.OrdinalIgnoreCase)
                && (child.Length == parent.Length || child[parent.Length] == Path.DirectorySeparatorChar);
        }
        return IsUnder(a, b) || IsUnder(b, a);
    }



    /// <summary>
    /// 标题行的总占用文字：「实际占用 xx GB · 硬链接节省 xx GB」，没有节省时只有前半句
    /// </summary>
    /// <param name="unique">实际占用的字节数</param>
    /// <param name="saved">硬链接节省的字节数</param>
    /// <returns>显示文字</returns>
    private static string GetInstalledGamesSummary(long unique, long saved)
    {
        string text = string.Format(Lang.GameSelector_ActualSize, InstalledGameItem.FormatSize(unique));
        if (saved > 0)
        {
            text += " · " + string.Format(Lang.GameSelector_HardLinkSaved, InstalledGameItem.FormatSize(saved));
        }
        return text;
    }



    /// <summary>
    /// 切换语言后按新语言重新生成已安装列表的文字（游戏名、区服名、标签、大小等）
    /// </summary>
    private void UpdateInstalledGamesTexts()
    {
        try
        {
            // 共用文件的区服引用的是其他行的图标，先全部更新名称再生成文字
            foreach (InstalledGameItem item in InstalledGames)
            {
                item.Icon.UpdateInfo();
            }
            foreach (InstalledGameItem item in InstalledGames)
            {
                item.UpdateTexts();
            }
            if (_installedGamesTotal is (long unique, long saved))
            {
                InstalledGamesSummary = GetInstalledGamesSummary(unique, saved);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Update installed games texts");
        }
    }



    /// <summary>
    /// 点击已安装列表的一行：切换到该区服并收起游戏选择面板
    /// </summary>
    /// <param name="sender">整行按钮</param>
    /// <param name="e">事件参数（未使用）。</param>
    private void Button_InstalledGame_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: InstalledGameItem item })
        {
            SwitchToServer(item.Icon);
            HideFullBackground();
        }
    }



    /// <summary>
    /// 打开区服的安装目录
    /// </summary>
    /// <param name="sender">行尾的文件夹按钮</param>
    /// <param name="e">事件参数（未使用）。</param>
    private async void Button_OpenInstalledGameFolder_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (sender is FrameworkElement { DataContext: InstalledGameItem item } && Directory.Exists(item.InstallPath))
            {
                await Windows.System.Launcher.LaunchFolderPathAsync(item.InstallPath);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Open installed game folder");
        }
    }



    /// <summary>
    /// 当前打开说明的问号按钮，开始后用它关闭说明
    /// </summary>
    private Button? _hardLinkHintButton;



    /// <summary>
    /// 点硬链接列的问号：按钮自带的说明弹层打开，同时检查现在能否开始（游戏是否在运行、是否有下载任务），把原因写在说明里
    /// </summary>
    /// <param name="sender">问号按钮</param>
    /// <param name="e">事件参数（未使用）。</param>
    private async void Button_InstalledGameHardLinkHint_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (sender is not Button { DataContext: InstalledGameItem item } button || item.HardLinkTarget is not InstalledGameItem target)
            {
                return;
            }
            _hardLinkHintButton = button;
            Telemetry.Track("installed_games_hard_link", item.GameBiz, ("action", "open"), ("target", target.GameBiz));
            item.IsHardLinkChecking = true;
            try
            {
                item.HardLinkBlock = await GetHardLinkBlockAsync(item, target, checkLatestVersion: false);
                item.UpdateHardLinkTexts();
            }
            finally
            {
                item.IsHardLinkChecking = false;
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Open hard link hint");
        }
    }



    /// <summary>
    /// 说明里的「开始优化」：再检查一次（含最新版本），通过后以对方目录为硬链接目标修复本区服，切到本区服看进度并收起面板
    /// </summary>
    /// <param name="sender">开始按钮，数据项与问号按钮相同</param>
    /// <param name="e">事件参数（未使用）。</param>
    private async void Button_StartHardLink_Click(object sender, RoutedEventArgs e)
    {
        // 弹层内容的 DataContext 来自所属按钮；取不到时用刚点开说明的问号按钮的数据项
        InstalledGameItem? item = (sender as FrameworkElement)?.DataContext as InstalledGameItem ?? _hardLinkHintButton?.DataContext as InstalledGameItem;
        if (item is null || item.HardLinkTarget is not InstalledGameItem target || item.IsHardLinkChecking)
        {
            return;
        }
        item.IsHardLinkChecking = true;
        try
        {
            InstalledGameHardLinkBlock block = await GetHardLinkBlockAsync(item, target, checkLatestVersion: true);
            item.HardLinkBlock = block;
            item.UpdateHardLinkTexts();
            if (block is not InstalledGameHardLinkBlock.None)
            {
                Telemetry.Track("installed_games_hard_link", item.GameBiz, ("action", "blocked"), ("reason", block), ("target", target.GameBiz));
                return;
            }
            GameId gameId = item.Icon.GameId;
            AudioLanguage audio = await _gamePackageService.GetAudioLanguageAsync(gameId, item.InstallPath);
            GameInstallContext? task = await _gameInstallService.StartHardLinkRepairAsync(gameId, item.InstallPath, audio, target.InstallPath, target.Icon.ServerName);
            if (task is null || task.State is GameInstallState.Stop or GameInstallState.Error)
            {
                _logger.LogWarning("Start hard link repair of {GameBiz} failed, state: {State}", item.GameBiz, task?.State);
                return;
            }
            Telemetry.Track("installed_games_hard_link", item.GameBiz, ("action", "start"), ("target", target.GameBiz), ("bytes", item.HardLinkSavableBytes));
            // 问号立即消失；任务完成后下次统计会显示「硬链接」与共用大小
            item.HardLinkTarget = null;
            item.UpdateHardLinkTexts();
            _hardLinkHintButton?.Flyout?.Hide();
            SwitchToServer(item.Icon);
            HideFullBackground();
            WeakReferenceMessenger.Default.Send(new GameInstallTaskStartedMessage(task));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Start hard link repair of {GameBiz}", item.GameBiz);
        }
        finally
        {
            item.IsHardLinkChecking = false;
        }
    }



    /// <summary>
    /// 现在能否把区服改为与目标区服共用文件
    /// </summary>
    /// <param name="item">要改为共用文件的区服</param>
    /// <param name="target">共用对象</param>
    /// <param name="checkLatestVersion">是否联网确认本区服已是最新版本（只在点开始时查）</param>
    /// <returns>不能开始的原因，可以开始时为 <see cref="InstalledGameHardLinkBlock.None"/></returns>
    private async Task<InstalledGameHardLinkBlock> GetHardLinkBlockAsync(InstalledGameItem item, InstalledGameItem target, bool checkLatestVersion)
    {
        if (item.LocalVersion != target.LocalVersion)
        {
            return InstalledGameHardLinkBlock.VersionMismatch;
        }
        // 游戏运行时反作弊可能不让读它的文件，那样校验不了对方的文件，什么都链接不上；任务进行中的目录内容还在变
        foreach (GameId gameId in new[] { item.Icon.GameId, target.Icon.GameId })
        {
            if (_gameInstallService.GetGameInstallTask(gameId) is { State: not GameInstallState.Stop and not GameInstallState.Finish }
                || await _gameLauncherService.GetGameProcessAsync(gameId) is not null)
            {
                return InstalledGameHardLinkBlock.Busy;
            }
        }
        if (checkLatestVersion)
        {
            // 有新版本时修复按最新版本校验，会顺带下载更新内容，对方旧版本的文件也对不上
            Version? latest;
            try
            {
                (latest, _) = await _gameLauncherService.GetLatestGameVersionAsync(item.Icon.GameId);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Get latest game version of {GameBiz}", item.GameBiz);
                return InstalledGameHardLinkBlock.NetworkFailed;
            }
            if (latest is null)
            {
                return InstalledGameHardLinkBlock.NetworkFailed;
            }
            if (latest > item.LocalVersion)
            {
                return InstalledGameHardLinkBlock.NeedUpdate;
            }
        }
        return InstalledGameHardLinkBlock.None;
    }



    /// <summary>
    /// 点在已安装列表的空白处时不收起游戏选择面板（否则会冒泡到 <see cref="Border_FullBackground_Tapped"/>）
    /// </summary>
    /// <param name="sender">列表外框</param>
    /// <param name="e">事件参数</param>
    private void Border_InstalledGames_Tapped(object sender, Microsoft.UI.Xaml.Input.TappedRoutedEventArgs e)
    {
        e.Handled = true;
    }



    #endregion





    #region Auto Search 自动查找已安装的游戏



    /// <summary>
    /// 自动搜索已安装的游戏，找到的追加到待选游戏，没找到的不会从待选游戏中移除。
    /// 第一轮见 <see cref="GameLauncherService.FindGameInstallPath"/>；
    /// 第二轮以第一轮找到的目录为锚点反查硬链接，见 <see cref="GameLauncherService.FindHardLinkedGameInstallPaths"/>
    /// </summary>
    [RelayCommand]
    public async Task AutoSearchInstalledGamesAsync()
    {
        try
        {
            List<GameInfo> gameInfos = GetCachedGameInfos();
            List<string> selectedBizs = AppConfig.SelectedGameBizs?.Split(',', StringSplitOptions.RemoveEmptyEntries).Distinct().ToList() ?? [];
            List<GameBiz> allBizs = new();
            Dictionary<GameBiz, string> foundPaths = new();
            foreach (GameInfo item in gameInfos)
            {
                GameBiz gameBiz = item.GameBiz;
                if (item.IsBilibiliServer())
                {
                    gameBiz = $"{gameBiz.Game}_bilibili";
                }
                allBizs.Add(gameBiz);
                string? path = GameLauncherService.GetGameInstallPath(gameBiz);
                if (!string.IsNullOrWhiteSpace(path))
                {
                    if (Directory.Exists(path) || AppConfig.GetGameInstallPathRemovable(gameBiz))
                    {
                        foundPaths[gameBiz] = path;
                        continue;
                    }
                }
                path = GameLauncherService.FindGameInstallPath(gameBiz);
                if (path is not null)
                {
                    GameLauncherService.ChangeGameInstallPath(gameBiz, path);
                    foundPaths[gameBiz] = path;
                }
            }
            // 第二轮要遍历游戏文件，放到后台线程；它不读写设置，保存仍回到界面线程
            List<GameBiz> notFoundBizs = allBizs.Where(x => !foundPaths.ContainsKey(x)).ToList();
            var linkedPaths = await Task.Run(() => GameLauncherService.FindHardLinkedGameInstallPaths(notFoundBizs, foundPaths));
            foreach ((GameBiz gameBiz, string path) in linkedPaths)
            {
                GameLauncherService.ChangeGameInstallPath(gameBiz, path);
                foundPaths[gameBiz] = path;
            }
            foreach (GameBiz gameBiz in allBizs)
            {
                if (foundPaths.ContainsKey(gameBiz) && !selectedBizs.Contains(gameBiz))
                {
                    selectedBizs.Add(gameBiz);
                }
            }
            AppConfig.SelectedGameBizs = string.Join(',', selectedBizs);
            InitializeGameSelector();
            if (!IsPinned)
            {
                Pin();
            }
            if (FullBackgroundVisible)
            {
                await UpdateInstalledGamesAsync(force: false);
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine(ex);
        }
    }



    #endregion




    #region Custom Game 自定义游戏


    /// <summary>
    /// 打开「添加自定义游戏」对话框。添加成功后待选游戏与图标栏立即刷新，并切到新游戏。
    /// </summary>
    [RelayCommand]
    private async Task AddCustomGameAsync()
    {
        try
        {
            AddCustomGameDialog dialog = new()
            {
                XamlRoot = this.XamlRoot,
            };
            // 对话框用自己的按钮，关闭时 ShowAsync 总是返回 None，按 Result 判断是否添加成功
            await dialog.ShowAsync();
            if (dialog.Result is not CustomGameInfo added)
            {
                return;
            }
            InitializeGameSelector();
            if (GameBizIcons.FirstOrDefault(x => x.GameBiz == added.GameBiz) is GameBizIcon icon)
            {
                SwitchToServer(icon);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Add custom game");
        }
    }



    /// <summary>
    /// 图标栏的右键菜单：只有自定义游戏有（编辑、删除），官方游戏不弹空菜单。
    /// </summary>
    /// <param name="sender">图标栏里的图标（DataContext 为 <see cref="GameBizIcon"/>）。</param>
    /// <param name="args">右键或菜单键的位置。</param>
    private void CustomGame_ContextRequested(UIElement sender, ContextRequestedEventArgs args)
    {
        try
        {
            if ((sender as FrameworkElement)?.DataContext is not GameBizIcon { IsCustom: true } icon)
            {
                return;
            }
            args.Handled = true;
            MenuFlyoutItem edit = new() { Text = Lang.Common_Edit, Icon = new FontIcon { Glyph = "\uE70F" } };
            edit.Click += async (_, _) => await EditCustomGameAsync(icon);
            MenuFlyoutItem remove = new() { Text = Lang.Common_Delete, Icon = new FontIcon { Glyph = "\uE74D" } };
            remove.Click += async (_, _) => await RemoveCustomGameAsync(icon);
            MenuFlyout flyout = new() { Items = { edit, remove } };
            if (args.TryGetPosition(sender, out Windows.Foundation.Point point))
            {
                flyout.ShowAt(sender, new FlyoutShowOptions { Position = point });
            }
            else
            {
                flyout.ShowAt((FrameworkElement)sender);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Custom game context menu");
        }
    }



    /// <summary>
    /// 编辑自定义游戏的名称、exe、图标与背景。保存后重建图标栏；改的是当前游戏时首页背景跟着刷新。
    /// </summary>
    /// <param name="icon">要编辑的游戏图标。</param>
    private async Task EditCustomGameAsync(GameBizIcon icon)
    {
        try
        {
            if (CustomGameService.Get(icon.GameBiz) is not CustomGameInfo info)
            {
                return;
            }
            AddCustomGameDialog dialog = new(info)
            {
                XamlRoot = this.XamlRoot,
            };
            await dialog.ShowAsync();
            if (dialog.Result is null)
            {
                return;
            }
            // 重建时会对当前游戏重新导航，启动按钮按新的 exe 刷新
            InitializeGameSelector();
            if (icon.GameBiz == CurrentGameBiz)
            {
                WeakReferenceMessenger.Default.Send(new BackgroundChangedMessage());
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Edit custom game");
        }
    }



    /// <summary>
    /// 删除自定义游戏：二次确认后移除记录、图标与待选列表项。只删记录，不动游戏文件。
    /// </summary>
    /// <param name="icon">要删除的游戏图标。</param>
    private async Task RemoveCustomGameAsync(GameBizIcon icon)
    {
        try
        {
            ContentDialogResult result = await new ContentDialog
            {
                XamlRoot = this.XamlRoot,
                Title = Lang.CustomGame_Remove,
                Content = string.Format(Lang.CustomGame_RemoveConfirm, icon.GameName),
                PrimaryButtonText = Lang.Common_Delete,
                CloseButtonText = Lang.Common_Cancel,
                DefaultButton = ContentDialogButton.Close,
            }.ShowAsync();
            if (result is not ContentDialogResult.Primary)
            {
                return;
            }
            bool wasCurrent = icon.GameBiz == CurrentGameBiz;
            CustomGameService.Remove(icon.GameBiz.CustomGameId);
            if (wasCurrent)
            {
                // 删掉的是当前游戏：切到图标栏里剩下的第一个，图标栏空了就切到第一张可选的游戏卡片。
                // 不切的话重建时找不到当前游戏，会一直停在已删除的游戏上
                AppConfig.CurrentGameBiz = GameBizIcons.FirstOrDefault(x => x.GameBiz != icon.GameBiz)?.GameBiz
                    ?? GameBizDisplays?.Where(x => !x.IsReservation).SelectMany(x => x.Servers).FirstOrDefault()?.GameBiz
                    ?? GameBiz.None;
            }
            // 整体重建：图标栏去掉这一项，当前游戏换了的话首页也跟着切过去
            InitializeGameSelector();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Remove custom game");
        }
    }



    #endregion







}


