using System.Windows;
using System.Windows.Media;

namespace Latte;

/// <summary>A transparent layer that lets the window paint it with plain DrawingContext calls.</summary>
public sealed class EspOverlay : FrameworkElement
{
    public Action<DrawingContext, Size>? Painter { get; set; }

    protected override void OnRender(DrawingContext dc) => Painter?.Invoke(dc, RenderSize);
}
