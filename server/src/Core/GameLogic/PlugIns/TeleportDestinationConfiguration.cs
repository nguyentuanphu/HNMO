// <copyright file="TeleportDestinationConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

/// <summary>A warp destination entry for <see cref="TeleportNpcConfiguration"/>.</summary>
public class TeleportDestinationConfiguration
{
    /// <summary>Gets or sets the unique destination identifier.</summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether the destination is enabled.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Gets or sets the English destination label.</summary>
    public string NameEn { get; set; } = string.Empty;

    /// <summary>Gets or sets the Vietnamese destination label.</summary>
    public string NameVi { get; set; } = string.Empty;

    /// <summary>Gets or sets the target map number.</summary>
    public ushort MapNumber { get; set; }

    /// <summary>Gets or sets the target X coordinate.</summary>
    public byte TargetX { get; set; }

    /// <summary>Gets or sets the target Y coordinate.</summary>
    public byte TargetY { get; set; }

    /// <summary>Gets or sets the minimum level required (0 for no minimum).</summary>
    public int MinLevel { get; set; } = 1;

    /// <summary>Gets or sets the maximum level allowed (0 for unlimited).</summary>
    public int MaxLevel { get; set; }

    /// <summary>Gets or sets the minimum reset count required.</summary>
    public int MinResets { get; set; }

    /// <summary>Gets or sets the Zen cost for warping.</summary>
    public int ZenCost { get; set; }

    /// <summary>Gets or sets a value indicating whether only VIP players may use this warp.</summary>
    public bool VipOnly { get; set; }

    /// <summary>Gets or sets a value indicating whether player killers may use this warp.</summary>
    public bool AllowPk { get; set; } = true;
}
