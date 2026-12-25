// <copyright file="CaptainSloughTalkPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.SeasonNineSystems;

using System.Runtime.InteropServices;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions;
using HNMO.PlugIns;

/// <summary>
/// Captain Slough (Noria, Season 9) takes the player to Acheron. The gates to Debenter and Uruk Mountain are there, so he
/// is the way to all three maps; the list of moves doesn't have them.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.CaptainSloughTalkPlugIn_Name), Description = nameof(PlugInResources.CaptainSloughTalkPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("C1F0B7E4-5A92-4D3B-8E67-0D94A2B6C358")]
public sealed class CaptainSloughTalkPlugIn : IPlayerTalkToNpcPlugIn
{
    private const short CaptainSloughNumber = 580;

    private const short AcheronMapNumber = 91;

    /// <inheritdoc />
    public async ValueTask PlayerTalksToNpcAsync(Player player, NonPlayerCharacter npc, NpcTalkEventArgs eventArgs)
    {
        if (eventArgs.HasBeenHandled || npc.Definition.Number != CaptainSloughNumber)
        {
            return;
        }

        eventArgs.HasBeenHandled = true;
        eventArgs.LeavesDialogOpen = false;
        var acheron = await player.GameContext.GetMapAsync((ushort)AcheronMapNumber).ConfigureAwait(false);
        if (acheron?.SafeZoneSpawnGate is not { } gate)
        {
            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.MapIsNotActive)).ConfigureAwait(false);
            return;
        }

        if (acheron.Definition.TryGetRequirementError(player, out var error))
        {
            await player.ShowBlueMessageAsync(error).ConfigureAwait(false);
            return;
        }

        await player.WarpToAsync(gate).ConfigureAwait(false);
    }
}
