// <copyright file="QuestDefinition.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Configuration.Quests;

/// <summary>
/// The definition of a quest.
/// </summary>
[Cloneable]
public partial class QuestDefinition : IValidatableObject
{
    /// <summary>Gets or sets the NPC which gives the quest.</summary>
    public virtual MonsterDefinition? QuestGiver { get; set; }

    /// <summary>Gets or sets the name.</summary>
    public LocalizedString Name { get; set; }

    /// <summary>Gets or sets the group.</summary>
    public short Group { get; set; }

    /// <summary>Gets or sets the number.</summary>
    public short Number { get; set; }

    /// <summary>Gets or sets the starting number.</summary>
    public short StartingNumber { get; set; }

    /// <summary>Gets or sets the refuse number.</summary>
    public short RefuseNumber { get; set; }

    /// <summary>Gets or sets a value indicating whether the quest is repeatable.</summary>
    public bool Repeatable { get; set; }

    /// <summary>Gets or sets a value indicating whether the quest requires an action of the client.</summary>
    public bool RequiresClientAction { get; set; }

    /// <summary>Gets or sets the money which is required for the start.</summary>
    public int RequiredStartMoney { get; set; }

    /// <summary>Gets or sets the minimum level of the character.</summary>
    public int MinimumCharacterLevel { get; set; }

    /// <summary>Gets or sets the maximum level of the character.</summary>
    public int MaximumCharacterLevel { get; set; }

    /// <summary>Gets or sets the qualified class.</summary>
    public virtual CharacterClass? QualifiedCharacter { get; set; }

    /// <summary>Gets the required kills.</summary>
    [MemberOfAggregate]
    public virtual ICollection<QuestMonsterKillRequirement> RequiredMonsterKills { get; protected set; } = null!;

    /// <summary>Gets the required items.</summary>
    [MemberOfAggregate]
    public virtual ICollection<QuestItemRequirement> RequiredItems { get; protected set; } = null!;

    /// <summary>Gets the rewards.</summary>
    [MemberOfAggregate]
    public virtual ICollection<QuestReward> Rewards { get; protected set; } = null!;

    /// <inheritdoc />
    public override string? ToString() => this.Name.ToString();

    /// <inheritdoc />
    IEnumerable<ValidationResult> IValidatableObject.Validate(ValidationContext validationContext)
    {
        return QuestDefinitionValidation.GetLimitErrors(this)
            .Select(x => new ValidationResult(x, [nameof(this.RequiredItems), nameof(this.RequiredMonsterKills), nameof(this.Rewards)]));
    }
}
