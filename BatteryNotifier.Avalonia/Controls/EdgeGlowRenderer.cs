using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace BatteryNotifier.Avalonia.Controls;

public class EdgeGlowRenderer : Control
{
    private Color _color;
    private Brush[] _brushes = [];

    public double GlowOpacity { get; private set; }
    public double GlowThickness { get; private set; }

    public Color GlowColor
    {
        get => _color;
        set
        {
            if (_color == value && _brushes.Length > 0) return;
            _color = value;
            _brushes = CreateBrushes(value);
        }
    }

    // Avalonia: Control.Opacity draws the whole screen into a second buffer on each frame, so set it on the
    // brushes.
    public void Draw(double opacity, double thickness)
    {
        GlowOpacity = opacity;
        GlowThickness = thickness;
        foreach (var brush in _brushes)
            brush.Opacity = opacity;
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        var w = Bounds.Width;
        var h = Bounds.Height;
        if (w <= 0 || h <= 0) return;

        var t = Math.Min(GlowThickness, Math.Min(w, h) / 3);
        if (t <= 0 || GlowOpacity <= 0 || _brushes is not [var top, var bottom, var left, var right,
                var cornerTL, var cornerTR, var cornerBL, var cornerBR]) return;

        if (w - 2 * t > 0)
        {
            context.DrawRectangle(top, null, new Rect(t, 0, w - 2 * t, t));
            context.DrawRectangle(bottom, null, new Rect(t, h - t, w - 2 * t, t));
        }
        if (h - 2 * t > 0)
        {
            context.DrawRectangle(left, null, new Rect(0, t, t, h - 2 * t));
            context.DrawRectangle(right, null, new Rect(w - t, t, t, h - 2 * t));
        }

        context.DrawRectangle(cornerTL, null, new Rect(0, 0, t, t));
        context.DrawRectangle(cornerTR, null, new Rect(w - t, 0, t, t));
        context.DrawRectangle(cornerBL, null, new Rect(0, h - t, t, t));
        context.DrawRectangle(cornerBR, null, new Rect(w - t, h - t, t, t));
    }

    private static Brush[] CreateBrushes(Color outer)
    {
        var inner = Color.FromArgb(0, outer.R, outer.G, outer.B);
        return
        [
            Linear(outer, inner, (0, 0), (0, 1)),
            Linear(outer, inner, (0, 1), (0, 0)),
            Linear(outer, inner, (0, 0), (1, 0)),
            Linear(outer, inner, (1, 0), (0, 0)),
            Corner(outer, inner, (1, 1)),
            Corner(outer, inner, (0, 1)),
            Corner(outer, inner, (1, 0)),
            Corner(outer, inner, (0, 0)),
        ];
    }

    private static LinearGradientBrush Linear(Color outer, Color inner,
        (double x, double y) from, (double x, double y) to) => new()
    {
        StartPoint = new RelativePoint(from.x, from.y, RelativeUnit.Relative),
        EndPoint = new RelativePoint(to.x, to.y, RelativeUnit.Relative),
        GradientStops = { new GradientStop(outer, 0), new GradientStop(inner, 1) },
    };

    private static RadialGradientBrush Corner(Color outer, Color inner, (double x, double y) innerCorner)
    {
        var center = new RelativePoint(innerCorner.x, innerCorner.y, RelativeUnit.Relative);
        return new RadialGradientBrush
        {
            Center = center,
            GradientOrigin = center,
            RadiusX = new RelativeScalar(1, RelativeUnit.Relative),
            RadiusY = new RelativeScalar(1, RelativeUnit.Relative),
            GradientStops = { new GradientStop(inner, 0), new GradientStop(outer, 1) },
        };
    }
}
