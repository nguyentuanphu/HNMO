// <copyright file="QuestReward.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Configuration.Quests;

using HNMO.AttributeSystem;
using HNMO.DataModel.Entities;
using HNMO.DataModel.Properties;

/// <summary>
/// A reward of a quest.
/// </summary>
[Cloneable]
public partial class QuestReward
{
    /// <summary>Gets or sets the type of the reward.</summary>
    public QuestRewardType RewardType { get; set; }

    /// <summary>Gets or sets the value.</summary>
    public int Value { get; set; }

    /// <summary>Gets or sets the item.</summary>
    [MemberOfAggregate]
    public virtual Item? ItemReward { get; set; }

    /// <summary>Gets or sets the attribute.</summary>
    public virtual AttributeDefinition? AttributeReward { get; set; }

    /// <summary>Gets or sets the skill.</summary>
    public virtual Skill? SkillReward { get; set; }

    /// <inheritdoc />
    public override string ToString() => this.RewardType switch
    {
        QuestRewardType.Item => $"{this.Value} x {this.ItemReward}",
        QuestRewardType.Skill => string.Format(Resources.EffectiveCulture, Resources.SkillRewardSummary, this.SkillReward?.Name.GetTranslation(Resources.EffectiveCulture)),
        QuestRewardType.Attribute => string.Format(Resources.AttributeRewardSummary, this.Value, this.AttributeReward),
        QuestRewardType.Experience or QuestRewardType.Money or QuestRewardType.LevelUpPoints or QuestRewardType.GensAttribution => $"{this.Value} x {this.RewardType.GetEnumCaption()}",
        _ => this.RewardType.GetEnumCaption(),
    };
}
