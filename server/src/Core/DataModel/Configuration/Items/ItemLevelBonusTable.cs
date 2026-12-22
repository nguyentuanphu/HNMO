// <copyright file="ItemLevelBonusTable.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Configuration.Items;

/// <summary>
/// A table of additional values by item level.
/// </summary>
[Cloneable]
public partial class ItemLevelBonusTable
{
    /// <summary>Gets or sets the name.</summary>
    public LocalizedString Name { get; set; }

    /// <summary>Gets or sets the description.</summary>
    public LocalizedString Description { get; set; }

    /// <summary>Gets the additional values.</summary>
    [MemberOfAggregate]
    public virtual ICollection<LevelBonus> BonusPerLevel { get; protected set; } = null!;
}
