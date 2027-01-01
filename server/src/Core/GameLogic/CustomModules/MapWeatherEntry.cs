// <copyright file="MapWeatherEntry.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CustomModules;

/// <summary>Per-map weather or festival visual setting.</summary>
public sealed record MapWeatherEntry
{
    /// <summary>Gets the target map number (<c>0..255</c>).</summary>
    public byte MapNumber { get; init; }

    /// <summary>Gets the weather or festival mode.</summary>
    public CustomWeatherMode Mode { get; init; }

    /// <summary>Gets the visual intensity (<c>0.1..1.0</c>).</summary>
    public double Intensity { get; init; } = 0.5;

    /// <summary>Gets the particle density percentage (<c>0..100</c>).</summary>
    public double ParticleDensityPercent { get; init; } = 50;

    /// <summary>Gets the transition duration in seconds (<c>0..300</c>).</summary>
    public double TransitionDurationSeconds { get; init; } = 10;

    /// <summary>Gets optional English festival label.</summary>
    public string? FestivalLabelEn { get; init; }

    /// <summary>Gets optional Vietnamese festival label.</summary>
    public string? FestivalLabelVi { get; init; }
}
