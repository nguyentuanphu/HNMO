// <copyright file="HeroBannerRenderer.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher;

using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.Versioning;

/// <summary>
/// Renders procedural GDI+ MU Online dark-fantasy hero banner artwork without requiring
/// any committed binary image asset on disk or in embedded resources.
/// </summary>
[SupportedOSPlatform("windows")]
internal static class HeroBannerRenderer
{
    private static readonly Color NightTopLeft = Color.FromArgb(11, 17, 14);
    private static readonly Color NightMid = Color.FromArgb(22, 34, 26);
    private static readonly Color NightBottomRight = Color.FromArgb(13, 19, 16);
    private static readonly Color RidgeBack = Color.FromArgb(150, 14, 22, 18);
    private static readonly Color RidgeFront = Color.FromArgb(205, 10, 15, 12);
    private static readonly Color ArcaneGoldGlow = Color.FromArgb(84, 218, 170, 74);
    private static readonly Color EmberCore = Color.FromArgb(165, 241, 198, 126);
    private static readonly Color EmberHalo = Color.FromArgb(44, 241, 198, 126);

    /// <summary>
    /// Draws the procedural atmospheric dark-fantasy hero artwork and readability scrim inside <paramref name="bounds"/>.
    /// </summary>
    /// <param name="graphics">Target GDI+ graphics surface.</param>
    /// <param name="bounds">Destination rectangle in pixels.</param>
    /// <param name="borderColor">Outer hairline border color.</param>
    public static void Paint(Graphics graphics, Rectangle bounds, Color borderColor)
    {
        ArgumentNullException.ThrowIfNull(graphics);
        if (bounds.Width <= 1 || bounds.Height <= 1)
        {
            return;
        }

        var prevSmoothing = graphics.SmoothingMode;
        var prevClip = graphics.ClipBounds;
        try
        {
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            graphics.SetClip(bounds);

            DrawSkyBackdrop(graphics, bounds);
            DrawArcaneHorizonGlow(graphics, bounds);
            DrawDistantRidgesAndCitadel(graphics, bounds);
            DrawArcaneCrestAndEmbers(graphics, bounds);
            DrawReadabilityScrim(graphics, bounds);
            DrawFrameBorder(graphics, bounds, borderColor);
        }
        finally
        {
            graphics.SmoothingMode = prevSmoothing;
            graphics.SetClip(prevClip);
        }
    }

    private static void DrawSkyBackdrop(Graphics g, Rectangle bounds)
    {
        using var skyBrush = new LinearGradientBrush(bounds, NightTopLeft, NightBottomRight, 18F);
        var blend = new ColorBlend(3)
        {
            Colors = new[] { NightTopLeft, NightMid, NightBottomRight },
            Positions = new[] { 0F, 0.52F, 1F },
        };
        skyBrush.InterpolationColors = blend;
        g.FillRectangle(skyBrush, bounds);
    }

    private static void DrawArcaneHorizonGlow(Graphics g, Rectangle bounds)
    {
        var glowCenterX = bounds.Left + (bounds.Width * 0.78F);
        var glowCenterY = bounds.Top + (bounds.Height * 0.56F);
        var rx = Math.Max(40F, bounds.Width * 0.42F);
        var ry = Math.Max(30F, bounds.Height * 0.95F);
        var ellipseRect = new RectangleF(glowCenterX - rx, glowCenterY - ry, rx * 2F, ry * 2F);

        using var path = new GraphicsPath();
        path.AddEllipse(ellipseRect);
        using var radial = new PathGradientBrush(path)
        {
            CenterColor = ArcaneGoldGlow,
            SurroundColors = new[] { Color.FromArgb(0, 22, 34, 26) },
        };
        g.FillEllipse(radial, ellipseRect);
    }

    private static void DrawDistantRidgesAndCitadel(Graphics g, Rectangle bounds)
    {
        float w = bounds.Width;
        float h = bounds.Height;
        float l = bounds.Left;
        float t = bounds.Top;
        float b = bounds.Bottom;

        using var backMountain = new GraphicsPath();
        backMountain.AddPolygon(new PointF[]
        {
            new(l, b),
            new(l + (w * 0.16F), t + (h * 0.76F)),
            new(l + (w * 0.34F), t + (h * 0.62F)),
            new(l + (w * 0.50F), t + (h * 0.72F)),
            new(l + (w * 0.64F), t + (h * 0.42F)),
            new(l + (w * 0.78F), t + (h * 0.34F)),
            new(l + (w * 0.91F), t + (h * 0.52F)),
            new(bounds.Right, t + (h * 0.46F)),
            new(bounds.Right, b),
        });
        using (var backBrush = new SolidBrush(RidgeBack))
        {
            g.FillPath(backBrush, backMountain);
        }

        // MU dark-fantasy gothic fortress silhouette anchored cleanly on the right horizon.
        using var spirePath = new GraphicsPath();
        spirePath.AddPolygon(new PointF[]
        {
            new(l + (w * 0.44F), b),
            new(l + (w * 0.56F), t + (h * 0.78F)),
            new(l + (w * 0.62F), t + (h * 0.68F)),
            new(l + (w * 0.635F), t + (h * 0.36F)),
            new(l + (w * 0.65F), t + (h * 0.22F)),
            new(l + (w * 0.665F), t + (h * 0.36F)),
            new(l + (w * 0.685F), t + (h * 0.60F)),
            new(l + (w * 0.735F), t + (h * 0.58F)),
            new(l + (w * 0.755F), t + (h * 0.15F)),
            new(l + (w * 0.775F), t + (h * 0.06F)),
            new(l + (w * 0.795F), t + (h * 0.15F)),
            new(l + (w * 0.815F), t + (h * 0.56F)),
            new(l + (w * 0.855F), t + (h * 0.54F)),
            new(l + (w * 0.870F), t + (h * 0.26F)),
            new(l + (w * 0.885F), t + (h * 0.16F)),
            new(l + (w * 0.900F), t + (h * 0.26F)),
            new(l + (w * 0.920F), t + (h * 0.64F)),
            new(bounds.Right, t + (h * 0.58F)),
            new(bounds.Right, b),
        });
        using var spireBrush = new SolidBrush(RidgeFront);
        g.FillPath(spireBrush, spirePath);
    }

    private static void DrawArcaneCrestAndEmbers(Graphics g, Rectangle bounds)
    {
        var crestX = bounds.Left + (bounds.Width * 0.775F);
        var crestY = bounds.Top + (bounds.Height * 0.44F);
        var radiusOuter = Math.Clamp(bounds.Height * 0.36F, 16F, 72F);
        var radiusInner = radiusOuter * 0.66F;

        using (var ringPen = new Pen(Color.FromArgb(46, 241, 198, 126), 1.25F))
        {
            g.DrawEllipse(ringPen, crestX - radiusOuter, crestY - radiusOuter, radiusOuter * 2F, radiusOuter * 2F);
        }

        using (var innerPen = new Pen(Color.FromArgb(30, 241, 198, 126), 1F))
        {
            g.DrawEllipse(innerPen, crestX - radiusInner, crestY - radiusInner, radiusInner * 2F, radiusInner * 2F);
            var diamond = new PointF[]
            {
                new(crestX, crestY - (radiusOuter * 0.92F)),
                new(crestX + (radiusOuter * 0.92F), crestY),
                new(crestX, crestY + (radiusOuter * 0.92F)),
                new(crestX - (radiusOuter * 0.92F), crestY),
            };
            g.DrawPolygon(innerPen, diamond);
        }

        // Deterministic ember motes rising across the right twilight atmosphere.
        var rng = new Random(0x4D55097D);
        for (var i = 0; i < 24; i++)
        {
            var px = bounds.Left + (bounds.Width * (0.42F + ((float)rng.NextDouble() * 0.56F)));
            var py = bounds.Top + (bounds.Height * (0.10F + ((float)rng.NextDouble() * 0.80F)));
            var r = 1.1F + ((float)rng.NextDouble() * 1.8F);

            using var haloBrush = new SolidBrush(EmberHalo);
            g.FillEllipse(haloBrush, px - (r * 2F), py - (r * 2F), r * 4F, r * 4F);

            using var coreBrush = new SolidBrush(EmberCore);
            g.FillEllipse(coreBrush, px - r, py - r, r * 2F, r * 2F);
        }
    }

    private static void DrawReadabilityScrim(Graphics g, Rectangle bounds)
    {
        using var scrimBrush = new LinearGradientBrush(bounds, Color.FromArgb(242, 16, 22, 18), Color.FromArgb(72, 16, 22, 18), 0F);
        var blend = new ColorBlend(3)
        {
            Colors = new[]
            {
                Color.FromArgb(242, 16, 22, 18),
                Color.FromArgb(182, 16, 22, 18),
                Color.FromArgb(72, 16, 22, 18),
            },
            Positions = new[] { 0F, 0.48F, 1F },
        };
        scrimBrush.InterpolationColors = blend;
        g.FillRectangle(scrimBrush, bounds);
    }

    private static void DrawFrameBorder(Graphics g, Rectangle bounds, Color borderColor)
    {
        using var goldTrim = new Pen(Color.FromArgb(40, 241, 198, 126), 1F);
        g.DrawLine(goldTrim, 1, 1, bounds.Width - 2, 1);

        using var pen = new Pen(borderColor, 1);
        g.DrawRectangle(pen, 0, 0, bounds.Width - 1, bounds.Height - 1);
    }
}
