// <copyright file="ExitGate.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Configuration;

/// <summary>
/// A gate which is the target of others.
/// </summary>
[Cloneable]
public partial class ExitGate : Gate
{
    /// <summary>Gets or sets the direction.</summary>
    public Direction Direction { get; set; }

    /// <summary>Gets or sets the map.</summary>
    [Required]
    public virtual GameMapDefinition? Map { get; set; }

    /// <summary>Gets or sets a value indicating whether the gate is a spawn gate.</summary>
    public bool IsSpawnGate { get; set; }

    /// <inheritdoc />
    public override string ToString() => $"{this.Map?.Name} @ {base.ToString()}";
}
