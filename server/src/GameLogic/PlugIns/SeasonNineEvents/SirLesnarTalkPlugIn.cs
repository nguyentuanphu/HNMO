// <copyright file="SirLesnarTalkPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.SeasonNineEvents;

using System.Runtime.InteropServices;
using HNMO.GameLogic.NPC;
using HNMO.PlugIns;

/// <summary>
/// Sir Lesnar (Lorencia, Devias and Noria of Season 9), the NPC of the Arca Battle: he takes the player to a running
/// battle or tells when the next one is, like <c>/arcabattle</c>.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.SirLesnarTalkPlugIn_Name), Description = nameof(PlugInResources.SirLesnarTalkPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("2D8B6F17-E4C3-4A95-9F20-6B71D5E8A3C4")]
public sealed class SirLesnarTalkPlugIn : IPlayerTalkToNpcPlugIn
{
    private const short SirLesnarNumber = 584;

    /// <inheritdoc />
    public async ValueTask PlayerTalksToNpcAsync(Player player, NonPlayerCharacter npc, NpcTalkEventArgs eventArgs)
    {
        if (eventArgs.HasBeenHandled || npc.Definition.Number != SirLesnarNumber)
        {
            return;
        }

        eventArgs.HasBeenHandled = true;
        eventArgs.LeavesDialogOpen = false;
        await SeasonNineEventsPlugIn.ExecuteChatCommandAsync(player, "arca", "Arca Battle is disabled on this server.", "Sự kiện Chiến Trường Arca đang tắt.").ConfigureAwait(false);
    }
}
