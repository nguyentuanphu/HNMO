// <copyright file="IncreasableItemOption.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Configuration.Items;

/// <summary>
/// An item option whose effect can depend on a level.
/// </summary>
[Cloneable]
public partial class IncreasableItemOption : ItemOption
{
    /// <summary>Gets or sets the level which selects one of the <see cref="LevelDependentOptions"/>.</summary>
    public LevelType LevelType { get; set; }

    /// <summary>Gets or sets the weight.</summary>
    public byte Weight { get; set; }

    /// <summary>Gets the effects by level.</summary>
    [MemberOfAggregate]
    public virtual ICollection<ItemOptionOfLevel> LevelDependentOptions { get; protected set; } = null!;

    /// <inheritdoc />
    public override string ToString()
    {
        var powerUp = this.PowerUpDefinition
            ?? this.LevelDependentOptions?.OrderBy(x => x.Level).FirstOrDefault(x => x.PowerUpDefinition is not null)?.PowerUpDefinition;
        return this.Describe(powerUp);
    }
}
