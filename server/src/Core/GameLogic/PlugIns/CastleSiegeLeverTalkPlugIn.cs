// <copyright file="CastleSiegeLeverTalkPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.NPC;

/// <summary>Opens the dialog of a lever of the castle gates.</summary>
[Guid("92DC9090-A4B1-4431-BF12-280DCDB8877B")]
[PlugIn]
public class CastleSiegeLeverTalkPlugIn : IPlayerTalkToNpcPlugIn
{
    /// <inheritdoc />
    public async ValueTask PlayerTalksToNpcAsync(Player player, NonPlayerCharacter npc, NpcTalkEventArgs eventArgs)
    {
        if (!eventArgs.HasBeenHandled && CastleSiegePlugIn.GetContext(player.GameContext) is { } siege && siege.Battle.IsLever(npc))
        {
            eventArgs.HasBeenHandled = true;
            eventArgs.LeavesDialogOpen = await siege.Battle.TryOpenLeverAsync(player, npc).ConfigureAwait(false);
        }
    }
}
