using Microsoft.Extensions.Logging;
using Starward.Features.Overlay;
using Starward.Features.ScreenRecord;
using Starward.Frameworks;
using Starward.Helpers;
using System;
using System.Collections.Generic;
using Windows.Foundation;
using Windows.Graphics;

namespace Starward.Features.PerformanceOverlay;

/// <summary>
/// 性能监控面板：贴在游戏画面边缘，显示显卡、处理器和内存的实时状态。
/// 鼠标可以穿过它点到游戏；截图和录像抓的只有游戏窗口，它不会出现在里面。
/// </summary>
public sealed partial class PerformanceOverlayWindow : WindowEx
{

    /// <summary>画面太小、面板放不下时，至少与边缘留出的距离（逻辑像素）。</summary>
    private const int EdgeMargin = 8;

    private readonly ILogger<PerformanceOverlayWindow> _logger = AppConfig.GetLogger<PerformanceOverlayWindow>();

    /// <summary>上一次显示的采样结果，用来判断有没有新的采样。</summary>
    private PerformanceSnapshot? _snapshot;

    private RectInt32 _rect;

    private bool _isShown;

    /// <summary>现在紧贴在游戏窗口上面，没有置顶。</summary>
    private bool _isPlacedAboveGame;


    public PerformanceOverlayWindow()
    {
        InitializeComponent();
        SystemBackdrop = new TransparentBackdrop();
        GameOverlayWindowHelper.Initialize(this);
    }


    /// <summary>
    /// 更新数值并跟随游戏窗口，没有可显示的项目时隐藏。
    /// </summary>
    /// <param name="snapshot">采样结果。</param>
    /// <param name="client">游戏画面在屏幕上的位置，物理像素。</param>
    /// <param name="scale">所在屏幕的缩放比例。</param>
    /// <param name="backgroundGame">游戏不在前台时是它的窗口，面板紧贴在它上面；为 0 时面板置顶。</param>
    internal void Update(PerformanceSnapshot snapshot, RectInt32 client, double scale, nint backgroundGame)
    {
        try
        {
            List<PerformanceOverlayEntry> entries = PerformanceOverlayText.GetEntries(snapshot, AppConfig.PerformanceOverlayItems);
            if (entries.Count == 0)
            {
                HideOverlay();
                return;
            }
            if (snapshot != _snapshot)
            {
                _snapshot = snapshot;
                Panel_Content.AddHistory(entries);
            }
            PerformanceOverlayStyle? editing = PerformanceOverlayService.EditingStyle;
            Size size = Panel_Content.Update(entries, editing ?? PerformanceOverlayStyleStore.Current.Style, AppConfig.PerformanceOverlayFontSize, editing?.BackgroundOpacity ?? AppConfig.PerformanceOverlayOpacity, client.Width / scale - EdgeMargin * 2, client.Height / scale - EdgeMargin * 2);

            int width = (int)Math.Ceiling(size.Width * scale);
            int height = (int)Math.Ceiling(size.Height * scale);
            int reserved = ScreenRecordService.IsRecording && AppConfig.ScreenRecordShowIndicator ? RecordingIndicatorWindow.OccupiedHeight : 0;
            (int x, int y) = PerformanceOverlayPlacement.GetOffset(client.Width, client.Height, width, height, (int)(AppConfig.PerformanceOverlayMarginX * scale), (int)(AppConfig.PerformanceOverlayMarginY * scale), AppConfig.PerformanceOverlayPosition, (int)(reserved * scale));
            var rect = new RectInt32(client.X + x, client.Y + y, width, height);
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
            // 显示窗口时系统会把它提到最前，所以放在后面
            UpdateZOrder(backgroundGame);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to update performance overlay.");
        }
    }


    /// <summary>窗口的前后次序随时会变，游戏不在前台时每次都要检查。</summary>
    private void UpdateZOrder(nint backgroundGame)
    {
        if (backgroundGame != 0)
        {
            GameOverlayWindowHelper.PlaceAbove(WindowHandle, backgroundGame);
            _isPlacedAboveGame = true;
        }
        else if (_isPlacedAboveGame)
        {
            GameOverlayWindowHelper.PlaceTopmost(WindowHandle);
            _isPlacedAboveGame = false;
        }
    }


    /// <summary>隐藏面板，窗口留着下次复用。</summary>
    internal void HideOverlay()
    {
        if (_isShown)
        {
            AppWindow?.Hide();
            _isShown = false;
            Panel_Content.ClearHistory();
        }
    }

}
