// <copyright file="WeightedValueTable.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Configuration;

/// <summary>
/// A table of weighted integer values used for random rolls (levels, option counts, socket counts).
/// </summary>
[Cloneable]
public partial class WeightedValueTable
{
    /// <summary>Gets or sets the name.</summary>
    public LocalizedString Name { get; set; }

    /// <summary>Gets or sets the description.</summary>
    public LocalizedString Description { get; set; }

    /// <summary>Gets the weighted entries.</summary>
    [MemberOfAggregate]
    public virtual ICollection<WeightedValue> Values { get; protected set; } = null!;

    /// <inheritdoc />
    public override string ToString() => this.Name.ToString() ?? string.Empty;
}
