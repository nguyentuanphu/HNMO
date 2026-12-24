// <copyright file="QuestRules.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.DataModel.Entities;
using HNMO.GameLogic.Limits;
using HNMO.GameLogic.NPC;

/// <summary>Stands in for the parts of HNMO which know where an item comes from and the NPCs which give effects.</summary>
public sealed class QuestRules : IQuestRules
{
    /// <summary>Gets the instance.</summary>
    public static QuestRules Instance { get; } = new();

    /// <inheritdoc />
    public void MarkReward(Player player, Item item)
    {
    }

    /// <inheritdoc />
    public ValueTask<bool> TryGiveEffectsAsync(Player player, NonPlayerCharacter npc) => new(false);
}
