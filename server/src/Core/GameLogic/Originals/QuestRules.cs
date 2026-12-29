// <copyright file="QuestRules.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.Runtime.CompilerServices;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Administration;
using HNMO.GameLogic.Limits;
using HNMO.GameLogic.NPC;

/// <summary>Marks bound quest rewards when bound quest items were consumed and handles NPC effects.</summary>
public sealed class QuestRules : IQuestRules
{
    private static readonly ConditionalWeakTable<Player, StrongBox<bool>> PendingBoundRewards = [];

    /// <summary>Gets the instance.</summary>
    public static QuestRules Instance { get; } = new();

    /// <summary>Sets whether rewards granted to <paramref name="player"/> should be bound.</summary>
    /// <param name="player">The player.</param>
    /// <param name="shouldBind"><c>true</c> if bound quest items were consumed.</param>
    public static void SetPendingBoundReward(Player player, bool shouldBind)
    {
        if (shouldBind)
        {
            PendingBoundRewards.GetOrCreateValue(player).Value = true;
        }
        else if (PendingBoundRewards.TryGetValue(player, out var box))
        {
            box.Value = false;
        }
    }

    /// <inheritdoc />
    public void MarkReward(Player player, Item item)
    {
        if (PendingBoundRewards.TryGetValue(player, out var box) && box.Value)
        {
            GiftItemRegistry.Instance.Bind(item);
        }
    }

    /// <inheritdoc />
    public ValueTask<bool> TryGiveEffectsAsync(Player player, NonPlayerCharacter npc) => new(false);
}
