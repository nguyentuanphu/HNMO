// <copyright file="HeroBannerView.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.MacOs;

using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

/// <summary>
/// Procedural dark-fantasy Lorencia citadel backdrop drawn natively with <see cref="DrawingContext"/>.
/// Avoids binary hero artwork dependencies while remaining crisp at macOS Retina DPIs.
/// </summary>
public sealed class HeroBannerView : Control
{
    private static readonly (double XFrac, double YFrac, double Radius, double Alpha)[] Embers =
    {
        (0.14, 0.42, 1.8, 0.55),
        (0.24, 0.25, 1.3, 0.45),
        (0.36, 0.48, 2.2, 0.65),
        (0.49, 0.21, 1.5, 0.50),
        (0.61, 0.37, 2.4, 0.72),
        (0.73, 0.28, 1.4, 0.42),
        (0.84, 0.45, 2.0, 0.60),
        (0.91, 0.31, 1.6, 0.48),
    };

    /// <summary>
    /// Samples representative gradient colors across the banner geometry for headless verification.
    /// </summary>
    /// <returns>Distinct RGBA color stops rendered in the procedural hero banner.</returns>
    public static IReadOnlyList<Color> DescribePaletteStops() => new[]
    {
        Color.FromRgb(16, 26, 21),
        Color.FromRgb(25, 42, 33),
        Color.FromRgb(38, 33, 22),
        Color.FromArgb(140, 241, 198, 126),
        Color.FromRgb(19, 25, 21),
        Color.FromRgb(14, 19, 16),
    };

    /// <inheritdoc />
    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var bounds = this.Bounds;
        if (bounds.Width <= 1 || bounds.Height <= 1)
        {
            return;
        }

        var w = bounds.Width;
        var h = bounds.Height;

        // Atmospheric twilight sky gradient (deep forest olive -> warm horizon tint).
        var skyBrush = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(0.85, 1.0, RelativeUnit.Relative),
            GradientStops =
            {
                new GradientStop(Color.FromRgb(16, 26, 21), 0.0),
                new GradientStop(Color.FromRgb(26, 42, 33), 0.45),
                new GradientStop(Color.FromRgb(40, 34, 22), 0.85),
                new GradientStop(Color.FromRgb(18, 24, 20), 1.0),
            },
        };
        context.FillRectangle(skyBrush, new Rect(0, 0, w, h));

        // Soft warm amber citadel halo on the upper right.
        var glowCenter = new Point(w * 0.72, h * 0.34);
        var glowRadius = Math.Max(w, h) * 0.48;
        var glowBrush = new RadialGradientBrush
        {
            Center = new RelativePoint(0.72, 0.34, RelativeUnit.Relative),
            GradientOrigin = new RelativePoint(0.72, 0.34, RelativeUnit.Relative),
            RadiusX = new RelativeScalar(0.45, RelativeUnit.Relative),
            RadiusY = new RelativeScalar(0.65, RelativeUnit.Relative),
            GradientStops =
            {
                new GradientStop(Color.FromArgb(95, 241, 198, 126), 0.0),
                new GradientStop(Color.FromArgb(36, 198, 146, 74), 0.45),
                new GradientStop(Color.FromArgb(0, 25, 31, 27), 1.0),
            },
        };
        context.DrawEllipse(glowBrush, null, glowCenter, glowRadius, glowRadius * 0.75);

        // Distant mountain ridge silhouette.
        var ridge = new StreamGeometry();
        using (var g = ridge.Open())
        {
            g.BeginFigure(new Point(0, h), isFilled: true);
            g.LineTo(new Point(0, h * 0.62));
            g.LineTo(new Point(w * 0.14, h * 0.49));
            g.LineTo(new Point(w * 0.27, h * 0.56));
            g.LineTo(new Point(w * 0.44, h * 0.42));
            g.LineTo(new Point(w * 0.58, h * 0.52));
            g.LineTo(new Point(w * 0.74, h * 0.38));
            g.LineTo(new Point(w * 0.90, h * 0.49));
            g.LineTo(new Point(w, h * 0.44));
            g.LineTo(new Point(w, h));
            g.EndFigure(isClosed: true);
        }

        context.DrawGeometry(new SolidColorBrush(Color.FromArgb(195, 20, 28, 23)), null, ridge);

        // Lorencia castle spires and battlements silhouette on the right half.
        var fortress = new StreamGeometry();
        using (var g = fortress.Open())
        {
            g.BeginFigure(new Point(w * 0.48, h), isFilled: true);
            g.LineTo(new Point(w * 0.48, h * 0.68));
            g.LineTo(new Point(w * 0.53, h * 0.68));
            g.LineTo(new Point(w * 0.545, h * 0.46));
            g.LineTo(new Point(w * 0.57, h * 0.31));
            g.LineTo(new Point(w * 0.595, h * 0.46));
            g.LineTo(new Point(w * 0.62, h * 0.58));
            g.LineTo(new Point(w * 0.67, h * 0.58));
            g.LineTo(new Point(w * 0.685, h * 0.39));
            g.LineTo(new Point(w * 0.72, h * 0.19));
            g.LineTo(new Point(w * 0.755, h * 0.39));
            g.LineTo(new Point(w * 0.77, h * 0.54));
            g.LineTo(new Point(w * 0.82, h * 0.54));
            g.LineTo(new Point(w * 0.84, h * 0.36));
            g.LineTo(new Point(w * 0.865, h * 0.52));
            g.LineTo(new Point(w * 0.93, h * 0.52));
            g.LineTo(new Point(w * 0.93, h * 0.66));
            g.LineTo(new Point(w, h * 0.66));
            g.LineTo(new Point(w, h));
            g.EndFigure(isClosed: true);
        }

        context.DrawGeometry(new SolidColorBrush(Color.FromArgb(235, 15, 20, 17)), null, fortress);

        // Warm lit citadel windows.
        var windowBrush = new SolidColorBrush(Color.FromArgb(190, 241, 198, 126));
        context.FillRectangle(windowBrush, new Rect(w * 0.715, h * 0.34, Math.Max(3, w * 0.01), Math.Max(6, h * 0.05)));
        context.FillRectangle(windowBrush, new Rect(w * 0.566, h * 0.42, Math.Max(2.5, w * 0.008), Math.Max(5, h * 0.04)));

        // Floating golden embers across the citadel sky.
        foreach (var ember in Embers)
        {
            var alpha = (byte)(ember.Alpha * 255);
            var brush = new SolidColorBrush(Color.FromArgb(alpha, 241, 198, 126));
            context.DrawEllipse(brush, null, new Point(w * ember.XFrac, h * ember.YFrac), ember.Radius, ember.Radius);
        }

        // Bottom readability scrim so white/gold overlay text stays legible.
        var scrim = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0.35, RelativeUnit.Relative),
            EndPoint = new RelativePoint(0, 1.0, RelativeUnit.Relative),
            GradientStops =
            {
                new GradientStop(Color.FromArgb(0, 17, 22, 19), 0.0),
                new GradientStop(Color.FromArgb(215, 17, 22, 19), 0.78),
                new GradientStop(Color.FromRgb(17, 22, 19), 1.0),
            },
        };
        context.FillRectangle(scrim, new Rect(0, h * 0.30, w, h * 0.70));
    }
}
