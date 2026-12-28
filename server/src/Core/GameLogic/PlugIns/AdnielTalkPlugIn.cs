// <copyright file="AdnielTalkPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views.NPC;

/// <summary>Handles Adniel (#582) NPC talk for Trophy of Battle exchange (13:147) and Pentagram access.</summary>
[Guid("7e35d9a0-1c48-4f6b-b2d7-93e8c05a4f16")]
[PlugIn]
[Display(Name = nameof(PlugInResources.AdnielTalkPlugIn_Name), Description = nameof(PlugInResources.AdnielTalkPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class AdnielTalkPlugIn : IPlayerTalkToNpcPlugIn
{
    private const short AdnielNpcNumber = 582;
    private const byte TrophyGroup = 13;
    private const short TrophyNumber = 147;

    /// <inheritdoc />
    public async ValueTask PlayerTalksToNpcAsync(Player player, NonPlayerCharacter npc, NpcTalkEventArgs eventArgs)
    {
        if (eventArgs.HasBeenHandled || npc.Definition.Number != AdnielNpcNumber)
        {
            return;
        }

        eventArgs.HasBeenHandled = true;
        var hasTrophy = player.Inventory?.Items.Any(i => i.Definition is { Group: TrophyGroup, Number: TrophyNumber }) is true;
        if (hasTrophy && await player.GameContext.EventRules.TryExchangeBattleTrophiesAsync(player, npc).ConfigureAwait(false))
        {
            return;
        }

        if (SeasonNineSystemsPlugIn.Find(player.GameContext) is { } s9 && s9.IsActiveFor(player) && (s9.Configuration ??= new()).PentagramEnabled)
        {
            await s9.SendPentagramStateAsync(player).ConfigureAwait(false);
            return;
        }

        var off = player.GetText("Pentagram exchange is currently off.", "Hệ thống trao đổi Pentagram hiện đang tắt.");
        player.Show<IShowMessageOfObjectPlugIn>(x => x.ShowMessageOfObjectAsync(off, npc));
    }
}
