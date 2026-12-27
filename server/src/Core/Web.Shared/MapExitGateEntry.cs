// <copyright file="MapExitGateEntry.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared;

/// <summary>Exported exit gate entry (§3.3).</summary>
public sealed class MapExitGateEntry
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

    /// <summary>Gets or sets the direction.</summary>
    public int Direction { get; set; }

    /// <summary>Gets or sets a value indicating whether this gate is a spawn gate.</summary>
    public bool IsSpawnGate { get; set; }
}
