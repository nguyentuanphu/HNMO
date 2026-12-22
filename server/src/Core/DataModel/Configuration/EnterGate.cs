// <copyright file="EnterGate.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Configuration;

using HNMO.DataModel.Properties;

/// <summary>
/// A gate which leads to another gate.
/// </summary>
[Cloneable]
public partial class EnterGate : Gate
{
    /// <summary>Gets or sets the target gate.</summary>
    [Required]
    public virtual ExitGate? TargetGate { get; set; }

    /// <summary>Gets or sets the level requirement.</summary>
    public short LevelRequirement { get; set; }

    /// <summary>Gets or sets the number.</summary>
    public short Number { get; set; }

    /// <inheritdoc />
    public override string ToString() => string.Format(Resources.EnterGateSummary, base.ToString(), this.Number, this.LevelRequirement, this.TargetGate);
}
