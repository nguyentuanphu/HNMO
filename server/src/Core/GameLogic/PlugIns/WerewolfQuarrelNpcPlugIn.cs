// <copyright file="WerewolfQuarrelNpcPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.Properties;

/// <summary>Handles Werewolf Quarrel (NPC 407) talk to warp eligible players and nearby party members to Barracks of Balgass.</summary>
[Guid("7F3E2D1A-8B4C-4F65-9E12-407B8C5D9A01")]
[PlugIn]
[Display(Name = nameof(PlugInResources.WerewolfQuarrelNpcPlugIn_Name), Description = nameof(PlugInResources.WerewolfQuarrelNpcPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class WerewolfQuarrelNpcPlugIn : IPlayerTalkToNpcPlugIn
{
    /// <summary>The NPC definition number of Werewolf Quarrel.</summary>
    public const short NpcNumber = 407;

    private readonly EnterBarracksOfBalgassAction _enterBarracks = new();

    /// <inheritdoc />
    public async ValueTask PlayerTalksToNpcAsync(Player player, NonPlayerCharacter npc, NpcTalkEventArgs eventArgs)
    {
        if (eventArgs.HasBeenHandled || npc.Definition.Number != NpcNumber)
        {
            return;
        }

        eventArgs.HasBeenHandled = true;
        eventArgs.LeavesDialogOpen = true;
        await this._enterBarracks.TryEnterQuestMapAsync(player, requireOpenDialog: false).ConfigureAwait(false);
    }
}
