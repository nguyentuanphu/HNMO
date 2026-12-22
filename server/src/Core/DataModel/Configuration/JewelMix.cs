// <copyright file="JewelMix.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Configuration;

using HNMO.DataModel.Configuration.Items;

/// <summary>
/// A mix of jewels.
/// </summary>
[Cloneable]
public partial class JewelMix
{
    /// <summary>Gets or sets the number.</summary>
    public byte Number { get; set; }

    /// <summary>Gets or sets the single jewel.</summary>
    public virtual ItemDefinition? SingleJewel { get; set; }

    /// <summary>Gets or sets the mixed jewel.</summary>
    public virtual ItemDefinition? MixedJewel { get; set; }

    /// <inheritdoc />
    public override string ToString() => $"{this.SingleJewel?.Name} <> {this.MixedJewel?.Name}";
}
