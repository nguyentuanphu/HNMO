// <copyright file="ItemOptionOfLevel.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Configuration.Items;

using HNMO.DataModel.Attributes;
using HNMO.DataModel.Properties;

/// <summary>
/// The effect of an item option at one level.
/// </summary>
[Cloneable]
public partial class ItemOptionOfLevel
{
    /// <summary>Gets or sets the level.</summary>
    public int Level { get; set; }

    /// <summary>Gets or sets the required item level.</summary>
    public int RequiredItemLevel { get; set; }

    /// <summary>Gets or sets the effect at this level.</summary>
    [MemberOfAggregate]
    public virtual PowerUpDefinition? PowerUpDefinition { get; set; }

    /// <inheritdoc />
    public override string ToString() => string.Format(Resources.LevelValueSummary, this.Level, this.PowerUpDefinition);
}
