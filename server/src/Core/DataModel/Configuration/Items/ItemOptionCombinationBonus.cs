// <copyright file="ItemOptionCombinationBonus.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Configuration.Items;

using HNMO.DataModel.Attributes;

/// <summary>
/// A bonus for a combination of item options.
/// </summary>
[Cloneable]
public partial class ItemOptionCombinationBonus
{
    /// <summary>Gets or sets the description.</summary>
    public LocalizedString Description { get; set; }

    /// <summary>Gets or sets the number of the bonus.</summary>
    public int Number { get; set; }

    /// <summary>Gets or sets a value indicating whether the bonus applies multiple times.</summary>
    public bool AppliesMultipleTimes { get; set; }

    /// <summary>Gets the requirements.</summary>
    [MemberOfAggregate]
    public virtual ICollection<CombinationBonusRequirement> Requirements { get; protected set; } = null!;

    /// <summary>Gets or sets the effect of the bonus.</summary>
    [MemberOfAggregate]
    public virtual PowerUpDefinition? Bonus { get; set; }
}
