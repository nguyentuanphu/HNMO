// <copyright file="MuunExchangeNpcPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.SeasonNineSystems;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.GameLogic.NPC;
using HNMO.PlugIns;

/// <summary>
/// The NPC of the Wizardry Stone exchange (Monica of Elvenland by default): talking to her opens the exchange card of the web
/// client, which uses the same server logic as the Muun window (Alt+N). Only while the exchange is switched on.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.MuunExchangeNpcPlugIn_Name), Description = nameof(PlugInResources.MuunExchangeNpcPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("B5D3A7E2-4C19-48F6-9E0A-6A2F1C83D7B4")]
public sealed class MuunExchangeNpcPlugIn : IPlayerTalkToNpcPlugIn
{
    /// <inheritdoc />
    public async ValueTask PlayerTalksToNpcAsync(Player player, NonPlayerCharacter npc, NpcTalkEventArgs eventArgs)
    {
        if (eventArgs.HasBeenHandled
            || SeasonNineSystemsPlugIn.Get(player.GameContext) is not { Configuration: { MuunExchangeEnabled: true } cfg } plugIn
            || !plugIn.IsActive()
            || cfg.MuunExchangeNpcNumber <= 0
            || npc.Definition.Number != cfg.MuunExchangeNpcNumber)
        {
            return;
        }

        eventArgs.HasBeenHandled = true;
        eventArgs.LeavesDialogOpen = false;
        await plugIn.Muuns.SendStateAsync(player, requested: true, openExchange: true).ConfigureAwait(false);
    }
}
