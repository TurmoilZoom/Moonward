using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml;
using Starward.Features.Overlay;
using Starward.Frameworks;
using Starward.Helpers;
using System;
using Vanara.PInvoke;
using Windows.Graphics;


namespace Starward.Features.ScreenRecord;


/// <summary>
/// 录制中标识：贴着游戏画面顶部中间，显示已录制的时长，提醒用户还在录。
/// 鼠标可以穿过它点到游戏；录制的只有游戏窗口，它不会出现在录像里。
/// </summary>
public sealed partial class RecordingIndicatorWindow : WindowEx
{

    // 比内容宽，时长变长、出现麦克风图标时不用改窗口大小
    private const int WindowWidth = 140;

    private const int WindowHeight = 24;

    private const int TopMargin = 6;

    /// <summary>从游戏画面顶边到标识底边的高度（逻辑像素），同在顶部中间的其他内容要让开这么多。</summary>
    internal const int OccupiedHeight = TopMargin + WindowHeight;

    private readonly ILogger<RecordingIndicatorWindow> _logger = AppConfig.GetLogger<RecordingIndicatorWindow>();

    private RectInt32 _rect;

    private bool _isShown;


    public RecordingIndicatorWindow()
    {
        InitializeComponent();
        SystemBackdrop = new TransparentBackdrop();
        GameOverlayWindowHelper.Initialize(this);
    }


    /// <summary>
    /// 更新时长并跟随游戏窗口；游戏不在前台时隐藏，免得挡住别的软件。录制期间定时调用。
    /// </summary>
    /// <param name="gameWindow">游戏窗口句柄。</param>
    /// <param name="time">已录制的时长。</param>
    /// <param name="microphone">是否正在录制麦克风。</param>
    internal void Update(nint gameWindow, string time, bool microphone)
    {
        try
        {
            if (User32.GetForegroundWindow() != gameWindow || User32.IsIconic(gameWindow) || GetTargetRect(gameWindow) is not RectInt32 rect)
            {
                HideIndicator();
                return;
            }
            TextBlock_Time.Text = time;
            FontIcon_Microphone.Visibility = microphone ? Visibility.Visible : Visibility.Collapsed;
            if (rect != _rect)
            {
                _rect = rect;
                GameOverlayWindowHelper.MoveAndResize(AppWindow, rect);
            }
            if (!_isShown)
            {
                // 不激活：焦点要留在游戏里
                AppWindow.Show(false);
                _isShown = true;
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to update recording indicator.");
        }
    }


    /// <summary>隐藏标识，窗口留着下次复用。</summary>
    internal void HideIndicator()
    {
        if (_isShown)
        {
            AppWindow?.Hide();
            _isShown = false;
        }
    }


    /// <summary>计算标识在屏幕上的位置（物理像素）。</summary>
    /// <returns>取不到游戏画面的位置时为 null。</returns>
    private static RectInt32? GetTargetRect(nint gameWindow)
    {
        if (!GameOverlayWindowHelper.TryGetClientArea(gameWindow, out RectInt32 client, out double scale))
        {
            return null;
        }
        int width = (int)(WindowWidth * scale);
        return new RectInt32(client.X + (client.Width - width) / 2, client.Y + (int)(TopMargin * scale), width, (int)(WindowHeight * scale));
    }


}
