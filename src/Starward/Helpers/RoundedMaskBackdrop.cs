using Microsoft.UI.Composition;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Xaml;
using System;
using System.Numerics;
using Windows.Foundation;
using Windows.UI;
using WUC = Windows.UI.Composition;

namespace Starward.Helpers;

/// <summary>
/// 窗口整体透明，只在 <see cref="SetMask"/> 指定的圆角矩形里显示材质（亚克力等）。
/// 用于窗口比看得见的内容大的场合：内容变大变小时只改蒙版，不必改窗口尺寸。
/// <para>
/// 材质控制器只会铺满它的目标，所以不把窗口直接交给控制器，而是交出 <see cref="MaterialTarget"/>，
/// 截下它给的画刷、套上蒙版再设给窗口。
/// </para>
/// </summary>
public partial class RoundedMaskBackdrop : TransparentBackdrop
{

    private readonly BrushReceiver _receiver;

    private ICompositionSupportsSystemBackdrop? _window;

    private WUC.CompositionMaskBrush? _maskBrush;

    private WUC.CompositionRoundedRectangleGeometry? _geometry;

    private WUC.ShapeVisual? _shapeVisual;

    private WUC.CompositionVisualSurface? _surface;

    private Vector2 _windowSize = Vector2.One;

    private Rect _maskRect = new(0, 0, 1, 1);

    private float _cornerRadius;


    public RoundedMaskBackdrop()
    {
        _receiver = new BrushReceiver(OnMaterialChanged);
    }


    /// <summary>
    /// 供 <see cref="DesktopAcrylicController"/> / <see cref="MicaController"/> 的 <c>AddSystemBackdropTarget</c> 使用。
    /// </summary>
    public ICompositionSupportsSystemBackdrop MaterialTarget => _receiver;


    /// <summary>
    /// 设置显示材质的范围，单位都是物理像素。
    /// </summary>
    /// <param name="windowSize">窗口客户区尺寸。</param>
    /// <param name="rect">显示材质的矩形，相对客户区左上角。</param>
    /// <param name="cornerRadius">圆角半径。</param>
    public void SetMask(Size windowSize, Rect rect, double cornerRadius)
    {
        _windowSize = new Vector2((float)windowSize.Width, (float)windowSize.Height);
        _maskRect = rect;
        _cornerRadius = (float)cornerRadius;
        ApplyMask();
    }


    protected override void OnTargetConnected(ICompositionSupportsSystemBackdrop connectedTarget, XamlRoot xamlRoot)
    {
        base.OnTargetConnected(connectedTarget, xamlRoot);
        _window = connectedTarget;
        // 控制器可能早于窗口连接就给了画刷，基类又刚把窗口设成全透明，这里补上
        ApplyMaterial();
    }


    protected override void OnTargetDisconnected(ICompositionSupportsSystemBackdrop disconnectedTarget)
    {
        _window = null;
        base.OnTargetDisconnected(disconnectedTarget);
    }


    /// <summary>
    /// 控制器换画刷时调用，如系统关闭透明效果后会从亚克力换成纯色。
    /// </summary>
    /// <param name="material">新的材质画刷，控制器移除目标时为 null。</param>
    private void OnMaterialChanged(WUC.CompositionBrush? material)
    {
        if (material is not null && _maskBrush is null)
        {
            // 蒙版必须与材质同属一个 Compositor
            WUC.Compositor compositor = material.Compositor;
            _geometry = compositor.CreateRoundedRectangleGeometry();
            WUC.CompositionSpriteShape shape = compositor.CreateSpriteShape(_geometry);
            shape.FillBrush = compositor.CreateColorBrush(Color.FromArgb(255, 255, 255, 255));
            _shapeVisual = compositor.CreateShapeVisual();
            _shapeVisual.Shapes.Add(shape);
            _surface = compositor.CreateVisualSurface();
            _surface.SourceVisual = _shapeVisual;
            WUC.CompositionSurfaceBrush mask = compositor.CreateSurfaceBrush(_surface);
            mask.Stretch = WUC.CompositionStretch.Fill;
            _maskBrush = compositor.CreateMaskBrush();
            _maskBrush.Mask = mask;
            ApplyMask();
        }
        _maskBrush?.Source = material;
        ApplyMaterial();
    }


    private void ApplyMaterial()
    {
        if (_window is not null && _maskBrush is not null)
        {
            _window.SystemBackdrop = _maskBrush;
        }
    }


    private void ApplyMask()
    {
        if (_geometry is null || _shapeVisual is null || _surface is null)
        {
            return;
        }
        _shapeVisual.Size = _windowSize;
        _surface.SourceSize = _windowSize;
        _geometry.Offset = new Vector2((float)_maskRect.X, (float)_maskRect.Y);
        _geometry.Size = new Vector2((float)_maskRect.Width, (float)_maskRect.Height);
        _geometry.CornerRadius = new Vector2(_cornerRadius);
    }


    /// <summary>
    /// 冒充窗口接收控制器给的画刷。
    /// </summary>
    private sealed partial class BrushReceiver(Action<WUC.CompositionBrush?> changed) : ICompositionSupportsSystemBackdrop
    {
        public WUC.CompositionBrush SystemBackdrop
        {
            get => field;
            set
            {
                field = value;
                changed(value);
            }
        } = null!;
    }


}
