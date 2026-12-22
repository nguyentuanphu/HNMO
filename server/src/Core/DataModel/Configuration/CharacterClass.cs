// <copyright file="CharacterClass.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Configuration;

using HNMO.AttributeSystem;

/// <summary>
/// The class of a character.
/// </summary>
[Cloneable]
public partial class CharacterClass
{
    /// <summary>Gets or sets the number.</summary>
    public byte Number { get; set; }

    /// <summary>Gets or sets the name.</summary>
    public LocalizedString Name { get; set; }

    /// <summary>Gets or sets a value indicating whether the class is active.</summary>
    public bool IsActive { get; set; } = true;

    /// <summary>Gets or sets the version which introduced the class.</summary>
    public GameVersion IntroducedIn { get; set; }

    /// <summary>Gets or sets a value indicating whether characters of the class can be created.</summary>
    public bool CanGetCreated { get; set; }

    /// <summary>Gets or sets the level requirement for the creation of a character.</summary>
    public short LevelRequirementByCreation { get; set; }

    /// <summary>Gets or sets the flag of the allowed creation.</summary>
    public byte CreationAllowedFlag { get; set; }

    /// <summary>Gets or sets the class of the next generation.</summary>
    public virtual CharacterClass? NextGenerationClass { get; set; }

    /// <summary>Gets or sets a value indicating whether the class is a master class.</summary>
    public bool IsMasterClass { get; set; }

    /// <summary>Gets or sets the reduction of the level requirement of warps, in percent.</summary>
    public int LevelWarpRequirementReductionPercent { get; set; }

    /// <summary>Gets or sets the strategy for the calculation of fruits.</summary>
    public FruitCalculationStrategy FruitCalculation { get; set; }

    /// <summary>Gets the stats.</summary>
    [MemberOfAggregate]
    public virtual ICollection<StatAttributeDefinition> StatAttributes { get; protected set; } = null!;

    /// <summary>Gets the combinations of attributes.</summary>
    [MemberOfAggregate]
    public virtual ICollection<AttributeRelationship> AttributeCombinations { get; protected set; } = null!;

    /// <summary>Gets the base values of attributes.</summary>
    [MemberOfAggregate]
    public virtual ICollection<ConstValueAttribute> BaseAttributeValues { get; protected set; } = null!;

    /// <summary>Gets or sets the home map.</summary>
    public virtual GameMapDefinition? HomeMap { get; set; }

    /// <summary>Gets or sets the combo of skills.</summary>
    [MemberOfAggregate]
    public virtual SkillComboDefinition? ComboDefinition { get; set; }

    /// <summary>Finds the stat of an attribute.</summary>
    /// <param name="attributeDefinition">The attribute.</param>
    /// <returns>The first stat with the attribute, or <c>null</c> if there is none.</returns>
    public StatAttributeDefinition? GetStatAttribute(AttributeDefinition attributeDefinition)
    {
        return this.StatAttributes.FirstOrDefault(x => x.Attribute == attributeDefinition);
    }

    /// <inheritdoc />
    public override string ToString() => this.Name.ToString() ?? string.Empty;
}
