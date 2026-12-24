// <copyright file="DoppelgangerRewardChestPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Properties;

/// <summary>Opens the chests of the Doppelganger event for whoever talks to them.</summary>
[Guid("3E9A6C51-7B28-4F0D-A1C4-58D2E96B7F30")]
[PlugIn]
[Display(Name = nameof(PlugInResources.DoppelgangerRewardChestPlugIn_Name), Description = nameof(PlugInResources.DoppelgangerRewardChestPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class DoppelgangerRewardChestPlugIn : IPlayerTalkToNpcPlugIn
{
    /// <inheritdoc />
    public async ValueTask PlayerTalksToNpcAsync(Player player, NonPlayerCharacter npc, NpcTalkEventArgs eventArgs)
    {
        if (npc is DoppelgangerChest chest && player.CurrentMiniGame is DoppelgangerGame game && !eventArgs.HasBeenHandled)
        {
            eventArgs.HasBeenHandled = true;
            await game.TryOpenChestAsync(player, chest).ConfigureAwait(false);
        }
    }
}
