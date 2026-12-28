// <copyright file="OnlinePlayerChart.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Components;

using System.Globalization;
using HNMO.Web.AdminPanel.Services;

/// <summary>Builds SVG polyline and area coordinates for the 24h online player chart (§5.1).</summary>
public static class OnlinePlayerChart
{
    /// <summary>Chart viewport width in pixels.</summary>
    public const double Width = 600;

    /// <summary>Chart viewport height in pixels.</summary>
    public const double Height = 160;

    /// <summary>Time window duration (24 hours).</summary>
    public static readonly TimeSpan Window = TimeSpan.FromHours(24);

    /// <summary>Builds SVG point strings for <paramref name="samples"/> relative to <paramref name="nowUtc"/>.</summary>
    /// <param name="samples">The recorded samples.</param>
    /// <param name="nowUtc">The current UTC timestamp.</param>
    /// <returns>The chart data, or <c>null</c> if fewer than 2 visible samples fall in the 24h window.</returns>
    public static ChartData? Build(IReadOnlyList<OnlinePlayerSample> samples, DateTime nowUtc)
    {
        ArgumentNullException.ThrowIfNull(samples);

        var windowStart = nowUtc - Window;
        var visible = samples.Where(s => s.Timestamp >= windowStart).OrderBy(s => s.Timestamp).ToList();
        if (visible.Count < 2)
        {
            return null;
        }

        var peak = visible.Max(s => s.Count);
        var low = visible.Min(s => s.Count);
        var scale = Math.Max(peak, 10) * 1.1;

        var coords = new List<(string X, string Y)>(visible.Count);
        foreach (var sample in visible)
        {
            var xVal = ((sample.Timestamp - windowStart).TotalSeconds / Window.TotalSeconds) * Width;
            var yVal = Height - ((sample.Count / scale) * Height);
            coords.Add((
                xVal.ToString("0.#", CultureInfo.InvariantCulture),
                yVal.ToString("0.#", CultureInfo.InvariantCulture)));
        }

        var polyline = string.Join(" ", coords.Select(p => $"{p.X},{p.Y}"));
        var heightStr = Height.ToString("0.#", CultureInfo.InvariantCulture);
        var area = $"{coords[0].X},{heightStr} {polyline} {coords[^1].X},{heightStr}";
        return new ChartData(polyline, area, peak, low);
    }

    /// <summary>Computed SVG points and bounds for <see cref="OnlinePlayerChart"/>.</summary>
    /// <param name="PolylinePoints">The polyline <c>points</c> attribute.</param>
    /// <param name="AreaPoints">The area polygon <c>points</c> attribute.</param>
    /// <param name="Peak">The peak player count in the window.</param>
    /// <param name="Low">The minimum player count in the window.</param>
    public sealed record ChartData(string PolylinePoints, string AreaPoints, int Peak, int Low);
}
