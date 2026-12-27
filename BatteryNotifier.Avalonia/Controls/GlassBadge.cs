using System;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using static BatteryNotifier.Avalonia.Controls.Gradients;

namespace BatteryNotifier.Avalonia.Controls;

internal sealed class GlassBadge : Control
{
    public static readonly StyledProperty<string> TextProperty =
        AvaloniaProperty.Register<GlassBadge, string>(nameof(Text), "");

    public static readonly StyledProperty<Color> AccentColorProperty =
        AvaloniaProperty.Register<GlassBadge, Color>(nameof(AccentColor), Colors.DodgerBlue);

    public static readonly StyledProperty<double> PercentProperty =
        AvaloniaProperty.Register<GlassBadge, double>(nameof(Percent), 100);

    static GlassBadge()
    {
        AffectsRender<GlassBadge>(TextProperty, AccentColorProperty, PercentProperty);
    }

    public string Text
    {
        get => GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public Color AccentColor
    {
        get => GetValue(AccentColorProperty);
        set => SetValue(AccentColorProperty, value);
    }

    public double Percent
    {
        get => GetValue(PercentProperty);
        set => SetValue(PercentProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        var w = Bounds.Width;
        var h = Bounds.Height;
        if (w <= 0 || h <= 0) return;

        var color = AccentColor;

        var termW = w * 0.055;
        var termGap = w * 0.012;
        var bodyW = w - termW - termGap;
        var cornerR = h * 0.24;

        var bodyRect = new Rect(0, 0, bodyW, h);

        DrawGlassBody(context, bodyRect, cornerR, color);
        DrawReflections(context, bodyRect, cornerR);
        DrawTerminalCap(context, bodyW + termGap, h, termW);
        DrawText(context, bodyRect);
    }

    private void DrawGlassBody(DrawingContext ctx, Rect rect, double cornerR, Color color)
    {
        var fillFraction = Math.Clamp(Percent / 100.0, 0, 1);

        var emptyBrush = Vertical(
            (Color.FromArgb(60, 90, 90, 100), 0.0),
            (Color.FromArgb(38, 40, 40, 48), 1.0));
        ctx.DrawRectangle(emptyBrush, null, rect, cornerR, cornerR);

        if (fillFraction > 0)
        {
            var bodyBrush = Vertical(
                (Lighten(color, 0.38), 0.0),
                (Lighten(color, 0.18), 0.15),
                (color, 0.45),
                (Darken(color, 0.10), 0.72),
                (Darken(color, 0.28), 1.0));

            using (ctx.PushGeometryClip(new RectangleGeometry(rect, cornerR, cornerR)))
                ctx.DrawRectangle(bodyBrush, null, new Rect(rect.X, rect.Y, rect.Width * fillFraction, rect.Height));
        }

        var edgePen = new Pen(Vertical(
            (White(130), 0.0),
            (White(60), 0.3),
            (White(20), 0.5),
            (Black(40), 0.8),
            (Black(70), 1.0)), 1.6);

        ctx.DrawRectangle(null, edgePen, rect, cornerR, cornerR);

        var diffuse = new RadialGradientBrush
        {
            Center = new RelativePoint(0.5, 0.35, RelativeUnit.Relative),
            GradientOrigin = new RelativePoint(0.5, 0.3, RelativeUnit.Relative),
            RadiusX = new RelativeScalar(0.7, RelativeUnit.Relative),
            RadiusY = new RelativeScalar(0.6, RelativeUnit.Relative),
            GradientStops = new GradientStops
            {
                new(White(22), 0.0),
                new(White(8), 0.5),
                new(White(0), 1.0),
            }
        };
        ctx.DrawRectangle(diffuse, null, rect, cornerR, cornerR);
    }

    private static void DrawReflections(DrawingContext ctx, Rect body, double cornerR)
    {
        var clip = new RectangleGeometry(body, cornerR, cornerR);
        using var _ = ctx.PushGeometryClip(clip);

        var w = body.Width;
        var h = body.Height;
        var insetX = w * 0.08;

        ctx.DrawRectangle(Vertical(
            (White(75), 0.0),
            (White(35), 0.4),
            (White(0), 1.0)), null, new Rect(0, 0, w, h * 0.38));

        DrawLightBeam(ctx, new Rect(insetX, h * 0.09, w - insetX * 2, Math.Max(1.2, h * 0.04)), 85, 115);

        DrawLightBeam(ctx, new Rect(insetX, h * 0.14, w - insetX * 2, h * 0.30), 45, 60);

        DrawShadowBeam(ctx, new Rect(insetX * 1.5, h * 0.56, w - insetX * 3, h * 0.10), 14, 22);

        DrawShadowBeam(ctx, new Rect(insetX * 2, h * 0.68, w - insetX * 4, Math.Max(1.0, h * 0.035)), 8, 15);

        ctx.DrawRectangle(Vertical(
            (White(0), 0.0),
            (White(12), 0.5),
            (White(24), 1.0)), null, new Rect(0, h * 0.80, w, h * 0.20));

        DrawLightBeam(ctx, new Rect(insetX * 1.5, h * 0.88, w - insetX * 3, Math.Max(1.0, h * 0.03)), 18, 28);
    }

    private static void DrawTerminalCap(DrawingContext ctx, double x, double bodyH, double termW)
    {
        var termH = bodyH * 0.36;
        var termY = (bodyH - termH) / 2;
        var termRect = new Rect(x, termY, termW, termH);
        var termCornerR = Math.Min(termW * 0.35, termH * 0.25);

        var metalBrush = Vertical(
            (Color.FromRgb(155, 160, 172), 0.0),
            (Color.FromRgb(200, 205, 215), 0.12),
            (Color.FromRgb(170, 175, 185), 0.30),
            (Color.FromRgb(130, 135, 145), 0.50),
            (Color.FromRgb(110, 115, 125), 0.70),
            (Color.FromRgb(95, 100, 110), 1.0));

        var metalPen = new Pen(new SolidColorBrush(Color.FromArgb(120, 80, 85, 95)), 0.8);
        ctx.DrawRectangle(metalBrush, metalPen, termRect, termCornerR, termCornerR);

        var highlightW = termW * 0.5;
        var highlightRect = new Rect(x + (termW - highlightW) / 2, termY + 1, highlightW, termH - 2);
        ctx.DrawRectangle(Vertical(
            (White(55), 0.0),
            (White(22), 0.3),
            (White(0), 0.55),
            (White(10), 0.85),
            (White(20), 1.0)), null, highlightRect, termCornerR * 0.5, termCornerR * 0.5);
    }

    private void DrawText(DrawingContext ctx, Rect bodyRect)
    {
        if (string.IsNullOrEmpty(Text)) return;

        var fontSize = bodyRect.Height * 0.46;
        var typeface = new Typeface(FontFamily.Default, FontStyle.Normal, FontWeight.Bold);

        var shadowFt = new FormattedText(Text, CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight, typeface, fontSize,
            new SolidColorBrush(Black(70)));
        var tx = bodyRect.X + (bodyRect.Width - shadowFt.Width) / 2;
        var ty = bodyRect.Y + (bodyRect.Height - shadowFt.Height) / 2;
        ctx.DrawText(shadowFt, new Point(tx, ty + 1.2));

        var ft = new FormattedText(Text, CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight, typeface, fontSize, Brushes.White);
        ctx.DrawText(ft, new Point(tx, ty));
    }
}
