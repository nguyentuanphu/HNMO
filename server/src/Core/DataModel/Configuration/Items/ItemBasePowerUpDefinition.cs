// <copyright file="ItemBasePowerUpDefinition.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Configuration.Items;

/// <summary>
/// A base power-up of an item.
/// </summary>
public partial class ItemBasePowerUpDefinition
{
    /// <summary>Gets or sets the table with the bonus per level.</summary>
    public virtual ItemLevelBonusTable? BonusPerLevelTable { get; set; }

    /// <summary>Gets or sets the base value.</summary>
    public float BaseValue { get; set; }
}
