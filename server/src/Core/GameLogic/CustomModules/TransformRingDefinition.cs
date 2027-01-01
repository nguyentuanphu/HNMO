// <copyright file="TransformRingDefinition.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CustomModules;

/// <summary>Safe-zone fun transformation ring definition carrying zero PvP advantage.</summary>
public sealed record TransformRingDefinition
{
    /// <summary>Gets the ring definition identifier.</summary>
    public string Id { get; init; } = string.Empty;

    /// <summary>Gets the item group.</summary>
    public byte ItemGroup { get; init; }

    /// <summary>Gets the item number.</summary>
    public short ItemNumber { get; init; }

    /// <summary>Gets the visual transformation skin ID.</summary>
    public int TransformSkinId { get; init; }

    /// <summary>Gets the transform duration in seconds (<c>0..3,600</c>).</summary>
    public int DurationSeconds { get; init; }

    /// <summary>Gets a value indicating whether the ring is restricted to safe zones.</summary>
    public bool SafeZoneOnly { get; init; } = true;

    /// <summary>Gets a value indicating whether the ring grants any PvP advantage (must always remain <c>false</c>).</summary>
    public bool HasPvpAdvantage { get; init; }
}
