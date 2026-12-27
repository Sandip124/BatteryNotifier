using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;
using static BatteryNotifier.Avalonia.Controls.Gradients;

namespace BatteryNotifier.Avalonia.Controls;

/// <summary>
/// Custom-rendered battery indicator with cylindrical 3D appearance.
/// Glass body with diffuse reflections, cylindrical fill bar,
/// metallic terminal cap, and status badge overlay.
/// </summary>
internal class BatteryIndicatorControl : Control
{
    // ── Styled properties ────────────────────────────────────────

    public static readonly StyledProperty<double> PercentageProperty =
        AvaloniaProperty.Register<BatteryIndicatorControl, double>(nameof(Percentage), 50);

    public static readonly StyledProperty<bool> IsChargingProperty =
        AvaloniaProperty.Register<BatteryIndicatorControl, bool>(nameof(IsCharging));

    static BatteryIndicatorControl()
    {
        AffectsRender<BatteryIndicatorControl>(PercentageProperty, IsChargingProperty);
    }

    public double Percentage
    {
        get => GetValue(PercentageProperty);
        set => SetValue(PercentageProperty, value);
    }

    public bool IsCharging
    {
        get => GetValue(IsChargingProperty);
        set => SetValue(IsChargingProperty, value);
    }

    // ── Lifecycle ────────────────────────────────────────────────

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        ActualThemeVariantChanged += OnThemeChanged;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        ActualThemeVariantChanged -= OnThemeChanged;
        base.OnDetachedFromVisualTree(e);
    }

    private void OnThemeChanged(object? sender, EventArgs e) => InvalidateVisual();

    // ── Theme ────────────────────────────────────────────────────

    private bool IsDark => ActualThemeVariant == ThemeVariant.Dark;
    private ThemePalette Palette => IsDark ? DarkPalette : LightPalette;

    // ── Render ───────────────────────────────────────────────────

    public override void Render(DrawingContext context)
    {
        var w = Bounds.Width;
        var h = Bounds.Height;
        if (w <= 0 || h <= 0) return;

        var pct = Math.Clamp(Percentage, 0, 100) / 100.0;
        var p = Palette;

        var badgeRadius = h * 0.18;
        var batteryH = h - badgeRadius * 0.50;

        // Proportional layout
        var termW = w * 0.050;
        var termGap = w * 0.008;
        var bodyW = w - termW - termGap;
        var cornerR = batteryH * 0.22; // cylindrical roundness
        var inset = Math.Max(2, batteryH * 0.075);

        var bodyRect = new Rect(0, 0, bodyW, batteryH);
        var innerRect = bodyRect.Deflate(inset);

        // Draw layers back-to-front
        DrawAmbientGlow(context, w, h);
        DrawGlassBody(context, bodyRect, cornerR, p);
        DrawInnerWell(context, innerRect, cornerR * 0.65, p);
        DrawFill(context, innerRect, cornerR * 0.65, pct);
        DrawGlassReflections(context, bodyRect, cornerR);
        DrawTerminalCap(context, bodyW + termGap, batteryH, termW, p);
        DrawStatusBadge(context, bodyRect, badgeRadius, p);
    }

    // ── Layer 0: Ambient glow ────────────────────────────────────

    private void DrawAmbientGlow(DrawingContext ctx, double w, double h)
    {
        var color = IsCharging ? AppGreen : GetFillColor(Percentage);
        var alpha = (byte)(IsDark ? 25 : 16);

        var cx = w * 0.47;
        var cy = h * 0.5;
        var radius = Math.Max(w, h) * 2.0;

        var brush = new RadialGradientBrush
        {
            Center = new RelativePoint(0.5, 0.5, RelativeUnit.Relative),
            GradientOrigin = new RelativePoint(0.5, 0.5, RelativeUnit.Relative),
            GradientStops = new GradientStops
            {
                new(Color.FromArgb(alpha, color.R, color.G, color.B), 0.0),
                new(Color.FromArgb((byte)(alpha * 0.5), color.R, color.G, color.B), 0.35),
                new(Color.FromArgb(0, color.R, color.G, color.B), 0.85),
            }
        };

        ctx.DrawRectangle(brush, null,
            new Rect(cx - radius, cy - radius, radius * 2, radius * 2));
    }

    // ── Layer 1: Glass cylinder body ─────────────────────────────
    //
    // Simulates a horizontal glass cylinder using vertical gradients:
    // bright specular at top → transparent mid → subtle reflected light at bottom.

    private static void DrawGlassBody(DrawingContext ctx, Rect rect, double cornerR, ThemePalette p)
    {
        // Outer cylinder edge — subtle border
        var outerPen = new Pen(Vertical(
            (p.GlassEdgeTop, 0.0),
            (p.GlassEdgeMid, 0.5),
            (p.GlassEdgeBottom, 1.0)), 1.8);

        // Glass body fill — cylindrical shading with transparency
        var glassFill = Vertical(
            (p.GlassTop, 0.0),
            (p.GlassUpper, 0.15),
            (p.GlassMid, 0.45),
            (p.GlassLower, 0.75),
            (p.GlassBottom, 1.0));

        ctx.DrawRectangle(glassFill, outerPen, rect, cornerR, cornerR);

        // Diffuse interior glow — gives depth to the glass
        var diffuse = new RadialGradientBrush
        {
            Center = new RelativePoint(0.5, 0.35, RelativeUnit.Relative),
            GradientOrigin = new RelativePoint(0.5, 0.3, RelativeUnit.Relative),
            RadiusX = new RelativeScalar(0.7, RelativeUnit.Relative),
            RadiusY = new RelativeScalar(0.6, RelativeUnit.Relative),
            GradientStops = new GradientStops
            {
                new(White(p.DiffuseAlpha), 0.0),
                new(White((byte)(p.DiffuseAlpha * 0.3)), 0.5),
                new(White(0), 1.0),
            }
        };
        ctx.DrawRectangle(diffuse, null, rect, cornerR, cornerR);
    }

    // ── Layer 2: Inner well (recessed cylinder interior) ──────────

    private static void DrawInnerWell(DrawingContext ctx, Rect rect, double cornerR, ThemePalette p)
    {
        var bg = Vertical(
            (p.WellTop, 0.0),
            (p.WellMid, 0.4),
            (p.WellBottom, 1.0));

        ctx.DrawRectangle(bg, null, rect, cornerR, cornerR);

        // Top shadow — recessed edge
        var shadowRect = new Rect(rect.X, rect.Y, rect.Width, rect.Height * 0.15);
        var clip = new RectangleGeometry(rect, cornerR, cornerR);
        using (ctx.PushGeometryClip(clip))
        {
            ctx.DrawRectangle(Vertical(
                (Black(p.WellShadowAlpha), 0.0),
                (Black(0), 1.0)), null, shadowRect);
        }
    }

    // ── Layer 3: Cylindrical fill bar ────────────────────────────

    private void DrawFill(DrawingContext ctx, Rect inner, double cornerR, double pct)
    {
        var color = GetFillColor(Percentage);

        // Background tint across the entire well
        var tintClip = new RectangleGeometry(inner, cornerR, cornerR);
        ctx.DrawGeometry(new SolidColorBrush(Color.FromArgb(30, color.R, color.G, color.B)),
            null, tintClip);

        var fillW = inner.Width * pct;
        if (fillW < 1) return;

        var fillRect = new Rect(inner.X, inner.Y, fillW, inner.Height);
        var fillCornerR = Math.Min(cornerR, fillW * 0.5);

        // Cylindrical fill gradient: light top → saturated mid → dark bottom
        var fillBrush = Vertical(
            (Lighten(color, 0.42), 0.0),
            (Lighten(color, 0.20), 0.15),
            (color, 0.45),
            (Darken(color, 0.08), 0.72),
            (Darken(color, 0.22), 1.0));

        using (ctx.PushGeometryClip(tintClip))
        {
            ctx.DrawRectangle(fillBrush, null, fillRect, fillCornerR, fillCornerR);

            // Specular highlight on fill top
            var highlightH = Math.Max(1.5, inner.Height * 0.28);
            var highlightRect = new Rect(fillRect.X + 1, fillRect.Y, fillRect.Width - 2, highlightH);
            ctx.DrawRectangle(Vertical(
                (White(90), 0.0),
                (White(30), 0.5),
                (White(0), 1.0)), null, highlightRect, fillCornerR, fillCornerR);

            // Bottom shadow on fill
            var shadowH = Math.Max(1.5, inner.Height * 0.18);
            var shadowRect = new Rect(fillRect.X + 1, fillRect.Bottom - shadowH, fillRect.Width - 2, shadowH);
            ctx.DrawRectangle(Vertical(
                (Black(0), 0.0),
                (Black(40), 1.0)), null, shadowRect, fillCornerR, fillCornerR);

            // Left edge glow on fill (cylinder rim light)
            var edgeW = Math.Max(1.5, fillRect.Width * 0.06);
            ctx.DrawRectangle(Horizontal(
                (White(55), 0.0),
                (White(0), 1.0)), null, new Rect(fillRect.X, fillRect.Y, edgeW, fillRect.Height), fillCornerR, 0);
        }
    }

    // ── Layer 4: Glass reflections over entire body ───────────────

    private static void DrawGlassReflections(DrawingContext ctx, Rect body, double cornerR)
    {
        var clip = new RectangleGeometry(body, cornerR, cornerR);
        using var _ = ctx.PushGeometryClip(clip);

        var insetX = body.Width * 0.06;

        // Primary specular band — top third of cylinder
        var specularH = body.Height * 0.32;
        ctx.DrawRectangle(Vertical(
            (White(55), 0.0),
            (White(30), 0.35),
            (White(0), 1.0)), null, new Rect(body.X, body.Y, body.Width, specularH));

        // Thin bright specular line at top edge
        ctx.DrawRectangle(Horizontal(
            (White(0), 0.0),
            (White(80), 0.2),
            (White(100), 0.5),
            (White(80), 0.8),
            (White(0), 1.0)), null, new Rect(body.X + insetX, body.Y + body.Height * 0.08,
                          body.Width - insetX * 2, Math.Max(1.2, body.Height * 0.03)));

        // ── Reflective beams (horizontal light bands across the glass) ──

        // Upper beam — soft broad reflection sitting in the top-mid zone
        DrawLightBeam(ctx,
            new Rect(body.X + insetX, body.Y + body.Height * 0.14,
                     body.Width - insetX * 2, Math.Max(1.5, body.Height * 0.34)), 45, 60);

        // Lower shadow beam — darker band in the bottom-mid zone
        var shadowY = body.Y + body.Height * 0.68;
        var shadowH = Math.Max(2.0, body.Height * 0.10);
        DrawShadowBeam(ctx,
            new Rect(body.X + insetX * 1.5, shadowY,
                     body.Width - insetX * 3, shadowH), 10, 16);

        // Thin accent shadow line just below
        DrawShadowBeam(ctx,
            new Rect(body.X + insetX * 2, shadowY + shadowH + body.Height * 0.03,
                     body.Width - insetX * 4, Math.Max(1.0, body.Height * 0.035)), 6, 12);

        // Bottom reflected light — subtle upward glow
        var reflH = body.Height * 0.15;
        ctx.DrawRectangle(Vertical(
            (White(0), 0.0),
            (White(12), 0.5),
            (White(22), 1.0)), null, new Rect(body.X, body.Bottom - reflH, body.Width, reflH));
    }

    // ── Layer 5: Metallic terminal cap ───────────────────────────
    //
    // Small cylindrical nub with brushed-metal vertical gradient.

    private static void DrawTerminalCap(DrawingContext ctx, double x, double bodyH,
        double termW, ThemePalette p)
    {
        var termH = bodyH * 0.34;
        var termY = (bodyH - termH) / 2;
        var termRect = new Rect(x, termY, termW, termH);
        var termCornerR = Math.Min(termW * 0.35, termH * 0.25);

        // Metallic cylinder gradient
        var metalBrush = Vertical(
            (p.MetalTop, 0.0),
            (p.MetalHighlight, 0.12),
            (p.MetalUpper, 0.30),
            (p.MetalMid, 0.50),
            (p.MetalLower, 0.70),
            (p.MetalBottom, 1.0));

        var metalPen = new Pen(new SolidColorBrush(p.MetalEdge), 0.8);
        ctx.DrawRectangle(metalBrush, metalPen, termRect, termCornerR, termCornerR);

        // Specular highlight stripe
        var highlightW = termW * 0.5;
        var highlightRect = new Rect(x + (termW - highlightW) / 2, termY + 1, highlightW, termH - 2);
        ctx.DrawRectangle(Vertical(
            (White(50), 0.0),
            (White(20), 0.3),
            (White(0), 0.6),
            (White(8), 0.85),
            (White(18), 1.0)), null, highlightRect, termCornerR * 0.5, termCornerR * 0.5);
    }

    // ── Layer 6: Status badge ────────────────────────────────────

    private void DrawStatusBadge(DrawingContext ctx, Rect bodyRect, double radius, ThemePalette p)
    {
        var cx = bodyRect.Width * 0.5;
        var cy = bodyRect.Bottom - radius * 0.45;
        var shadowBrush = new SolidColorBrush(Black(p.BadgeShadowAlpha));
        var badgeColor = IsCharging ? AppGreen : GetFillColor(Percentage);
        const double shadowOff = 1.5;

        if (IsLowOrCritical)
        {
            DrawTriangle(ctx, cx, cy + shadowOff, radius + shadowOff, shadowBrush, null);
            DrawTriangleBadge(ctx, cx, cy, radius, badgeColor);
        }
        else
        {
            ctx.DrawEllipse(shadowBrush, null,
                new Point(cx, cy + shadowOff), radius + shadowOff, radius + shadowOff);
            DrawCircleBadge(ctx, cx, cy, radius, badgeColor);
        }
    }

    private static void DrawTriangle(DrawingContext ctx, double cx, double cy,
        double r, IBrush? fill, IPen? pen)
    {
        var triH = r * 2.0;
        var triW = triH * 1.15;
        var topY = cy - triH * 0.52;
        var botY = cy + triH * 0.48;

        var geo = new StreamGeometry();
        using (var c = geo.Open())
        {
            c.BeginFigure(new Point(cx, topY), true);
            c.LineTo(new Point(cx + triW / 2, botY));
            c.LineTo(new Point(cx - triW / 2, botY));
            c.EndFigure(true);
        }
        ctx.DrawGeometry(fill, pen, geo);
    }

    private void DrawCircleBadge(DrawingContext ctx, double cx, double cy, double r, Color color)
    {
        var pen = new Pen(new SolidColorBrush(White(200)), 1.5);
        ctx.DrawEllipse(new SolidColorBrush(color), pen, new Point(cx, cy), r, r);

        if (IsCharging)
            DrawBadgeIcon(ctx, cx, cy, r, BoltGeo, BoltGoldBrush);
        else
            DrawBadgeIcon(ctx, cx, cy, r, CheckGeo);
    }

    private void DrawTriangleBadge(DrawingContext ctx, double cx, double cy, double r, Color color)
    {
        var pen = new Pen(new SolidColorBrush(White(200)), 1.5)
            { LineJoin = PenLineJoin.Round };
        DrawTriangle(ctx, cx, cy, r, new SolidColorBrush(color), pen);

        if (IsCharging)
            DrawBadgeIcon(ctx, cx, cy, r, BoltGeo, BoltGoldBrush);
        else
            DrawBadgeIcon(ctx, cx, cy, r, ExclamationGeo);
    }

    // ── Badge icons (loaded from Icons.axaml resource dictionary) ─────

    private static Geometry? _boltGeo;
    private static Geometry? _checkGeo;
    private static Geometry? _exclamationGeo;

    private static Geometry GetBadgeIcon(string key)
    {
        if (Application.Current!.TryFindResource(key, out var res) && res is Geometry geo)
            return geo;
        return new StreamGeometry();
    }

    private static Geometry BoltGeo => _boltGeo ??= GetBadgeIcon("Icon.LightningFill");
    private static Geometry CheckGeo => _checkGeo ??= GetBadgeIcon("Icon.CheckFat");
    private static Geometry ExclamationGeo => _exclamationGeo ??= GetBadgeIcon("Icon.ExclamationMarkFill");

    /// <summary>
    /// Draws a pre-parsed icon geometry scaled and centered inside the badge.
    /// </summary>
    private static void DrawBadgeIcon(DrawingContext ctx, double cx, double cy, double r,
        Geometry geo, IBrush? brush = null)
    {
        var bounds = geo.Bounds;
        if (bounds.Width <= 0 || bounds.Height <= 0) return;

        var targetSize = r * 1.2;
        var scale = targetSize / Math.Max(bounds.Width, bounds.Height);
        var geoCx = bounds.X + bounds.Width / 2;
        var geoCy = bounds.Y + bounds.Height / 2;

        using (ctx.PushTransform(
            Matrix.CreateTranslation(-geoCx, -geoCy) *
            Matrix.CreateScale(scale, scale) *
            Matrix.CreateTranslation(cx, cy)))
        {
            ctx.DrawGeometry(brush ?? Brushes.White, null, geo);
        }
    }

    // ── State helpers ────────────────────────────────────────────

    private bool IsLowOrCritical => Percentage < 40 && !IsCharging;

    private static Color GetFillColor(double pct) => pct switch
    {
        >= 60 => AppGreen,
        >= 40 => BadgeBlue,
        >= 15 => BadgeAmber,
        _     => BadgeRed,
    };

    // ── Colors ───────────────────────────────────────────────────

    private static readonly Color AppGreen   = Color.FromRgb(44, 162, 60);
    private static readonly Color BadgeBlue  = Color.FromRgb(60, 130, 210);
    private static readonly Color BadgeAmber = Color.FromRgb(225, 168, 32);
    private static readonly Color BadgeRed   = Color.FromRgb(220, 55, 42);
    private static readonly SolidColorBrush BoltGoldBrush = new(Color.FromRgb(0xFF, 0xD7, 0x60));

    // ── Theme palettes ───────────────────────────────────────────

    private sealed record ThemePalette
    {
        // Glass body
        public required Color GlassTop, GlassUpper, GlassMid, GlassLower, GlassBottom;
        public required Color GlassEdgeTop, GlassEdgeMid, GlassEdgeBottom;
        public required byte DiffuseAlpha;
        // Inner well
        public required Color WellTop, WellMid, WellBottom;
        public required byte WellShadowAlpha;
        // Metallic terminal
        public required Color MetalTop, MetalHighlight, MetalUpper, MetalMid, MetalLower, MetalBottom;
        public required Color MetalEdge;
        // Badge
        public required byte BadgeShadowAlpha;
    }

    private static readonly ThemePalette DarkPalette = new()
    {
        // Glass: transparent-ish dark cylinder with subtle edges
        GlassTop    = Color.FromArgb(160, 75, 78, 88),
        GlassUpper  = Color.FromArgb(140, 58, 62, 72),
        GlassMid    = Color.FromArgb(130, 42, 46, 56),
        GlassLower  = Color.FromArgb(140, 50, 54, 64),
        GlassBottom = Color.FromArgb(155, 62, 66, 76),
        GlassEdgeTop    = Color.FromArgb(120, 140, 145, 160),
        GlassEdgeMid    = Color.FromArgb(80, 90, 95, 110),
        GlassEdgeBottom = Color.FromArgb(100, 110, 115, 130),
        DiffuseAlpha = 22,
        // Inner well: deep dark recess
        WellTop    = Color.FromRgb(14, 16, 24),
        WellMid    = Color.FromRgb(24, 27, 36),
        WellBottom = Color.FromRgb(20, 22, 30),
        WellShadowAlpha = 40,
        // Metal terminal: brushed steel
        MetalTop       = Color.FromRgb(155, 160, 172),
        MetalHighlight = Color.FromRgb(200, 205, 215),
        MetalUpper     = Color.FromRgb(170, 175, 185),
        MetalMid       = Color.FromRgb(130, 135, 145),
        MetalLower     = Color.FromRgb(110, 115, 125),
        MetalBottom    = Color.FromRgb(95, 100, 110),
        MetalEdge      = Color.FromArgb(120, 80, 85, 95),
        BadgeShadowAlpha = 45,
    };

    private static readonly ThemePalette LightPalette = new()
    {
        // Glass: bright translucent cylinder
        GlassTop    = Color.FromArgb(180, 235, 238, 244),
        GlassUpper  = Color.FromArgb(160, 220, 224, 232),
        GlassMid    = Color.FromArgb(145, 208, 212, 220),
        GlassLower  = Color.FromArgb(155, 215, 218, 226),
        GlassBottom = Color.FromArgb(170, 225, 228, 236),
        GlassEdgeTop    = Color.FromArgb(140, 195, 200, 210),
        GlassEdgeMid    = Color.FromArgb(100, 175, 180, 192),
        GlassEdgeBottom = Color.FromArgb(120, 185, 190, 200),
        DiffuseAlpha = 35,
        // Inner well: light recess
        WellTop    = Color.FromRgb(200, 204, 214),
        WellMid    = Color.FromRgb(218, 222, 230),
        WellBottom = Color.FromRgb(210, 214, 222),
        WellShadowAlpha = 20,
        // Metal terminal: polished chrome
        MetalTop       = Color.FromRgb(225, 228, 235),
        MetalHighlight = Color.FromRgb(248, 250, 255),
        MetalUpper     = Color.FromRgb(232, 235, 242),
        MetalMid       = Color.FromRgb(200, 204, 212),
        MetalLower     = Color.FromRgb(185, 190, 198),
        MetalBottom    = Color.FromRgb(172, 178, 186),
        MetalEdge      = Color.FromArgb(100, 160, 165, 178),
        BadgeShadowAlpha = 25,
    };
}
