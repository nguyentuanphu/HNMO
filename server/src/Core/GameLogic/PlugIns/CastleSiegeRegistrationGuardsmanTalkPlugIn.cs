// <copyright file="CastleSiegeRegistrationGuardsmanTalkPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Views.NPC;

/// <summary>Opens the window of the guardsman who registers guilds for the castle siege.</summary>
[Guid("FD52C99B-4D0B-4547-B4B4-7DE66FA79819")]
[PlugIn]
public class CastleSiegeRegistrationGuardsmanTalkPlugIn : IPlayerTalkToNpcPlugIn
{
    private const short Guardsman = 224;

    /// <inheritdoc />
    public ValueTask PlayerTalksToNpcAsync(Player player, NonPlayerCharacter npc, NpcTalkEventArgs eventArgs)
    {
        if (!eventArgs.HasBeenHandled && npc.Definition.Number == Guardsman && CastleSiegePlugIn.IsOnCastleMap(player))
        {
            (eventArgs.HasBeenHandled, eventArgs.LeavesDialogOpen) = (true, true);
            player.Show<IOpenNpcWindowPlugIn>(x => x.OpenNpcWindowAsync(NpcWindow.CastleSiegeGuardsman));
        }

        return default;
    }
}
