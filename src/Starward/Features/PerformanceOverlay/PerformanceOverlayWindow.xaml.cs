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

    /// <summary>更新失败后隔多久才再写一次日志（毫秒）。每秒更新好几次，一直失败时会把日志写满。</summary>
    private const int FailureLogInterval = 60_000;

    private readonly ILogger<PerformanceOverlayWindow> _logger = AppConfig.GetLogger<PerformanceOverlayWindow>();

    /// <summary>上一次显示的采样结果，用来判断有没有新的采样。</summary>
    private PerformanceSnapshot? _snapshot;

    private RectInt32 _rect;

    /// <summary>算出 <see cref="_rect"/> 时的缩放比例。</summary>
    private double _scale;

    private bool _isShown;

    /// <summary>现在紧贴在游戏窗口上面，没有置顶。</summary>
    private bool _isPlacedAboveGame;

    private long _nextFailureLogTime;

    /// <summary>上一次写日志之后失败了多少次。</summary>
    private int _failureCount;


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
    /// <param name="backgroundGame">游戏不在前台时是它的窗口，有别的窗口挡住面板时，面板紧贴在它上面，不盖住那个窗口；为 0 时面板置顶。</param>
    internal void Update(PerformanceSnapshot snapshot, RectInt32 client, double scale, nint backgroundGame)
    {
        try
        {
            List<PerformanceOverlayEntry> entries = PerformanceOverlayText.GetEntries(snapshot, AppConfig.PerformanceOverlayItems, PerformanceOverlayOrder.Parse(AppConfig.PerformanceOverlayItemOrder));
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
            RectInt32 rect = GetRect(client, scale, width, height);
            if (!UpdateZOrder(backgroundGame, rect))
            {
                HideOverlay();
                return;
            }
            _scale = scale;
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
                // 显示窗口时系统会把它提到最前，要重新放一次
                UpdateZOrder(backgroundGame, rect);
            }
        }
        catch (Exception ex)
        {
            _failureCount++;
            if (Environment.TickCount64 >= _nextFailureLogTime)
            {
                _logger.LogWarning(ex, "Failed to update performance overlay ({count} times).", _failureCount);
                _failureCount = 0;
                _nextFailureLogTime = Environment.TickCount64 + FailureLogInterval;
            }
        }
    }


    /// <summary>
    /// 只跟着移动位置，不更新内容和大小，不会引起重新布局，可以在窗口移动的消息处理里调用。
    /// </summary>
    /// <param name="client">游戏画面在屏幕上的位置，物理像素。</param>
    /// <param name="scale">所在屏幕的缩放比例。</param>
    /// <returns>缩放变了、大小也要变时不移动，返回 false，需要 <see cref="Update"/>。</returns>
    internal bool TryFollow(RectInt32 client, double scale)
    {
        if (!_isShown)
        {
            return true;
        }
        RectInt32 rect = GetRect(client, scale, _rect.Width, _rect.Height);
        if (scale != _scale || !GameOverlayWindowHelper.TryMove(WindowHandle, rect))
        {
            return false;
        }
        _rect = rect;
        return true;
    }


    /// <summary>按设置的位置和边距，算出面板在屏幕上的位置，物理像素。</summary>
    private static RectInt32 GetRect(RectInt32 client, double scale, int width, int height)
    {
        int reserved = ScreenRecordService.IsRecording && AppConfig.ScreenRecordShowIndicator ? RecordingIndicatorWindow.OccupiedHeight : 0;
        (int x, int y) = PerformanceOverlayPlacement.GetOffset(client.Width, client.Height, width, height, (int)(AppConfig.PerformanceOverlayMarginX * scale), (int)(AppConfig.PerformanceOverlayMarginY * scale), AppConfig.PerformanceOverlayPosition, (int)(reserved * scale));
        return new RectInt32(client.X + x, client.Y + y, width, height);
    }


    /// <summary>
    /// 只调整前后次序，不更新内容和大小，不会引起重新布局，可以在前台窗口变化的回调里调用。
    /// </summary>
    /// <param name="backgroundGame">同 <see cref="Update"/>。</param>
    internal void UpdateZOrder(nint backgroundGame)
    {
        if (_isShown)
        {
            // 应该隐藏时不在这里处理，等下一次 Update
            UpdateZOrder(backgroundGame, _rect);
        }
    }


    /// <summary>窗口的前后次序随时会变，游戏不在前台时每次都要检查。</summary>
    /// <returns>会挡住别的窗口、应该隐藏时为 false。</returns>
    private bool UpdateZOrder(nint backgroundGame, RectInt32 rect)
    {
        // 没有窗口挡住面板时（如在另一块屏幕上操作）一直置顶：不置顶的话，切回游戏时系统把游戏提到最前，
        // 会先盖住面板，等重新置顶才露出来，看起来闪一下
        if (backgroundGame != 0 && GameOverlayWindowHelper.IsCovered(backgroundGame, rect))
        {
            _isPlacedAboveGame = true;
            return GameOverlayWindowHelper.PlaceAbove(WindowHandle, backgroundGame, rect);
        }
        if (_isPlacedAboveGame)
        {
            GameOverlayWindowHelper.PlaceTopmost(WindowHandle);
            _isPlacedAboveGame = false;
        }
        return true;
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
