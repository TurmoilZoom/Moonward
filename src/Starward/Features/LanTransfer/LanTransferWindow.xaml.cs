using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Starward.Core.HoYoPlay;
using Starward.Features.Notification;
using Starward.Features.Overlay;
using Starward.Frameworks;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Vanara.PInvoke;
using Windows.ApplicationModel.DataTransfer;

namespace Starward.Features.LanTransfer;

/// <summary>
/// 局域网传输：在局域网内的电脑之间直接传输文件和文件夹（从工具箱打开），或游戏（从「游戏下载」和安装游戏页面打开）。
/// </summary>
[INotifyPropertyChanged]
public sealed partial class LanTransferWindow : WindowEx
{

    private const int MinWindowWidth = 640, MinWindowHeight = 480;

    /// <summary>每种用途的端口和界面状态都只有一份，不重复打开。</summary>
    private static readonly Dictionary<LanTransferChannel, LanTransferWindow> _windows = [];

    /// <summary>防止睡眠的状态属于整个界面线程，由所有窗口共用。</summary>
    private static bool _isAwake;

    private readonly LanTransferChannel _channel;

    private readonly ILogger<LanTransferWindow> _logger = AppConfig.GetLogger<LanTransferWindow>();

    private readonly DispatcherQueueTimer _awakeTimer;

    private double _minimumSizeScale;

    private bool _isConfirmingClose;


    private LanTransferWindow(LanTransferChannel channel)
    {
        _channel = channel;
        this.InitializeComponent();
        SendView.Channel = channel;
        ReceiveView.Channel = channel;
        SendView.NotificationRequested += x => ShowNotification(x, false);
        ReceiveView.NotificationRequested += x => ShowNotification(x, true);
        AppWindow.TitleBar.ExtendsContentIntoTitleBar = true;
        RootGrid.RequestedTheme = ShouldAppsUseDarkMode() ? ElementTheme.Dark : ElementTheme.Light;
        SystemBackdrop = new MicaBackdrop();
        AdaptTitleBarButtonColorToActuallTheme();
        SetIcon();
        UpdateMinimumSize();
        CenterInScreen(900, 720);
        _awakeTimer = DispatcherQueue.CreateTimer();
        _awakeTimer.Interval = TimeSpan.FromSeconds(2);
        _awakeTimer.Tick += (_, _) => UpdateAwake();
        _awakeTimer.Start();
        AppWindow.Closing += AppWindow_Closing;
        Closed += LanTransferWindow_Closed;
    }


    /// <summary>
    /// 打开传输文件和文件夹的窗口，已经打开时切到前面。
    /// </summary>
    public static void OpenFiles() => Show(LanTransferChannel.Files);


    /// <summary>
    /// 打开发送已安装游戏的窗口，已经打开时切到前面。
    /// </summary>
    public static void OpenSendGames() => Show(LanTransferChannel.Games).ModeIndex = 0;


    /// <summary>
    /// 打开接收游戏的窗口，已经打开时切到前面。
    /// </summary>
    /// <param name="gameId">要接收的游戏，不限时为 <see langword="null"/>。</param>
    /// <param name="path">用户已经选好的安装位置，没有时为 <see langword="null"/>。</param>
    public static void OpenReceiveGames(GameId? gameId = null, string? path = null)
    {
        LanTransferWindow window = Show(LanTransferChannel.Games);
        window.ModeIndex = 1;
        if (gameId is not null)
        {
            window.ReceiveView.SetTargetGame(gameId, path);
        }
    }


    /// <summary>
    /// 打开窗口的某一页，用于点击系统通知。
    /// </summary>
    /// <param name="isGame">传输游戏的窗口，否则为传输文件的窗口。</param>
    /// <param name="isReceive">接收页，否则为发送页。</param>
    internal static void Open(bool isGame, bool isReceive) => Show(isGame ? LanTransferChannel.Games : LanTransferChannel.Files).ModeIndex = isReceive ? 1 : 0;


    private static LanTransferWindow Show(LanTransferChannel channel)
    {
        if (!_windows.TryGetValue(channel, out LanTransferWindow? window))
        {
            window = new LanTransferWindow(channel);
            _windows.Add(channel, window);
        }
        window.BringToFront();
        return window;
    }


    private void BringToFront()
    {
        if (AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized } presenter)
        {
            presenter.Restore();
        }
        Activate();
    }


    /// <summary>
    /// 退出软件之前调用。正在传输时把传输窗口切到前面，询问是否中断。
    /// </summary>
    /// <returns>没有在传输，或用户同意中断。</returns>
    public static async Task<bool> ConfirmExitAsync()
    {
        foreach (LanTransferWindow window in _windows.Values.ToList())
        {
            window.SendView.RefreshState();
            if (!window.IsTransferring)
            {
                continue;
            }
            window.BringToFront();
            try
            {
                if (window._isConfirmingClose || !await window.ConfirmCloseAsync(Lang.LanTransfer_ExitConfirmContent, Lang.Common_Exit))
                {
                    return false;
                }
            }
            catch (Exception ex)
            {
                // 窗口里已经开着别的对话框时不能再弹一个，等用户先回答那一个
                window._logger.LogWarning(ex, "Confirm exit while transferring");
                return false;
            }
        }
        return true;
    }


    /// <summary>
    /// 更新、修复、卸载游戏，或把游戏接收到这些目录之前调用。正在发送给其他电脑时，先询问是否中断；
    /// 用户同意后立即停止发送，对方会得知原因。须在界面线程调用。
    /// </summary>
    /// <param name="installPaths">要改动的游戏目录。</param>
    /// <returns>释放之前都不会发送这些游戏，要持有到任务开始；用户不想中断发送时为 <see langword="null"/>。</returns>
    public static async Task<IDisposable?> BeginGameChangeAsync(params IReadOnlyCollection<string> installPaths)
    {
        if (_windows.GetValueOrDefault(LanTransferChannel.Games) is LanTransferWindow window && window.SendView.GetReceivers(installPaths) is { Count: > 0 } receivers)
        {
            HWND previousWindow = User32.GetForegroundWindow();
            window.BringToFront();
            try
            {
                if (window._isConfirmingClose)
                {
                    return null;
                }
                bool confirmed = await window.ConfirmStopSendingAsync(receivers);
                // 回到用户刚才操作的窗口
                User32.SetForegroundWindow(previousWindow);
                if (!confirmed)
                {
                    return null;
                }
            }
            catch (Exception ex)
            {
                // 窗口里已经开着别的对话框时不能再弹一个，等用户先回答那一个
                window._logger.LogWarning(ex, "Confirm stop sending games");
                return null;
            }
        }
        return new GameChange(installPaths);
    }


    /// <summary>
    /// 释放之前不发送这些目录里的游戏。
    /// </summary>
    private sealed class GameChange : IDisposable
    {

        private readonly IReadOnlyCollection<string> _installPaths;

        private bool _disposed;


        public GameChange(IReadOnlyCollection<string> installPaths)
        {
            _installPaths = installPaths;
            LanTransferGame.BeginChange(installPaths);
            _windows.GetValueOrDefault(LanTransferChannel.Games)?.SendView.UpdateBlockedGames();
        }


        public void Dispose()
        {
            if (!_disposed)
            {
                _disposed = true;
                LanTransferGame.EndChange(_installPaths);
                _windows.GetValueOrDefault(LanTransferChannel.Games)?.SendView.UpdateBlockedGames();
            }
        }

    }


    /// <summary>
    /// 询问是否中断发送。
    /// </summary>
    /// <param name="receivers">哪些游戏正在发送给哪些设备，每个游戏一行。</param>
    /// <returns>用户同意中断；取消或直接关掉窗口时为 <see langword="false"/>。</returns>
    private async Task<bool> ConfirmStopSendingAsync(List<string> receivers)
    {
        var dialog = new ContentDialog
        {
            Title = Lang.LanTransfer_StopSendingTitle,
            Content = new TextBlock { Text = $"{string.Join('\n', receivers)}\n\n{Lang.LanTransfer_StopSendingContent}", TextWrapping = TextWrapping.Wrap },
            PrimaryButtonText = Lang.LanTransfer_StopSendingAndContinue,
            CloseButtonText = Lang.Common_Cancel,
            DefaultButton = ContentDialogButton.Close,
            RequestedTheme = RootGrid.ActualTheme,
            XamlRoot = RootGrid.XamlRoot,
        };
        // 窗口关闭后对话框不会返回结果，不处理的话主窗口的操作会一直等下去
        var closed = new TaskCompletionSource();
        void OnClosed(object sender, WindowEventArgs args) => closed.TrySetResult();
        Closed += OnClosed;
        try
        {
            Task<ContentDialogResult> result = dialog.ShowAsync().AsTask();
            return await Task.WhenAny(result, closed.Task) == result && await result is ContentDialogResult.Primary;
        }
        finally
        {
            Closed -= OnClosed;
        }
    }


    public string TitleText => _channel == LanTransferChannel.Games ? Lang.LanTransfer_GameTitle : Lang.LanTransfer_Title;


    /// <summary>发送页为 0，接收页为 1。</summary>
    public int ModeIndex
    {
        get;
        set
        {
            // 控件初始化时可能短暂变成 -1
            if (value >= 0 && SetProperty(ref field, value))
            {
                OnPropertyChanged(nameof(IsSendMode));
                OnPropertyChanged(nameof(IsReceiveMode));
                if (IsReceiveMode)
                {
                    ReceiveView.OnShown();
                }
            }
        }
    }

    public bool IsSendMode => ModeIndex == 0;

    public bool IsReceiveMode => ModeIndex == 1;

    private bool IsTransferring => SendView.IsTransferring || ReceiveView.IsReceiving;


    #region Window


    private void RootGrid_Loaded(object sender, RoutedEventArgs e)
    {
        RootGrid.XamlRoot.Changed += (_, _) => UpdateMinimumSize();
    }


    /// <summary>最小尺寸按物理像素计，窗口移到缩放不同的显示器后要重新换算。</summary>
    private void UpdateMinimumSize()
    {
        double scale = UIScale;
        if (scale != _minimumSizeScale && AppWindow.Presenter is OverlappedPresenter presenter)
        {
            _minimumSizeScale = scale;
            presenter.PreferredMinimumWidth = (int)Math.Ceiling(MinWindowWidth * scale);
            presenter.PreferredMinimumHeight = (int)Math.Ceiling(MinWindowHeight * scale);
        }
    }


    /// <summary>
    /// 传输期间不让系统自动睡眠，屏幕仍可以关闭。
    /// </summary>
    private static void UpdateAwake()
    {
        bool awake = _windows.Values.Any(x => x.IsTransferring);
        if (_isAwake != awake)
        {
            _isAwake = awake;
            Kernel32.EXECUTION_STATE state = Kernel32.EXECUTION_STATE.ES_CONTINUOUS;
            Kernel32.SetThreadExecutionState(awake ? state | Kernel32.EXECUTION_STATE.ES_SYSTEM_REQUIRED : state);
        }
    }


    private async void AppWindow_Closing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        // 发送页每秒才更新一次，不先刷新的话，刚传完就关闭会误以为还在传输
        SendView.RefreshState();
        if (!IsTransferring)
        {
            return;
        }
        args.Cancel = true;
        try
        {
            if (!_isConfirmingClose && await ConfirmCloseAsync(Lang.LanTransfer_CloseConfirmContent, Lang.Common_Close))
            {
                // 不会再触发 AppWindow.Closing
                Close();
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Confirm closing LAN transfer window");
        }
    }


    private async Task<bool> ConfirmCloseAsync(string content, string confirmText)
    {
        _isConfirmingClose = true;
        try
        {
            var dialog = new ContentDialog
            {
                Title = Lang.LanTransfer_CloseConfirmTitle,
                Content = new TextBlock { Text = content, TextWrapping = TextWrapping.Wrap },
                PrimaryButtonText = confirmText,
                CloseButtonText = Lang.Common_Cancel,
                DefaultButton = ContentDialogButton.Close,
                RequestedTheme = RootGrid.ActualTheme,
                XamlRoot = RootGrid.XamlRoot,
            };
            return await dialog.ShowAsync() is ContentDialogResult.Primary;
        }
        finally
        {
            _isConfirmingClose = false;
        }
    }


    private void LanTransferWindow_Closed(object sender, WindowEventArgs args)
    {
        _windows.Remove(_channel);
        _awakeTimer.Stop();
        SendView.Close();
        ReceiveView.Close();
        UpdateAwake();
    }


    #endregion



    /// <summary>
    /// 传完或中断时发出系统通知，点击后回到这个窗口。用户正在看这个窗口时不用通知。
    /// </summary>
    private void ShowNotification(SystemNotification notification, bool isReceive)
    {
        if (User32.GetForegroundWindow() == WindowHandle)
        {
            return;
        }
        bool isGame = _channel == LanTransferChannel.Games;
        notification.LaunchUri = NotificationActivation.BuildTransferUri(isGame, isReceive);
        notification.Group = isGame ? "lan_transfer_game" : "lan_transfer_file";
        // 与其他系统通知共用「游戏运行时不弹出」
        notification.SuppressPopup = AppConfig.DailyNoteNotifySilentWhenGameRunning && RunningGameService.GetRunningGameCount() > 0;
        SystemNotificationService.Show(notification);
    }



    /// <summary>可以把文件拖进来添加，只发送游戏时不行。</summary>
    private bool CanDrop => IsSendMode && _channel == LanTransferChannel.Files;


    private void RootGrid_DragOver(object sender, DragEventArgs e)
    {
        if (CanDrop && e.DataView.Contains(StandardDataFormats.StorageItems))
        {
            e.AcceptedOperation = DataPackageOperation.Copy;
        }
    }


    private async void RootGrid_Drop(object sender, DragEventArgs e)
    {
        try
        {
            if (CanDrop)
            {
                var items = await e.DataView.GetStorageItemsAsync();
                await SendView.AddPathsAsync(items.Select(x => x.Path));
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Drop files to transfer");
        }
    }


    private void ReceiveView_MessageRequested(string message, bool isError)
    {
        if (isError)
        {
            Toast.Error((string?)null, message);
        }
        else
        {
            Toast.Success(null, message);
        }
    }


}
