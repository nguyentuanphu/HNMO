// <copyright file="ElementMasterTalkPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.SeasonNineSystems;

using System.Runtime.InteropServices;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlugIns.S6Events;
using HNMO.GameLogic.PlugIns.SeasonNineEvents;
using HNMO.GameLogic.Views;
using HNMO.PlugIns;

/// <summary>
/// Adniel (Acheron, Season 9), who combines errtels: talking to her opens the pentagram window of the web client (Ctrl+P).
/// A mix NPC which is set in the Season 9 systems does the same. The one who does the mixes also makes bunches of full
/// stacks of fragments.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.ElementMasterTalkPlugIn_Name), Description = nameof(PlugInResources.ElementMasterTalkPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("7E35D9A0-1C48-4F6B-B2D7-93E8C05A4F16")]
public sealed class ElementMasterTalkPlugIn : IPlayerTalkToNpcPlugIn
{
    private const short AdnielNumber = 582;

    private const int TrophyOfBattleGroup = 13;

    private const short TrophyOfBattleNumber = 147;

    /// <summary>Gets or sets the Season 9 check (overridable in tests).</summary>
    internal static Func<bool> IsSeasonNineRealm { get; set; } = static () => HNMO.Interfaces.HnmoSeasonInstance.IsSeasonNine;

    /// <inheritdoc />
    public async ValueTask PlayerTalksToNpcAsync(Player player, NonPlayerCharacter npc, NpcTalkEventArgs eventArgs)
    {
        if (!IsSeasonNineRealm())
        {
            return;
        }

        var number = npc.Definition.Number;
        var configuration = PentagramActions.Configuration(player);
        var isMixNpc = configuration is { PentagramMixNpcNumber: > 0 } && number == configuration.PentagramMixNpcNumber;
        if (eventArgs.HasBeenHandled || (number != AdnielNumber && !isMixNpc))
        {
            return;
        }

        if (number == AdnielNumber && CombinesTrophy(player))
        {
            // She combines the Trophy of Battle first (SeasonNineEventsPlugIn).
            return;
        }

        eventArgs.HasBeenHandled = true;
        if (configuration is null)
        {
            eventArgs.LeavesDialogOpen = false;
            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.PentagramSystemIsOff)).ConfigureAwait(false);
            return;
        }

        // Mixes which are bound to this NPC need the player next to it, not its dialog: the installed game wouldn't end
        // the dialog. It doesn't open the window by itself either, so the message says how.
        eventArgs.LeavesDialogOpen = false;
        await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.PentagramWindowHint)).ConfigureAwait(false);
        PentagramActionResult? result = configuration.PentagramMaterialsEnabled && number == PentagramActions.MixNpcNumber(configuration)
            ? await PentagramActions.PackFragmentsAsync(player).ConfigureAwait(false)
            : null;
        result = result == PentagramActionResult.Empty ? null : result;
        await player.InvokeViewPlugInAsync<IHnmoPentagramViewPlugIn>(p => p.ShowPentagramAsync(PentagramStateWriter.Write(player, result, openWindow: true))).ConfigureAwait(false);
    }

    private static bool CombinesTrophy(Player player)
        => SeasonNineEventsPlugIn.Get(player.GameContext) is { Configuration.Enabled: true }
            && S6EventsEngine.CountUsableStackedItems(player, TrophyOfBattleGroup, TrophyOfBattleNumber) > 0;
}
