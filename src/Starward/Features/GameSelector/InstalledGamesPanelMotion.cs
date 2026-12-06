using CommunityToolkit.WinUI;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Starward.Controls;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Windows.Foundation;

namespace Starward.Features.GameSelector;

/// <summary>
/// 游戏选择面板「已安装的游戏」的动效：迷你汇总与详细列表之间的展开 / 收起，以及详细列表里在行间滑动的悬停高亮。
/// <para>
/// 展开 / 收起不逐帧改布局（依赖式动画每帧都要重新布局）：先按新状态量出面板尺寸，再用与面板同圆角的
/// <see cref="RectangleClip"/> 从旧尺寸揭示到新尺寸，做法同 <c>StartGameMenu.SetShortcutExpanded</c>。
/// 收起时布局保持展开，裁剪缩到迷你汇总的尺寸后才切换布局，切换前后画面一致。
/// 动画中途反向时从当前进度接着播（关键帧 0 用 <c>this.StartingValue</c>：界面线程读不到动画的中途值）。
/// </para>
/// <para>
/// 展开时每个区服的图标从迷你汇总里同一区服小标签的位置和大小飞到详细列表的行上（共享元素，原理同 ConnectedAnimation）。
/// 没用系统的 <c>ConnectedAnimationService</c>：它把元素画在顶层，不受面板圆角裁剪和列表滚动区裁剪，会飘到还没揭示的区域外；
/// 这里动的是行里的图标本身，仍在面板的裁剪之内。收起方向不做：收起播完才切换布局，播放期间小标签还不存在。
/// </para>
/// <para>
/// 悬停：所有行共用一块高亮，放在行的下层，指针在行间移动时用弹簧滑过去，参数同设置页导航栏的 <see cref="FluidNavigationViewHoverEffect"/>。
/// </para>
/// 合成层属性只在点击后、布局完成时设置，不在测量过程中动（跨 DPI 时会在测量中崩溃）；也不挂在 <see cref="ItemsControl"/> 生成的容器本身，
/// 行里只动图标、图标以外的部分、分隔线、打开目录按钮这几个子元素，动画结束即复位。
/// </summary>
internal sealed class InstalledGamesPanelMotion
{

    /// <summary>
    /// 详细列表里每一行命中区的 <c>x:Name</c>，滚动结束后按指针位置找行
    /// </summary>
    public const string RowName = "Grid_InstalledGameRow";

    /// <summary>
    /// 迷你汇总小标签里图标的 <c>x:Name</c>，展开时行图标从这里飞出
    /// </summary>
    private const string ChipIconName = "Grid_InstalledGameChipIcon";

    /// <summary>
    /// 详细列表行里图标的 <c>x:Name</c>
    /// </summary>
    private const string RowIconName = "Grid_InstalledGameRowIcon";

    /// <summary>
    /// 详细列表行里图标以外的部分（名称、版本、大小、硬链接）、分隔线、硬链接列的问号、打开目录按钮的 <c>x:Name</c>，展开时只淡入这些
    /// </summary>
    private static readonly string[] RowFadeNames = ["Grid_InstalledGameRowDetails", "Border_InstalledGameDivider", "Button_InstalledGameHardLinkHint", "Button_OpenInstalledGameFolder"];

    /// <summary>
    /// 展开时详细列表从上方滑入的距离
    /// </summary>
    private const float RowsSlideDistance = 8;

    private static readonly TimeSpan ExpandDuration = TimeSpan.FromMilliseconds(350);

    private static readonly TimeSpan CollapseDuration = TimeSpan.FromMilliseconds(200);

    /// <summary>
    /// 详细列表淡入比裁剪晚开始一点，先看到面板长大再看到内容
    /// </summary>
    private static readonly TimeSpan RowsFadeInDelay = TimeSpan.FromMilliseconds(50);

    private static readonly TimeSpan RowsFadeInDuration = TimeSpan.FromMilliseconds(220);

    private static readonly TimeSpan RowsFadeOutDuration = TimeSpan.FromMilliseconds(100);

    /// <summary>
    /// 悬停高亮、迷你汇总的淡入淡出
    /// </summary>
    private static readonly TimeSpan FadeDuration = TimeSpan.FromMilliseconds(150);


    private readonly Border _panel;

    private readonly FrameworkElement _rows;

    private readonly ItemsControl _chipItems;

    private readonly ItemsControl _rowItems;

    private readonly FrameworkElement _chevron;

    private readonly FrameworkElement _refresh;

    private readonly FrameworkElement _hover;

    private readonly FrameworkElement _hoverHost;

    private readonly Func<bool> _isLayoutExpanded;

    private readonly Action<bool> _applyLayout;

    private readonly Compositor _compositor;

    private readonly Visual _panelVisual;

    private readonly Visual _rowsVisual;

    private readonly Visual _chipsVisual;

    private readonly Visual _chevronVisual;

    private readonly Visual _hoverVisual;

    /// <summary>
    /// 动画进行中挂在面板上的裁剪，空闲时为 <see langword="null"/>
    /// </summary>
    private RectangleClip? _clip;

    /// <summary>
    /// 图标飞入时驱动各行图标以外部分淡入的 <c>Opacity</c>，各元素用表达式跟随（不必每个元素各挂一条关键帧动画）；没有飞入时为 <see langword="null"/>
    /// </summary>
    private CompositionPropertySet? _rowsFade;

    /// <summary>
    /// 跟随 <see cref="_rowsFade"/> 淡入的元素
    /// </summary>
    private readonly List<Visual> _rowFadeVisuals = [];

    /// <summary>
    /// 正在从小标签飞到行上的图标
    /// </summary>
    private readonly List<Visual> _flyingIcons = [];

    /// <summary>
    /// 每次开始或结束动画加一，旧动画的完成回调据此作废
    /// </summary>
    private int _generation;

    /// <summary>
    /// 收起动画进行中：布局仍是展开的，播完再切到迷你汇总
    /// </summary>
    private bool _collapsing;

    private bool _hoverShown;

    /// <summary>
    /// 指针在列表上的最后位置（窗口内容坐标），滚动结束后据此重新找行
    /// </summary>
    private Point? _pointer;

    private double _rasterizationScale;



    /// <summary>
    /// 创建动效，并让详细列表、箭头、悬停高亮可以用合成层位移
    /// </summary>
    /// <param name="panel">整个汇总面板，裁剪挂在它上面</param>
    /// <param name="rows">详细列表（滚动区域）</param>
    /// <param name="rowItems">详细列表里生成各行的 <see cref="ItemsControl"/>，与 <paramref name="chips"/> 绑定同一个集合，按序号对应</param>
    /// <param name="chips">迷你汇总</param>
    /// <param name="chevron">标题行右侧箭头的外层，动画中跟着面板右边移动</param>
    /// <param name="refresh">刷新按钮，只在展开时占位</param>
    /// <param name="hover">悬停高亮</param>
    /// <param name="hoverHost">悬停高亮与各行共同的父元素，按它算行的位置</param>
    /// <param name="isLayoutExpanded">当前布局是否为展开</param>
    /// <param name="applyLayout">切换布局（展开 / 收起），须同步生效</param>
    public InstalledGamesPanelMotion(Border panel,
                                     FrameworkElement rows,
                                     ItemsControl rowItems,
                                     ItemsControl chips,
                                     FrameworkElement chevron,
                                     FrameworkElement refresh,
                                     FrameworkElement hover,
                                     FrameworkElement hoverHost,
                                     Func<bool> isLayoutExpanded,
                                     Action<bool> applyLayout)
    {
        _panel = panel;
        _rows = rows;
        _rowItems = rowItems;
        _chipItems = chips;
        _chevron = chevron;
        _refresh = refresh;
        _hover = hover;
        _hoverHost = hoverHost;
        _isLayoutExpanded = isLayoutExpanded;
        _applyLayout = applyLayout;
        _panelVisual = ElementCompositionPreview.GetElementVisual(panel);
        _compositor = _panelVisual.Compositor;
        _rowsVisual = ElementCompositionPreview.GetElementVisual(rows);
        _chipsVisual = ElementCompositionPreview.GetElementVisual(chips);
        _chevronVisual = ElementCompositionPreview.GetElementVisual(chevron);
        _hoverVisual = ElementCompositionPreview.GetElementVisual(hover);
        ElementCompositionPreview.SetIsTranslationEnabled(rows, true);
        ElementCompositionPreview.SetIsTranslationEnabled(chevron, true);
        ElementCompositionPreview.SetIsTranslationEnabled(hover, true);
        _hoverVisual.Opacity = 0;
    }



    #region 展开 / 收起


    /// <summary>
    /// 切换到展开或收起，有动画时播放揭示 / 卷起；系统关闭动画或面板还没显示时直接切换
    /// </summary>
    /// <param name="expand">是否展开</param>
    public void SetExpanded(bool expand)
    {
        HideHover(animate: false);
        if (!EntranceAnimation.AnimationsEnabled() || _panel.ActualWidth <= 0 || _panel.ActualHeight <= 0)
        {
            Complete();
            _applyLayout(expand);
            return;
        }
        int generation = ++_generation;
        if (expand)
        {
            StartExpand(generation);
        }
        else
        {
            StartCollapse(generation);
        }
    }


    /// <summary>
    /// 立即结束进行中的动画并落到终态（DPI 变化、面板隐藏时调用）
    /// </summary>
    public void Complete()
    {
        _generation++;
        _clip?.StopAnimation(nameof(RectangleClip.Right));
        _clip?.StopAnimation(nameof(RectangleClip.Bottom));
        _chevronVisual.StopAnimation("Translation");
        _rowsVisual.StopAnimation("Translation");
        _rowsVisual.StopAnimation(nameof(Visual.Opacity));
        _chipsVisual.StopAnimation(nameof(Visual.Opacity));
        if (_collapsing)
        {
            _collapsing = false;
            _applyLayout(false);
        }
        ResetVisuals();
    }


    /// <summary>
    /// 窗口内容的缩放变化时结束动画：跨 DPI 时整棵树重新测量，裁剪与位移按旧尺寸算的
    /// </summary>
    /// <param name="rasterizationScale">当前的 <see cref="XamlRoot.RasterizationScale"/></param>
    public void OnRasterizationScaleChanged(double rasterizationScale)
    {
        if (_rasterizationScale != 0 && _rasterizationScale != rasterizationScale)
        {
            Complete();
            HideHover(animate: false);
        }
        _rasterizationScale = rasterizationScale;
    }


    /// <summary>
    /// 展开：从迷你汇总切到详细列表并从旧尺寸揭示；收起播到一半时则从当前进度回到整块
    /// </summary>
    /// <param name="generation">本次动画的序号</param>
    private void StartExpand(int generation)
    {
        bool fromCollapsedLayout = !_isLayoutExpanded();
        if (!fromCollapsedLayout && _clip is null)
        {
            // 已经是展开的
            return;
        }
        _collapsing = false;
        Size target;
        if (fromCollapsedLayout)
        {
            double width = _panel.ActualWidth;
            double height = _panel.ActualHeight;
            double chevronX = GetChevronX();
            // 切换布局后小标签就不在了，先记下各图标的位置
            List<Rect?> chipIcons = GetChipIconBounds();
            CreateClip(width, height);
            _applyLayout(true);
            target = MeasurePanel();
            // 箭头靠右，展开后右边多出刷新按钮：先放在原来的位置，再跟着面板右边移过去
            double newChevronX = target.Width - (width - chevronX) - GetRefreshWidth();
            _chevronVisual.Properties.InsertVector3("Translation", new Vector3((float)(chevronX - newChevronX), 0, 0));
            _rowsVisual.Properties.InsertVector3("Translation", new Vector3(0, -RowsSlideDistance, 0));
            // 图标要从第一帧起就在小标签的位置可见，整个列表不能再从透明淡入，改为只淡入各行图标以外的部分
            _rowsVisual.Opacity = PrepareIconFlight(chipIcons) ? 1 : 0;
            _chipsVisual.StopAnimation(nameof(Visual.Opacity));
            _chipsVisual.Opacity = 1;
        }
        else
        {
            // 收起还没播完，布局一直是展开的
            target = new Size(_panel.ActualWidth, _panel.ActualHeight);
        }

        CubicBezierEasingFunction ease = CreateExpandEasing();
        CompositionScopedBatch batch = _compositor.CreateScopedBatch(CompositionBatchTypes.Animation);
        _clip!.StartAnimation(nameof(RectangleClip.Right), CreateScalarAnimation((float)target.Width, ExpandDuration, ease));
        _clip.StartAnimation(nameof(RectangleClip.Bottom), CreateScalarAnimation((float)target.Height, ExpandDuration, ease));
        _chevronVisual.StartAnimation("Translation", CreateVector3Animation(Vector3.Zero, ExpandDuration, ease));
        _rowsVisual.StartAnimation("Translation", CreateVector3Animation(Vector3.Zero, ExpandDuration, ease));
        ScalarKeyFrameAnimation fade = CreateScalarAnimation(1, RowsFadeInDuration, null);
        if (fromCollapsedLayout)
        {
            fade.DelayTime = RowsFadeInDelay;
        }
        _rowsVisual.StartAnimation(nameof(Visual.Opacity), fade);
        if (fromCollapsedLayout && _rowsFade is not null)
        {
            _rowsFade.StartAnimation(nameof(Visual.Opacity), fade);
            // 与裁剪同一曲线、同一时长：图标和面板一起到位
            Vector3KeyFrameAnimation fly = CreateVector3Animation(Vector3.Zero, ExpandDuration, ease);
            Vector3KeyFrameAnimation grow = CreateVector3Animation(Vector3.One, ExpandDuration, ease);
            foreach (Visual icon in _flyingIcons)
            {
                icon.StartAnimation("Translation", fly);
                icon.StartAnimation(nameof(Visual.Scale), grow);
            }
        }
        batch.Completed += (_, _) => _panel.DispatcherQueue.TryEnqueue(() =>
        {
            if (generation == _generation)
            {
                RemoveClip();
                ResetRowMotion();
            }
        });
        batch.End();
    }


    /// <summary>
    /// 迷你汇总里各小标签图标在面板里的位置与大小（布局位置），序号与 <see cref="_rowItems"/> 的行一致；还没生成或没布局的为 <see langword="null"/>
    /// </summary>
    /// <returns>各图标的范围</returns>
    private List<Rect?> GetChipIconBounds()
    {
        var bounds = new List<Rect?>(_chipItems.Items.Count);
        for (int i = 0; i < _chipItems.Items.Count; i++)
        {
            Rect? rect = null;
            if (_chipItems.ContainerFromIndex(i) is DependencyObject container
                && container.FindDescendant(ChipIconName) is FrameworkElement icon
                && icon.ActualWidth > 0)
            {
                Point point = icon.TransformToVisual(_panel).TransformPoint(default);
                rect = new Rect(point.X, point.Y, icon.ActualWidth, icon.ActualHeight);
            }
            bounds.Add(rect);
        }
        return bounds;
    }


    /// <summary>
    /// 准备图标飞入：已切到展开布局后，把可视范围内各行的图标移到对应小标签的位置、缩成小标签图标的大小，
    /// 各行图标以外的部分改为跟随 <see cref="_rowsFade"/> 淡入；可视范围外的行连图标一起淡入。
    /// </summary>
    /// <param name="chipIcons">切换布局前各小标签图标的范围（<see cref="GetChipIconBounds"/>）</param>
    /// <returns>是否有图标要飞；为 <see langword="false"/> 时什么都没改，照旧整个列表淡入</returns>
    private bool PrepareIconFlight(List<Rect?> chipIcons)
    {
        if (!chipIcons.Any(x => x.HasValue))
        {
            return false;
        }
        // 要的是行排好之后的位置，只测量拿不到；在这里同步布局，而不是等下一轮：
        // 等的话会先渲染出一帧小标签已消失、图标还没出现的画面
        _panel.UpdateLayout();
        double viewportHeight = _rows.ActualHeight;
        if (viewportHeight <= 0)
        {
            return false;
        }

        _rowsFade = _compositor.CreatePropertySet();
        _rowsFade.InsertScalar(nameof(Visual.Opacity), 0);
        ExpressionAnimation follow = _compositor.CreateExpressionAnimation("fade.Opacity");
        follow.SetReferenceParameter("fade", _rowsFade);
        for (int i = 0; i < _rowItems.Items.Count; i++)
        {
            if (_rowItems.ContainerFromIndex(i) is not DependencyObject container)
            {
                continue;
            }
            foreach (string name in RowFadeNames)
            {
                if (container.FindDescendant(name) is FrameworkElement element)
                {
                    FollowRowsFade(element, follow);
                }
            }
            if (container.FindDescendant(RowIconName) is not FrameworkElement icon)
            {
                continue;
            }
            double top = icon.TransformToVisual(_rows).TransformPoint(default).Y;
            if (i < chipIcons.Count && chipIcons[i] is Rect chip && icon.ActualWidth > 0 && top < viewportHeight && top + icon.ActualHeight > 0)
            {
                // 布局位置不含列表的合成层位移：列表起始时上移了 RowsSlideDistance，图标补回来，两者同一曲线归零，合起来正好是直线
                Point point = icon.TransformToVisual(_panel).TransformPoint(default);
                float scale = (float)(chip.Width / icon.ActualWidth);
                Visual visual = ElementCompositionPreview.GetElementVisual(icon);
                ElementCompositionPreview.SetIsTranslationEnabled(icon, true);
                visual.CenterPoint = Vector3.Zero;
                visual.Properties.InsertVector3("Translation", new Vector3((float)(chip.X - point.X), (float)(chip.Y - point.Y) + RowsSlideDistance, 0));
                visual.Scale = new Vector3(scale, scale, 1);
                _flyingIcons.Add(visual);
            }
            else
            {
                FollowRowsFade(icon, follow);
            }
        }
        if (_flyingIcons.Count == 0)
        {
            ResetRowMotion();
            return false;
        }
        return true;
    }


    /// <summary>
    /// 让元素的不透明度跟随 <see cref="_rowsFade"/>
    /// </summary>
    /// <param name="element">行里的元素</param>
    /// <param name="follow">引用 <see cref="_rowsFade"/> 的表达式</param>
    private void FollowRowsFade(FrameworkElement element, ExpressionAnimation follow)
    {
        Visual visual = ElementCompositionPreview.GetElementVisual(element);
        visual.StartAnimation(nameof(Visual.Opacity), follow);
        _rowFadeVisuals.Add(visual);
    }


    /// <summary>
    /// 结束图标飞入：图标回到行上的位置和大小，淡入的元素恢复不透明（动画结束、中途收起播完、面板隐藏、列表重建时调用）
    /// </summary>
    public void ResetRowMotion()
    {
        foreach (Visual visual in _rowFadeVisuals)
        {
            visual.StopAnimation(nameof(Visual.Opacity));
            visual.Opacity = 1;
        }
        _rowFadeVisuals.Clear();
        foreach (Visual visual in _flyingIcons)
        {
            visual.StopAnimation("Translation");
            visual.StopAnimation(nameof(Visual.Scale));
            visual.Properties.InsertVector3("Translation", Vector3.Zero);
            visual.Scale = Vector3.One;
        }
        _flyingIcons.Clear();
        _rowsFade?.StopAnimation(nameof(Visual.Opacity));
        _rowsFade = null;
    }


    /// <summary>
    /// 收起：先量出迷你汇总的尺寸，布局保持展开，把裁剪缩过去后再切换布局，迷你汇总淡入
    /// </summary>
    /// <param name="generation">本次动画的序号</param>
    private void StartCollapse(int generation)
    {
        if (!_isLayoutExpanded())
        {
            return;
        }
        double width = _panel.ActualWidth;
        double height = _panel.ActualHeight;
        double chevronX = GetChevronX();
        // 临时切到收起布局量一次再切回：都在本帧里，不会渲染出中间态
        _applyLayout(false);
        Size target = MeasurePanel();
        _applyLayout(true);
        double newChevronX = target.Width - (width - chevronX - GetRefreshWidth());

        CreateClip(width, height);
        _collapsing = true;
        CubicBezierEasingFunction ease = CreateCollapseEasing();
        CompositionScopedBatch batch = _compositor.CreateScopedBatch(CompositionBatchTypes.Animation);
        _clip!.StartAnimation(nameof(RectangleClip.Right), CreateScalarAnimation((float)target.Width, CollapseDuration, ease));
        _clip.StartAnimation(nameof(RectangleClip.Bottom), CreateScalarAnimation((float)target.Height, CollapseDuration, ease));
        _chevronVisual.StartAnimation("Translation", CreateVector3Animation(new Vector3((float)(newChevronX - chevronX), 0, 0), CollapseDuration, ease));
        _rowsVisual.StartAnimation(nameof(Visual.Opacity), CreateScalarAnimation(0, RowsFadeOutDuration, null));
        batch.Completed += (_, _) => _panel.DispatcherQueue.TryEnqueue(() =>
        {
            if (generation != _generation)
            {
                return;
            }
            _generation++;
            _collapsing = false;
            _applyLayout(false);
            ResetVisuals();
            _chipsVisual.Opacity = 0;
            _chipsVisual.StartAnimation(nameof(Visual.Opacity), CreateScalarAnimation(1, FadeDuration, null));
        });
        batch.End();
    }


    /// <summary>
    /// 按当前状态量面板尺寸，用上一次布局给它的可用空间（所在行的宽高）
    /// </summary>
    /// <returns>面板的期望尺寸</returns>
    private Size MeasurePanel()
    {
        _panel.Measure(LayoutInformation.GetAvailableSize(_panel));
        return _panel.DesiredSize;
    }


    /// <summary>
    /// 箭头外层在面板里的横坐标（布局位置，不含合成层位移）
    /// </summary>
    /// <returns>横坐标</returns>
    private double GetChevronX()
    {
        return _chevron.TransformToVisual(_panel).TransformPoint(default).X;
    }


    /// <summary>
    /// 刷新按钮展开时占的宽度（收起时不显示）
    /// </summary>
    /// <returns>宽度</returns>
    private double GetRefreshWidth()
    {
        return double.IsNaN(_refresh.Width) ? _refresh.ActualWidth : _refresh.Width;
    }


    /// <summary>
    /// 没有裁剪时按当前尺寸挂一个与面板同圆角的裁剪；已有（动画进行中）就沿用，接着当前进度播
    /// </summary>
    /// <param name="width">面板当前宽度</param>
    /// <param name="height">面板当前高度</param>
    private void CreateClip(double width, double height)
    {
        if (_clip is not null)
        {
            return;
        }
        var radius = new Vector2((float)_panel.CornerRadius.TopLeft);
        _clip = _compositor.CreateRectangleClip(0, 0, (float)width, (float)height, radius, radius, radius, radius);
        _panelVisual.Clip = _clip;
    }


    private void RemoveClip()
    {
        _panelVisual.Clip = null;
        _clip = null;
    }


    /// <summary>
    /// 卸下裁剪，位移、透明度回到静止值
    /// </summary>
    private void ResetVisuals()
    {
        RemoveClip();
        ResetRowMotion();
        _chevronVisual.Properties.InsertVector3("Translation", Vector3.Zero);
        _rowsVisual.Properties.InsertVector3("Translation", Vector3.Zero);
        _rowsVisual.Opacity = 1;
        _chipsVisual.Opacity = 1;
    }


    /// <summary>
    /// 从当前值（含进行中动画的中途值）播到目标值
    /// </summary>
    /// <param name="to">目标值</param>
    /// <param name="duration">时长</param>
    /// <param name="ease">缓动，<see langword="null"/> 为线性</param>
    /// <returns>动画</returns>
    private ScalarKeyFrameAnimation CreateScalarAnimation(float to, TimeSpan duration, CompositionEasingFunction? ease)
    {
        ScalarKeyFrameAnimation animation = _compositor.CreateScalarKeyFrameAnimation();
        animation.InsertExpressionKeyFrame(0, "this.StartingValue");
        if (ease is null)
        {
            animation.InsertKeyFrame(1, to);
        }
        else
        {
            animation.InsertKeyFrame(1, to, ease);
        }
        animation.Duration = duration;
        return animation;
    }


    /// <inheritdoc cref="CreateScalarAnimation"/>
    private Vector3KeyFrameAnimation CreateVector3Animation(Vector3 to, TimeSpan duration, CompositionEasingFunction ease)
    {
        Vector3KeyFrameAnimation animation = _compositor.CreateVector3KeyFrameAnimation();
        animation.InsertExpressionKeyFrame(0, "this.StartingValue");
        animation.InsertKeyFrame(1, to, ease);
        animation.Duration = duration;
        return animation;
    }


    /// <summary>
    /// 展开的缓动：起步快、收尾慢。浮层用的 (0.1,0.9,0.2,1) 太靠前，面板约 50ms 就长到九成，看起来像一下子弹出来
    /// </summary>
    /// <returns>缓动函数</returns>
    private CubicBezierEasingFunction CreateExpandEasing()
    {
        return _compositor.CreateCubicBezierEasingFunction(new Vector2(0.2f, 0f), new Vector2(0f, 1f));
    }


    /// <summary>
    /// 收起的缓动：两头缓、中间快，形变占满整段时长。迷你汇总要等播完切换布局才出现，
    /// 收尾慢的曲线会让面板早早缩到位、空着停一段（实测 (0.4,0,0.2,1) 空停约 90ms）
    /// </summary>
    /// <returns>缓动函数</returns>
    private CubicBezierEasingFunction CreateCollapseEasing()
    {
        return _compositor.CreateCubicBezierEasingFunction(new Vector2(0.4f, 0f), new Vector2(0.6f, 1f));
    }


    #endregion



    #region 悬停高亮


    /// <summary>
    /// 把悬停高亮移到某一行：已显示时弹簧滑过去，刚出现时直接定位再淡入（避免从顶部滑下来）
    /// </summary>
    /// <param name="row">行的命中区</param>
    public void MoveHover(FrameworkElement row)
    {
        if (_collapsing || !_isLayoutExpanded() || row.ActualHeight <= 0)
        {
            return;
        }
        if (double.IsNaN(_hover.Height) || Math.Abs(_hover.Height - row.ActualHeight) > 0.5)
        {
            _hover.Height = row.ActualHeight;
        }
        var offset = new Vector3(0, (float)row.TransformToVisual(_hoverHost).TransformPoint(default).Y, 0);
        if (_hoverShown && EntranceAnimation.AnimationsEnabled())
        {
            SpringVector3NaturalMotionAnimation spring = _compositor.CreateSpringVector3Animation();
            spring.FinalValue = offset;
            spring.DampingRatio = 0.7f;
            spring.Period = TimeSpan.FromMilliseconds(45);
            _hoverVisual.StartAnimation("Translation", spring);
        }
        else
        {
            // 先停掉可能还在跑的弹簧，否则赋值会被覆盖
            _hoverVisual.StopAnimation("Translation");
            _hoverVisual.Properties.InsertVector3("Translation", offset);
        }
        if (!_hoverShown)
        {
            _hoverShown = true;
            FadeHover(1);
        }
    }


    /// <summary>
    /// 隐藏悬停高亮
    /// </summary>
    /// <param name="animate">是否淡出</param>
    public void HideHover(bool animate = true)
    {
        _hoverShown = false;
        if (animate)
        {
            FadeHover(0);
        }
        else
        {
            _hoverVisual.StopAnimation(nameof(Visual.Opacity));
            _hoverVisual.Opacity = 0;
        }
    }


    /// <summary>
    /// 记录指针在列表上的位置
    /// </summary>
    /// <param name="point">窗口内容坐标</param>
    public void TrackPointer(Point point)
    {
        _pointer = point;
    }


    /// <summary>
    /// 指针离开列表：隐藏高亮
    /// </summary>
    public void ClearPointer()
    {
        _pointer = null;
        HideHover();
    }


    /// <summary>
    /// 滚动结束后指针下面可能换了一行，按指针位置重新找行；高亮在滚动内容里，滚动过程中跟着原来那行走
    /// </summary>
    public void RefreshHoverAfterScroll()
    {
        if (!_hoverShown || _pointer is not Point point)
        {
            return;
        }
        FrameworkElement? row = VisualTreeHelper.FindElementsInHostCoordinates(point, _hoverHost)
                                                .OfType<FrameworkElement>()
                                                .FirstOrDefault(x => x.Name == RowName);
        if (row is null)
        {
            HideHover();
        }
        else
        {
            MoveHover(row);
        }
    }


    /// <summary>
    /// 高亮淡入淡出（150ms，同设置页导航栏）；系统关闭动画时直接设为目标值
    /// </summary>
    /// <param name="to">目标不透明度</param>
    private void FadeHover(float to)
    {
        if (!EntranceAnimation.AnimationsEnabled())
        {
            _hoverVisual.StopAnimation(nameof(Visual.Opacity));
            _hoverVisual.Opacity = to;
            return;
        }
        _hoverVisual.StartAnimation(nameof(Visual.Opacity), CreateScalarAnimation(to, FadeDuration, null));
    }


    #endregion


}
