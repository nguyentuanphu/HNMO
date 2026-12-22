// <copyright file="QuestReward.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Configuration.Quests;

using HNMO.AttributeSystem;
using HNMO.DataModel.Entities;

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
}
