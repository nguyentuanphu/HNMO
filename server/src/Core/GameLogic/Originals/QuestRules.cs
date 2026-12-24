// <copyright file="QuestRules.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.DataModel.Entities;
using HNMO.GameLogic.Gens;
using HNMO.GameLogic.Limits;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Views.Gens;
using Microsoft.Extensions.Logging;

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
    /// <remarks>Unconfirmed: the reward has the same conditions as the NPC.</remarks>
    public async ValueTask JoinFamilyAsync(Player player, GensType family)
    {
        if (await GensRegister.Get(player.GameContext).JoinAsync(player, family).ConfigureAwait(false) is GensJoinResult.Success)
        {
            await GensRegister.ShowAsync(player).ConfigureAwait(false);
            return;
        }

        player.Logger.LogWarning("The character {Character} didn't join {Family}.", player.SelectedCharacter?.Id, family);
    }

    /// <inheritdoc />
    public ValueTask<bool> TryGiveEffectsAsync(Player player, NonPlayerCharacter npc) => new(false);
}
