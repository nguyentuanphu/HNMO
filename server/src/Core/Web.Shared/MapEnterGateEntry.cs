// <copyright file="MapEnterGateEntry.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared;

/// <summary>Exported enter gate entry (§3.3).</summary>
public sealed class MapEnterGateEntry
{
    /// <summary>Gets or sets the gate ID.</summary>
    public Guid Id { get; set; }

    /// <summary>Gets or sets the left X coordinate.</summary>
    public byte X1 { get; set; }

    /// <summary>Gets or sets the top Y coordinate.</summary>
    public byte Y1 { get; set; }

    /// <summary>Gets or sets the right X coordinate.</summary>
    public byte X2 { get; set; }

    /// <summary>Gets or sets the bottom Y coordinate.</summary>
    public byte Y2 { get; set; }

    /// <summary>Gets or sets the level requirement.</summary>
    public short LevelRequirement { get; set; }

    /// <summary>Gets or sets the gate number.</summary>
    public short Number { get; set; }

    /// <summary>Gets or sets the target exit gate ID.</summary>
    public Guid? TargetGateId { get; set; }
}
