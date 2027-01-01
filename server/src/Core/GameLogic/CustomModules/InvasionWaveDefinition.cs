// <copyright file="InvasionWaveDefinition.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CustomModules;

/// <summary>Server-only custom monster invasion wave definition.</summary>
public sealed record InvasionWaveDefinition
{
    /// <summary>Gets the wave identifier.</summary>
    public string Id { get; init; } = string.Empty;

    /// <summary>Gets the monster definition number.</summary>
    public short MonsterNumber { get; init; }

    /// <summary>Gets the visual scale multiplier (<c>1.0..2.0</c>).</summary>
    public double Scale { get; init; } = 1.0;

    /// <summary>Gets the HP multiplier (<c>0.5..20.0</c>).</summary>
    public double HpMultiplier { get; init; } = 1.0;

    /// <summary>Gets the damage multiplier (<c>0.5..10.0</c>).</summary>
    public double DamageMultiplier { get; init; } = 1.0;

    /// <summary>Gets the wave spawn count (<c>1..30</c>).</summary>
    public int SpawnCount { get; init; } = 1;

    /// <summary>Gets the respawn interval in seconds (<c>10..86,400</c>).</summary>
    public int RespawnSeconds { get; init; } = 3_600;

    /// <summary>Gets the target map number (<c>0..255</c>; <c>0..16</c> in Classic).</summary>
    public byte MapNumber { get; init; }

    /// <summary>Gets the center X coordinate (<c>0..255</c>).</summary>
    public byte X { get; init; }

    /// <summary>Gets the center Y coordinate (<c>0..255</c>).</summary>
    public byte Y { get; init; }

    /// <summary>Gets the spawn radius (<c>0..30</c>).</summary>
    public byte Radius { get; init; }

    /// <summary>Gets optional English invasion notice (up to 160 characters).</summary>
    public string? AnnouncementEn { get; init; }

    /// <summary>Gets optional Vietnamese invasion notice (up to 160 characters).</summary>
    public string? AnnouncementVi { get; init; }

    /// <summary>Gets the maximum drops allowed per kill (<c>0..10</c>).</summary>
    public int MaxDropsPerKill { get; init; }

    /// <summary>Gets the allowlisted non-currency item drop rules.</summary>
    public IReadOnlyList<InvasionDropRule> Drops { get; init; } = [];
}
