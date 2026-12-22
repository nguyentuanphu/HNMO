// <copyright file="DuelArea.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Configuration;

/// <summary>
/// An area for duels.
/// </summary>
[Cloneable]
public partial class DuelArea
{
    /// <summary>Gets or sets the index.</summary>
    public short Index { get; set; }

    /// <summary>Gets or sets the gate of the first player.</summary>
    public virtual ExitGate? FirstPlayerGate { get; set; }

    /// <summary>Gets or sets the gate of the second player.</summary>
    public virtual ExitGate? SecondPlayerGate { get; set; }

    /// <summary>Gets or sets the gate of the spectators.</summary>
    public virtual ExitGate? SpectatorsGate { get; set; }

    /// <inheritdoc />
    public override string ToString() => $"{this.Index} - {this.FirstPlayerGate} - {this.SecondPlayerGate}";
}
