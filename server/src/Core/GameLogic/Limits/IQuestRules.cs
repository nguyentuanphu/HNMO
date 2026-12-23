// <copyright file="IQuestRules.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Limits;

using HNMO.DataModel.Entities;
using HNMO.GameLogic.NPC;

/// <summary>What other parts of the game say about quests.</summary>
public interface IQuestRules
{
    /// <summary>Marks an item as the reward of a quest.</summary>
    /// <param name="player">The player who gets it.</param>
    /// <param name="item">The item.</param>
    void MarkReward(Player player, Item item);

    /// <summary>Lets the character join a Gens family.</summary>
    /// <param name="player">The player.</param>
    /// <param name="family">The family.</param>
    /// <returns>The task.</returns>
    ValueTask JoinFamilyAsync(Player player, GensType family);

    /// <summary>Lets an NPC give its effects by other rules than its definition.</summary>
    /// <param name="player">The player who asks for them.</param>
    /// <param name="npc">The NPC.</param>
    /// <returns><c>false</c> if there are no other rules.</returns>
    ValueTask<bool> TryGiveEffectsAsync(Player player, NonPlayerCharacter npc);
}
