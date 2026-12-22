// <copyright file="CombinationBonusRequirement.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Configuration.Items;

/// <summary>
/// A requirement of a combination bonus.
/// </summary>
[Cloneable]
public partial class CombinationBonusRequirement
{
    /// <summary>Gets or sets the option type.</summary>
    public virtual ItemOptionType? OptionType { get; set; }

    /// <summary>Gets or sets the sub type of the option.</summary>
    public int SubOptionType { get; set; }

    /// <summary>Gets or sets the minimum count.</summary>
    public int MinimumCount { get; set; } = 1;
}
