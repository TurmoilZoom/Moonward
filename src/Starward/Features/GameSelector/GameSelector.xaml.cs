using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Starward.Core;
using Starward.Core.HoYoPlay;
using Starward.Features.Background;
using Starward.Features.CustomGame;
using Starward.Features.GameLauncher;
using Starward.Features.HoYoPlay;
using Starward.Features.Setting;
using Starward.Features.ViewHost;
using Starward.Helpers;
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
            if (!target.IsKnown())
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
        await Task.Delay(1000);
        await UpdateGameInfoAsync();
    }



    private void XamlRoot_Changed(XamlRoot sender, XamlRootChangedEventArgs args)
    {
        // 窗口尺寸变化也会触发此事件，图标区的最大宽度需要跟着窗口走
        UpdateGameIconsAreaMaxWidth();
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
                if (GameBiz.TryParse(str, out GameBiz biz))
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

            // 选取当前游戏
            GameBiz lastSelectedGameBiz = AppConfig.CurrentGameBiz;
            if (GameBizIcons.FirstOrDefault(x => x.GameBiz == lastSelectedGameBiz) is GameBizIcon icon)
            {
                CurrentGameBizIcon = icon;
                CurrentGameBizIcon.IsSelected = true;
                CurrentGameBiz = lastSelectedGameBiz;
            }
            else if (lastSelectedGameBiz.IsKnown())
            {
                CurrentGameBizIcon = new GameBizIcon(lastSelectedGameBiz);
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

            if (AppConfig.IsGameBizSelectorPinned)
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
            SwitchToIcon(icon, false);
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
            SwitchToIcon(icon, true);
            HideFullBackground();
        }
    }



    /// <summary>
    /// 切换到指定游戏图标：同步选中态、当前游戏与配置。点到的若是当前游戏则只同步选中态。
    /// </summary>
    /// <param name="icon">目标游戏图标。</param>
    /// <param name="doubleTapped">是否由双击触发（决定是否收起全屏选择层，由调用方处理）。</param>
    private void SwitchToIcon(GameBizIcon icon, bool doubleTapped)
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
        CurrentGameChanged?.Invoke(this, (icon.GameId, doubleTapped));
        AppConfig.CurrentGameBiz = icon.GameBiz;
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
    }


    private void HideFullBackground()
    {
        Border_FullBackground.Opacity = 0;
        Border_FullBackground.IsHitTestVisible = false;
        Border_FullBackground.Visibility = Visibility.Collapsed;
        SetPanelActionsVisible(false);
        CloseReservationView();
        if (!IsPinned)
        {
            GameIconsAreaVisible = false;
        }
    }


    private void Border_FullBackground_Tapped(object sender, Microsoft.UI.Xaml.Input.TappedRoutedEventArgs e)
    {
        _isGameBizDisplayPressed = false;
        var position = e.GetPosition(sender as UIElement);
        if (position.X <= Border_CurrentGameIcon.ActualWidth && position.Y <= Border_CurrentGameIcon.ActualHeight)
        {
            Border_FullBackground.Opacity = 0;
            Border_FullBackground.IsHitTestVisible = false;
            Border_FullBackground.Visibility = Visibility.Collapsed;
            SetPanelActionsVisible(false);
            CloseReservationView();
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
            // 自定义游戏排在最后：它们不在接口列表里，位置也该与官方游戏分开
            GameBizDisplays = [.. list.OrderBy(x => x.IsReservation), .. GetCustomGameDisplays()];
        }
        catch { }
    }



    /// <summary>
    /// 为每个自定义游戏造一张卡片。封面用用户设的背景：图片直接铺，视频用首帧（异步生成）。
    /// </summary>
    /// <returns>自定义游戏卡片列表。</returns>
    private List<GameBizDisplay> GetCustomGameDisplays()
    {
        List<GameBizDisplay> list = new();
        foreach (CustomGameInfo info in CustomGameService.GetAll())
        {
            try
            {
                GameBizIcon icon = new(info.GameBiz);
                // 与 GetCachedBackgroundFile 一致的取法：启用自定义背景且文件还在才算数
                string? coverFile = null;
                if (AppConfig.GetEnableCustomBg(info.GameBiz)
                    && BackgroundService.ResolveBackgroundFile(BackgroundService.GetBgFilePath(AppConfig.GetCustomBg(info.GameBiz))) is string file)
                {
                    coverFile = file;
                }
                // 卡片是图片控件：视频只能用首帧。图片直接给，视频留给异步回填补上
                ImageSource? cover = coverFile is not null && !BackgroundService.FileIsSupportedVideo(coverFile) ? CreateBitmap(coverFile) : null;
                GameBizDisplay display = GameBizDisplay.FromCustomGame(icon, coverFile, cover);
                if (coverFile is not null && cover is null)
                {
                    string video = coverFile;
                    // 控件构造函数里调用时 DispatcherQueue 还是 null，取当前线程的队列兜底
                    Microsoft.UI.Dispatching.DispatcherQueue? dispatcher = DispatcherQueue
                        ?? Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
                    // 首帧取图要读盘 + 解码，放到后台；出图后必须回 UI 线程再赋值
                    // （x:Bind 属性跨线程写会抛 COMException 0x8001010E，而且异常容易从 catch 逃逸）
                    _ = Task.Run(async () =>
                    {
                        string? thumb = await CustomGameService.GetVideoCoverAsync(video);
                        if (thumb is null || dispatcher is null)
                        {
                            return;
                        }
                        dispatcher.TryEnqueue(() => display.LocalCoverSource = CreateBitmap(thumb));
                    });
                }
                list.Add(display);
            }
            catch
            {
                // 单个游戏数据坏掉不影响其他卡片
            }
        }
        return list;
    }



    /// <summary>
    /// 用绝对路径建 <see cref="BitmapImage"/>。不要传 <c>file:///</c>：中文路径转义后 WinUI 解不出来。
    /// </summary>
    /// <param name="file">图片文件完整路径。</param>
    /// <returns>图片源；路径无效时为 <see langword="null"/>。</returns>
    private static ImageSource? CreateBitmap(string file)
    {
        try
        {
            return new BitmapImage(new Uri(file));
        }
        catch
        {
            return null;
        }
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
                if (icon.GameBiz.IsCustom)
                {
                    // 自定义游戏的名称、图标都来自本地数据，切换语言时只需重读一次
                    icon.UpdateInfo();
                }
                else if (icon.GameBiz.IsKnown())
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
    /// 游戏服务器选择区域是否可见
    /// </summary>
    private bool _isGameBizDisplayPressed = false;


    /// <summary>
    /// 鼠标点击游戏服务器选择区域，显示游戏服务器选择菜单
    /// </summary>
    /// <param name="sender"></param>
    /// <param name="e"></param>
    private void Grid_GameBizDisplay_Tapped(object sender, Microsoft.UI.Xaml.Input.TappedRoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: GameBizDisplay { IsReservation: true } display })
        {
            e.Handled = true;
            _isGameBizDisplayPressed = false;
            OpenReservationView(display);
            return;
        }
        // 自定义游戏只有一个「区服」，没有区服菜单：直接切过去
        if (sender is FrameworkElement { DataContext: GameBizDisplay { IsCustom: true } custom } && custom.Servers.FirstOrDefault() is GameBizIcon customIcon)
        {
            e.Handled = true;
            _isGameBizDisplayPressed = false;
            SwitchToIcon(GameBizIcons.FirstOrDefault(x => x.GameBiz == customIcon.GameBiz) ?? customIcon, false);
            HideFullBackground();
            return;
        }
        if (sender is FrameworkElement ele)
        {
            e.Handled = true;
            _isGameBizDisplayPressed = !_isGameBizDisplayPressed;
            FlyoutBase.GetAttachedFlyout(ele)?.ShowAt(ele, new FlyoutShowOptions
            {
                Placement = FlyoutPlacementMode.Bottom,
                ShowMode = FlyoutShowMode.Transient,
            });
        }
    }


    /// <summary>
    /// 鼠标移入到游戏服务器选择区域
    /// </summary>
    /// <param name="sender"></param>
    /// <param name="e"></param>
    private void Grid_GameBizDisplay_PointerEntered(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        if (sender is FrameworkElement ele && _isGameBizDisplayPressed && ele.DataContext is not GameBizDisplay { IsReservation: true })
        {
            FlyoutBase.GetAttachedFlyout(ele)?.ShowAt(ele, new FlyoutShowOptions
            {
                Placement = FlyoutPlacementMode.Bottom,
                ShowMode = FlyoutShowMode.Transient,
            });
        }
    }


    /// <summary>
    /// 指针进入游戏卡片的命中区（卡片加四周半个间距）：切换选中的卡片
    /// </summary>
    /// <param name="sender">卡片外层的命中容器。</param>
    /// <param name="e">事件参数（未使用）。</param>
    private void Border_GameBizDisplayHitArea_PointerEntered(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        if (sender is FrameworkElement hitArea)
        {
            _gameCardSwitchAnimator.Select(hitArea);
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
        GameBiz current = CurrentGameBiz;
        // 自定义游戏的 Game 都是 custom，必须按完整区服值匹配，否则会选中另一个自定义游戏
        if (current.IsCustom)
        {
            _gameCardSwitchAnimator.SelectByData(data => data is GameBizDisplay display && display.GameBiz == current);
            return;
        }
        _gameCardSwitchAnimator.SelectByData(data => data is GameBizDisplay display && !string.IsNullOrEmpty(current.Game) && display.GameInfo?.GameBiz.Game == current.Game);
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
                // 已固定的区服用待选区里的那个实例，选中态才会显示在图标栏上
                GameBizIcon icon = GameBizIcons.FirstOrDefault(x => x.GameId == server.GameId) ?? server;
                if (!SelectIfCurrentGame(icon))
                {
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

                // 关闭弹出的服务器选择菜单
                if (VisualTreeHelper.GetOpenPopupsForXamlRoot(this.XamlRoot).FirstOrDefault() is Popup popup)
                {
                    popup.IsOpen = false;
                }
                HideFullBackground();
                _isGameBizDisplayPressed = false;
            }
        }
        catch { }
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
            ContentDialogResult result = await dialog.ShowAsync();
            if (result is not ContentDialogResult.Primary || dialog.AddedGame is not CustomGameInfo added)
            {
                return;
            }
            InitializeGameSelector();
            if (GameBizIcons.FirstOrDefault(x => x.GameBiz == added.GameBiz) is GameBizIcon icon)
            {
                SwitchToIcon(icon, false);
            }
            if (!IsPinned)
            {
                Pin();
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Add custom game");
        }
    }



    /// <summary>
    /// 右键菜单删除自定义游戏：二次确认后移除记录、图标与待选列表项。只删记录，不动游戏文件。
    /// </summary>
    /// <param name="sender">菜单项，DataContext 为对应的游戏图标。</param>
    /// <param name="e">事件参数（未使用）。</param>
    private async void MenuFlyoutItem_RemoveCustomGame_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (sender is not FrameworkElement { DataContext: GameBizIcon icon } || !icon.IsCustom)
            {
                return;
            }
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
            // 先记下退路：删掉的若是当前游戏，CurrentGameBiz 会指向一个已不存在的区服，
            // InitializeGameSelector 按它重建图标时会造出一个没有数据的空图标
            GameBiz fallback = GameBizIcons.FirstOrDefault(x => x.GameBiz != icon.GameBiz)?.GameBiz ?? GameBiz.None;
            CustomGameService.Remove(icon.GameBiz.CustomGameId);
            if (wasCurrent)
            {
                AppConfig.CurrentGameBiz = fallback;
            }
            // 整体重建（图标栏 + 下方卡片）：只移除图标的话，下方那张自定义游戏卡片会留在列表里
            InitializeGameSelector();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Remove custom game");
        }
    }



    #endregion







}


