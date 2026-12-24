// <copyright file="CastleSiegeMachineTalkPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Properties;

/// <summary>Opens the dialog of a siege machine.</summary>
[Guid("316BBCDB-1192-40CD-A159-7E8D1A25F449")]
[PlugIn]
[Display(Name = nameof(PlugInResources.CastleSiegeMachineTalkPlugIn_Name), Description = nameof(PlugInResources.CastleSiegeMachineTalkPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class CastleSiegeMachineTalkPlugIn : IPlayerTalkToNpcPlugIn
{
    /// <inheritdoc />
    public ValueTask PlayerTalksToNpcAsync(Player player, NonPlayerCharacter npc, NpcTalkEventArgs eventArgs)
    {
        if (!eventArgs.HasBeenHandled && CastleSiegePlugIn.GetContext(player.GameContext) is { } siege && siege.Battle.IsMachine(npc))
        {
            eventArgs.HasBeenHandled = true;
            eventArgs.LeavesDialogOpen = siege.Battle.TryOpenMachine(player, npc);
        }

        return default;
    }
}
