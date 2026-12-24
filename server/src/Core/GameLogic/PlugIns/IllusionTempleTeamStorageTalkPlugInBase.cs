// <copyright file="IllusionTempleTeamStorageTalkPlugInBase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.NPC;

/// <summary>Base class for the storages to which the teams of the Illusion Temple bring the relic.</summary>
public abstract class IllusionTempleTeamStorageTalkPlugInBase : NpcTalkPlugInBase
{
    /// <summary>Gets the team to which the storage belongs.</summary>
    protected abstract IllusionTempleTeam Team { get; }

    /// <inheritdoc />
    protected override async ValueTask AnswerAsync(Player player, NonPlayerCharacter npc, NpcTalkEventArgs eventArgs)
    {
        if (player.CurrentMiniGame is IllusionTempleGame game)
        {
            eventArgs.HasBeenHandled = true;
            await game.TryStoreRelicAsync(player, this.Team).ConfigureAwait(false);
        }
    }
}
