// <copyright file="CaptainSloughTalkPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views.NPC;

/// <summary>Handles Captain Slough (#580) NPC talk to warp players into Acheron (map 91) safe zone.</summary>
[Guid("c1f0b7e4-5a92-4d3b-8e67-0d94a2b6c358")]
[PlugIn]
[Display(Name = nameof(PlugInResources.CaptainSloughTalkPlugIn_Name), Description = nameof(PlugInResources.CaptainSloughTalkPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class CaptainSloughTalkPlugIn : IPlayerTalkToNpcPlugIn
{
    private const short SloughNpcNumber = 580;
    private const short AcheronMapNumber = 91;

    /// <inheritdoc />
    public async ValueTask PlayerTalksToNpcAsync(Player player, NonPlayerCharacter npc, NpcTalkEventArgs eventArgs)
    {
        if (eventArgs.HasBeenHandled || npc.Definition.Number != SloughNpcNumber)
        {
            return;
        }

        eventArgs.HasBeenHandled = true;
        var map = player.GameContext.Configuration.Maps.FirstOrDefault(m => m.IsActive && m.Number == AcheronMapNumber);
        if (map is null || !player.GameContext.CharacterRules.IsMapAllowed(player.GameContext.Realm, map))
        {
            var unavailable = player.GetText("Acheron map is currently unavailable.", "Bản đồ Acheron hiện đang tắt.");
            player.Show<IShowMessageOfObjectPlugIn>(x => x.ShowMessageOfObjectAsync(unavailable, npc));
            return;
        }

        if (player.GameContext.WarpRules.GetRefusal(player, map) is { } refusal)
        {
            player.Show<IShowMessageOfObjectPlugIn>(x => x.ShowMessageOfObjectAsync(refusal, npc));
            return;
        }

        var gate = map.ExitGates.FirstOrDefault(g => g.IsSpawnGate)
            ?? map.ExitGates.FirstOrDefault()
            ?? new ExitGate { Map = map, X1 = 38, X2 = 42, Y1 = 213, Y2 = 217 };
        if (!await player.WarpToAsync(gate).ConfigureAwait(false))
        {
            var blocked = player.GetText("Cannot move to Acheron right now.", "Không thể di chuyển đến Acheron lúc này.");
            player.Show<IShowMessageOfObjectPlugIn>(x => x.ShowMessageOfObjectAsync(blocked, npc));
        }
    }
}
