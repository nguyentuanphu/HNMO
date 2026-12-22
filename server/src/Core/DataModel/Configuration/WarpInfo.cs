// <copyright file="WarpInfo.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Configuration;

/// <summary>
/// A warp to a gate.
/// </summary>
[Cloneable]
public partial class WarpInfo
{
    /// <summary>Gets or sets the index.</summary>
    public int Index { get; set; }

    /// <summary>Gets or sets the name.</summary>
    public LocalizedString Name { get; set; }

    /// <summary>Gets or sets the costs.</summary>
    public int Costs { get; set; }

    /// <summary>Gets or sets the level requirement.</summary>
    public int LevelRequirement { get; set; }

    /// <summary>Gets or sets the gate.</summary>
    [Required]
    public virtual ExitGate? Gate { get; set; }

    /// <inheritdoc />
    public override string? ToString() => this.Name.ToString();
}
