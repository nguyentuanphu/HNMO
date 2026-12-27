// <copyright file="MapSpawnEntry.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared;

/// <summary>Exported monster spawn entry (§3.3).</summary>
public sealed class MapSpawnEntry
{
    /// <summary>Gets or sets the spawn ID.</summary>
    public Guid Id { get; set; }

    /// <summary>Gets or sets the left X coordinate.</summary>
    public byte X1 { get; set; }

    /// <summary>Gets or sets the top Y coordinate.</summary>
    public byte Y1 { get; set; }

    /// <summary>Gets or sets the right X coordinate.</summary>
    public byte X2 { get; set; }

    /// <summary>Gets or sets the bottom Y coordinate.</summary>
    public byte Y2 { get; set; }

    /// <summary>Gets or sets the facing direction.</summary>
    public int Direction { get; set; }

    /// <summary>Gets or sets the spawn quantity.</summary>
    public short Quantity { get; set; }

    /// <summary>Gets or sets the spawn trigger.</summary>
    public int SpawnTrigger { get; set; }

    /// <summary>Gets or sets the wave number.</summary>
    public byte WaveNumber { get; set; }

    /// <summary>Gets or sets the optional maximum health override.</summary>
    public int? MaximumHealthOverride { get; set; }

    /// <summary>Gets or sets the monster definition number.</summary>
    public int MonsterNumber { get; set; }
}
