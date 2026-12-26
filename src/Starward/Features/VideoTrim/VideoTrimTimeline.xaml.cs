using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using System;
using System.Collections.Generic;
using System.Linq;
using Windows.System;
using Windows.UI.Core;
using DispatcherQueuePriority = Microsoft.UI.Dispatching.DispatcherQueuePriority;

namespace Starward.Features.VideoTrim;

/// <summary>
/// 剪辑时间轴：缩略图上叠加开头、结尾两个手柄和播放位置。
/// <para/>
/// 开头只能停在关键帧上，拖动时直接跳到最近的一个，看到的就是实际截取的起点。
/// 方向键移动上一次拖过的手柄，没拖过时移动播放位置。
/// </summary>
public sealed partial class VideoTrimTimeline : UserControl
{

    /// <summary>手柄的宽度，与 XAML 里缩略图的左右边距一致。</summary>
    private const double HandleWidth = 16;

    /// <summary>手柄朝内多出来的可点范围。</summary>
    private const double HandleHitPadding = 6;

    public const int ThumbnailCount = 12;

    private static readonly TimeSpan KeyStep = TimeSpan.FromSeconds(1);


    private enum DragTarget { None, Start, End, Position }

    /// <summary>正在拖动的部分。</summary>
    private DragTarget _dragging;

    /// <summary>方向键移动的部分。</summary>
    private DragTarget _active;

    /// <summary>按下时指针与手柄的距离，拖动时保持不变，手柄不会突然跳到指针下面。</summary>
    private double _dragOffset;

    private bool _updateQueued;

    private IReadOnlyList<TimeSpan> _keyFrames = [];

    private TimeSpan _duration, _frameDuration;


    /// <summary>拖动或按键改变了开头。</summary>
    public event EventHandler? StartChanged;

    /// <summary>拖动或按键改变了结尾。</summary>
    public event EventHandler? EndChanged;

    /// <summary>拖动或按键改变了播放位置。</summary>
    public event EventHandler? PositionChanged;


    /// <summary>保留部分的起点，总是某个关键帧。</summary>
    public TimeSpan Start { get; private set; }

    /// <summary>保留部分的终点。</summary>
    public TimeSpan End { get; private set; }

    /// <summary>播放位置。由外部赋值时不触发 <see cref="PositionChanged"/>。</summary>
    public TimeSpan Position
    {
        get; set
        {
            field = value;
            UpdateVisual();
        }
    }


    public VideoTrimTimeline()
    {
        this.InitializeComponent();
        for (int i = 0; i < ThumbnailCount; i++)
        {
            Grid_Thumbnails.ColumnDefinitions.Add(new ColumnDefinition());
            var image = new Image { Stretch = Stretch.UniformToFill, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            // 图片比格子大时会盖住旁边的格子，用面板的裁剪挡住
            var cell = new Grid { CornerRadius = new CornerRadius(0.01) };
            cell.Children.Add(image);
            Grid.SetColumn(cell, i);
            Grid_Thumbnails.Children.Add(cell);
        }
    }


    /// <summary>换成另一个视频，保留范围重置为整段。</summary>
    /// <param name="duration">时长。</param>
    /// <param name="keyFrames">可以作为开头的时间，从早到晚。</param>
    /// <param name="frameDuration">一帧的时长。</param>
    public void SetVideo(TimeSpan duration, IReadOnlyList<TimeSpan> keyFrames, TimeSpan frameDuration)
    {
        _duration = duration;
        _keyFrames = keyFrames;
        _frameDuration = frameDuration;
        _dragging = _active = DragTarget.None;
        Start = keyFrames[0];
        End = duration;
        SetThumbnails([]);
        Position = Start;
    }


    /// <summary>没有视频，只显示空的底色。</summary>
    public void Clear()
    {
        _duration = _frameDuration = TimeSpan.Zero;
        _keyFrames = [];
        _dragging = _active = DragTarget.None;
        Start = End = TimeSpan.Zero;
        SetThumbnails([]);
        Position = TimeSpan.Zero;
    }


    /// <summary>显示缩略图，从左到右平均排列；个数不够的留空。</summary>
    public void SetThumbnails(IReadOnlyList<ImageSource> images)
    {
        for (int i = 0; i < ThumbnailCount; i++)
        {
            ((Image)((Grid)Grid_Thumbnails.Children[i]).Children[0]).Source = i < images.Count ? images[i] : null;
        }
    }


    /// <summary>把开头移到不晚于指定时间的关键帧，免得截掉想留的画面。</summary>
    public void SetStart(TimeSpan time)
    {
        MoveStart(_keyFrames.LastOrDefault(x => x <= time + TimeSpan.FromMilliseconds(1), _keyFrames[0]));
        _active = DragTarget.Start;
        UpdateVisual();
    }


    /// <summary>把结尾移到指定时间，当时的画面也保留。</summary>
    public void SetEnd(TimeSpan time)
    {
        MoveEnd(time + _frameDuration);
        _active = DragTarget.End;
        UpdateVisual();
    }


    #region Move


    private void MoveStart(TimeSpan time)
    {
        // 至少保留一帧
        TimeSpan start = _keyFrames.Where(x => x < End).DefaultIfEmpty(_keyFrames[0]).MinBy(x => (x - time).Duration());
        if (start != Start)
        {
            Start = start;
            UpdateVisual();
            StartChanged?.Invoke(this, EventArgs.Empty);
        }
    }


    private void MoveEnd(TimeSpan time)
    {
        TimeSpan end = Clamp(time, Start + _frameDuration, _duration);
        if (end != End)
        {
            End = end;
            UpdateVisual();
            EndChanged?.Invoke(this, EventArgs.Empty);
        }
    }


    private void MovePosition(TimeSpan time)
    {
        Position = Clamp(time, TimeSpan.Zero, _duration);
        PositionChanged?.Invoke(this, EventArgs.Empty);
    }


    private static TimeSpan Clamp(TimeSpan value, TimeSpan min, TimeSpan max)
    {
        return value > max ? max : value < min ? min : value;
    }


    private void Move(DragTarget target, TimeSpan time)
    {
        switch (target)
        {
            case DragTarget.Start:
                MoveStart(time);
                break;
            case DragTarget.End:
                MoveEnd(time);
                break;
            case DragTarget.Position:
                MovePosition(time);
                break;
        }
    }


    /// <summary>方向键：开头移到相邻的关键帧，结尾移动一帧（按住 Shift 移动一秒），播放位置移动一秒（按住 Shift 移动一帧）。</summary>
    private void UserControl_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        int direction = e.Key switch
        {
            VirtualKey.Left => -1,
            VirtualKey.Right => 1,
            _ => 0,
        };
        if (direction == 0 || _keyFrames.Count == 0 || _dragging != DragTarget.None)
        {
            return;
        }
        e.Handled = true;
        bool shift = InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Shift).HasFlag(CoreVirtualKeyStates.Down);
        switch (_active)
        {
            case DragTarget.Start:
                MoveStart(direction > 0 ? _keyFrames.FirstOrDefault(x => x > Start, Start) : _keyFrames.LastOrDefault(x => x < Start, Start));
                break;
            case DragTarget.End:
                MoveEnd(End + (shift ? KeyStep : _frameDuration) * direction);
                break;
            default:
                MovePosition(Position + (shift ? _frameDuration : KeyStep) * direction);
                break;
        }
    }


    #endregion


    #region Pointer


    private double TrackWidth => Grid_Track.ActualWidth;

    /// <summary>时间在控件里的横坐标。</summary>
    private double ToX(TimeSpan time) => _duration > TimeSpan.Zero ? HandleWidth + Math.Clamp(time / _duration, 0, 1) * TrackWidth : HandleWidth;

    private TimeSpan ToTime(double x) => TrackWidth > 0 ? _duration * ((x - HandleWidth) / TrackWidth) : TimeSpan.Zero;


    /// <summary>某个横坐标落在哪一部分上。两个手柄挨在一起时取近的那个。</summary>
    private DragTarget HitTest(double x)
    {
        double start = ToX(Start), end = ToX(End);
        bool onStart = x >= start - HandleWidth && x <= start + HandleHitPadding;
        bool onEnd = x >= end - HandleHitPadding && x <= end + HandleWidth;
        if (onStart && onEnd)
        {
            return x < (start + end) / 2 ? DragTarget.Start : DragTarget.End;
        }
        return onStart ? DragTarget.Start : onEnd ? DragTarget.End : DragTarget.Position;
    }


    private void Grid_Root_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        PointerPoint point = e.GetCurrentPoint(Grid_Root);
        if (_keyFrames.Count == 0 || !point.Properties.IsLeftButtonPressed || !Grid_Root.CapturePointer(e.Pointer))
        {
            return;
        }
        e.Handled = true;
        Focus(FocusState.Pointer);
        double x = point.Position.X;
        _dragging = _active = HitTest(x);
        _dragOffset = _dragging switch
        {
            DragTarget.Start => ToX(Start) - x,
            DragTarget.End => ToX(End) - x,
            _ => 0,
        };
        if (_dragging is DragTarget.Position)
        {
            MovePosition(ToTime(x));
        }
        UpdateVisual();
    }


    private void Grid_Root_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        double x = e.GetCurrentPoint(Grid_Root).Position.X;
        if (_dragging is DragTarget.None)
        {
            SetCursor(_keyFrames.Count > 0 && HitTest(x) is DragTarget.Start or DragTarget.End);
            return;
        }
        e.Handled = true;
        Move(_dragging, ToTime(x + _dragOffset));
    }


    private void Grid_Root_PointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (_dragging is not DragTarget.None)
        {
            _dragging = DragTarget.None;
            Grid_Root.ReleasePointerCapture(e.Pointer);
        }
    }


    private void Grid_Root_PointerExited(object sender, PointerRoutedEventArgs e)
    {
        if (_dragging is DragTarget.None)
        {
            SetCursor(false);
        }
    }


    private bool _isResizeCursor;


    private void SetCursor(bool resize)
    {
        if (_isResizeCursor != resize)
        {
            _isResizeCursor = resize;
            ProtectedCursor = InputSystemCursor.Create(resize ? InputSystemCursorShape.SizeWestEast : InputSystemCursorShape.Arrow);
        }
    }


    #endregion


    #region Visual


    private void Grid_Root_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        // 不在布局回调里同步改尺寸，推到本轮布局之后
        if (!_updateQueued)
        {
            _updateQueued = true;
            DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
            {
                _updateQueued = false;
                UpdateVisual();
            });
        }
    }


    private void UpdateVisual()
    {
        if (TrackWidth <= 0)
        {
            return;
        }
        Visibility visibility = _keyFrames.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        Border_StartHandle.Visibility = Border_EndHandle.Visibility = Border_Selection.Visibility = Border_Position.Visibility = visibility;
        double start = ToX(Start), end = _keyFrames.Count > 0 ? ToX(End) : HandleWidth + TrackWidth;
        TranslateTransform_Start.X = start - HandleWidth;
        TranslateTransform_End.X = end;
        TranslateTransform_Selection.X = start;
        Border_Selection.Width = Math.Max(0, end - start);
        Rectangle_Before.Width = Math.Max(0, start - HandleWidth);
        Rectangle_After.Width = Math.Max(0, HandleWidth + TrackWidth - end);
        TranslateTransform_Position.X = Math.Clamp(ToX(Position) - Border_Position.Width / 2, HandleWidth, HandleWidth + TrackWidth - Border_Position.Width);
        // 方向键会移动的手柄，中间的竖线加长
        Rectangle_StartGrip.Height = _active is DragTarget.Start ? 32 : 20;
        Rectangle_EndGrip.Height = _active is DragTarget.End ? 32 : 20;
    }


    #endregion

}
