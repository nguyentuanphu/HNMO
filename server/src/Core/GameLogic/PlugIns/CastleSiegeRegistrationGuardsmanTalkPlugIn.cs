// <copyright file="CastleSiegeRegistrationGuardsmanTalkPlugIn.cs" company="HNMO">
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

/// <summary>Opens the window of the guardsman who registers guilds for the castle siege.</summary>
[Guid("FD52C99B-4D0B-4547-B4B4-7DE66FA79819")]
[PlugIn]
[Display(Name = nameof(PlugInResources.CastleSiegeRegistrationGuardsmanTalkPlugIn_Name), Description = nameof(PlugInResources.CastleSiegeRegistrationGuardsmanTalkPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class CastleSiegeRegistrationGuardsmanTalkPlugIn : NpcTalkPlugInBase
{
    /// <inheritdoc />
    protected override ValueTask AnswerAsync(Player player, NonPlayerCharacter npc, NpcTalkEventArgs eventArgs)
    {
        if (CastleSiegePlugIn.IsOnCastleMap(player))
        {
            (eventArgs.HasBeenHandled, eventArgs.LeavesDialogOpen) = (true, true);
            player.Show<IOpenNpcWindowPlugIn>(x => x.OpenNpcWindowAsync(NpcWindow.CastleSiegeGuardsman));
        }

        return default;
    }
}
