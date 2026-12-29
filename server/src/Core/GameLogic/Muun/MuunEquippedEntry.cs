// <copyright file="MuunEquippedEntry.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Muun;

/// <summary>Represents an equipped Muun companion tracked in character state while its item stays in the bag.</summary>
public sealed class MuunEquippedEntry
{
    /// <summary>Gets or sets the active Muun slot index (<c>0</c> primary, <c>1</c> secondary).</summary>
    public int Slot { get; set; }

    /// <summary>Gets or sets the bag inventory slot holding the Muun item (<c>12..203</c>).</summary>
    public byte InventorySlot { get; set; }

    /// <summary>Gets or sets the unique serial of the equipped Muun item.</summary>
    public Guid ItemSerial { get; set; }

    /// <summary>Gets or sets the item group.</summary>
    public byte Group { get; set; }

    /// <summary>Gets or sets the item number.</summary>
    public short Number { get; set; }

    /// <summary>Gets or sets the Muun level.</summary>
    public int Level { get; set; }

    /// <summary>Gets or sets the Muun evolution stage.</summary>
    public int EvolutionStage { get; set; }

    /// <summary>Gets or sets the display name of the Muun.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Gets or sets the optional attack skill number granted while this Muun is active.</summary>
    public short? AttackSkillNumber { get; set; }

    /// <summary>Gets or sets the optional UTC expiry timestamp of the Muun item.</summary>
    public DateTime? ExpiresAtUtc { get; set; }
}
