// <copyright file="ILegacyQuestRewardPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Quest;

using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration.Quests;

/// <summary>
/// Shows what a player got for a quest.
/// </summary>
public interface ILegacyQuestRewardPlugIn : IViewPlugIn
{
    /// <summary>Shows it.</summary>
    /// <param name="player">The player who got it.</param>
    /// <param name="rewardType">The kind of reward.</param>
    /// <param name="value">The amount.</param>
    /// <param name="attributeReward">The attribute which was raised, if any.</param>
    /// <returns>The task.</returns>
    ValueTask ShowAsync(Player player, QuestRewardType rewardType, int value, AttributeDefinition? attributeReward);
}
