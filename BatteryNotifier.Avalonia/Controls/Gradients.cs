using System;
using Avalonia;
using Avalonia.Media;

namespace BatteryNotifier.Avalonia.Controls;

/// <summary>Gradient brushes and glass highlights shared by the drawn battery controls.</summary>
internal static class Gradients
{
    public static Color White(byte alpha) => Color.FromArgb(alpha, 255, 255, 255);
    public static Color Black(byte alpha) => Color.FromArgb(alpha, 0, 0, 0);

    public static Color Lighten(Color c, double amount) => Color.FromRgb(
        (byte)Math.Min(255, c.R + (255 - c.R) * amount),
        (byte)Math.Min(255, c.G + (255 - c.G) * amount),
        (byte)Math.Min(255, c.B + (255 - c.B) * amount));

    public static Color Darken(Color c, double amount) => Color.FromRgb(
        (byte)(c.R * (1 - amount)),
        (byte)(c.G * (1 - amount)),
        (byte)(c.B * (1 - amount)));

    public static LinearGradientBrush Vertical(params ReadOnlySpan<(Color Color, double Offset)> stops) =>
        Linear(new RelativePoint(0, 0, RelativeUnit.Relative), new RelativePoint(0, 1, RelativeUnit.Relative), stops);

    public static LinearGradientBrush Horizontal(params ReadOnlySpan<(Color Color, double Offset)> stops) =>
        Linear(new RelativePoint(0, 0.5, RelativeUnit.Relative), new RelativePoint(1, 0.5, RelativeUnit.Relative), stops);

    /// <summary>A band of light that fades out at both ends, like a reflection on glass.</summary>
    public static void DrawLightBeam(DrawingContext ctx, Rect rect, byte edge, byte center) =>
        ctx.DrawRectangle(Horizontal(
            (White(0), 0.0), (White(edge), 0.15), (White(center), 0.5), (White(edge), 0.85), (White(0), 1.0)), null, rect);

    /// <summary>The dark counterpart of <see cref="DrawLightBeam"/>.</summary>
    public static void DrawShadowBeam(DrawingContext ctx, Rect rect, byte edge, byte center) =>
        ctx.DrawRectangle(Horizontal(
            (Black(0), 0.0), (Black(edge), 0.2), (Black(center), 0.5), (Black(edge), 0.8), (Black(0), 1.0)), null, rect);

    private static LinearGradientBrush Linear(RelativePoint start, RelativePoint end,
        ReadOnlySpan<(Color Color, double Offset)> stops)
    {
        var brush = new LinearGradientBrush { StartPoint = start, EndPoint = end };
        foreach (var (color, offset) in stops)
            brush.GradientStops.Add(new GradientStop(color, offset));
        return brush;
    }
}
