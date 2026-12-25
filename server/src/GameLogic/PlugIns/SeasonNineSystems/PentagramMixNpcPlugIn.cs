// <copyright file="PentagramMixNpcPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.SeasonNineSystems;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.S6Events;
using HNMO.GameLogic.PlugIns.SeasonNineEvents;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views;
using HNMO.PlugIns;

/// <summary>
/// The NPC of the pentagram mixes (Adniel, as long as the host names no other one): a click makes bunches of full stacks of
/// fragments and opens the pentagram window with the mixes.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.PentagramMixNpcPlugIn_Name), Description = nameof(PlugInResources.PentagramMixNpcPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("3F5B9A61-7C2E-4D08-A6F4-92D1E07B8C35")]
public sealed class PentagramMixNpcPlugIn : IPlayerTalkToNpcPlugIn
{
    /// <summary>The Trophy of Battle, which the Arca battle takes with a click at the same NPC.</summary>
    private const int TrophyOfBattleGroup = 13;

    private const short TrophyOfBattleNumber = 147;

    /// <inheritdoc />
    public async ValueTask PlayerTalksToNpcAsync(Player player, NonPlayerCharacter npc, NpcTalkEventArgs eventArgs)
    {
        if (eventArgs.HasBeenHandled
            || PentagramActions.Configuration(player) is not { PentagramMaterialsEnabled: true } configuration
            || npc.Definition.Number != PentagramActions.MixNpcNumber(configuration)
            || IsForTheTrophy(player, npc))
        {
            return;
        }

        eventArgs.HasBeenHandled = true;
        eventArgs.LeavesDialogOpen = false;
        var result = await PentagramActions.PackFragmentsAsync(player).ConfigureAwait(false);
        var shown = result == PentagramActionResult.Empty ? (PentagramActionResult?)null : result;
        await player.InvokeViewPlugInAsync<IHnmoPentagramViewPlugIn>(p => p.ShowPentagramAsync(PentagramStateWriter.Write(player, shown, open: true))).ConfigureAwait(false);
    }

    // A player with trophies gets that mix from the plug-in of the events, whichever of the two is asked first.
    private static bool IsForTheTrophy(Player player, NonPlayerCharacter npc)
        => npc.Definition.Number == PentagramMixes.DefaultNpcNumber
           && SeasonNineEventsPlugIn.Get(player.GameContext)?.Configuration is { Enabled: true }
           && S6EventsEngine.CountUsableStackedItems(player, TrophyOfBattleGroup, TrophyOfBattleNumber) > 0;
}
