// <copyright file="CustomModuleClientWeatherSlice.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CustomModules;

/// <summary>Sanitized client-facing per-map weather and festival setting.</summary>
public sealed record CustomModuleClientWeatherSlice
{
    /// <summary>Gets the map number.</summary>
    public byte MapNumber { get; init; }

    /// <summary>Gets the weather/festival mode.</summary>
    public CustomWeatherMode Mode { get; init; }

    /// <summary>Gets the clamped intensity (<c>0.0..1.0</c>).</summary>
    public double Intensity { get; init; }

    /// <summary>Gets the clamped particle density percentage (<c>0..100</c>).</summary>
    public double ParticleDensityPercent { get; init; }

    /// <summary>Gets the clamped transition duration in seconds (<c>0..300</c>).</summary>
    public double TransitionDurationSeconds { get; init; }

    /// <summary>Gets the optional sanitized English festival label.</summary>
    public string? LabelEn { get; init; }

    /// <summary>Gets the optional sanitized Vietnamese festival label.</summary>
    public string? LabelVi { get; init; }
}
