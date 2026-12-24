// <copyright file="MiniGameOpeningStateRequestAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.MiniGames;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlugIns.PeriodicTasks;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views.MiniGames;

/// <summary>Tells a player when a mini game opens.</summary>
public class MiniGameOpeningStateRequestAction
{
    /// <summary>Tells when it opens and how many players are in it, or why it has no timetable.</summary>
    /// <param name="player">The player.</param>
    /// <param name="miniGameType">The type of the mini game.</param>
    /// <param name="eventLevel">The level which the client has named.</param>
    /// <returns>The task.</returns>
    /// <remarks>
    /// Unconfirmed: the level which fits to the player counts, as at the entrance of the chaos castle; the types which the specification
    /// doesn't name have the text of the illusion temple.
    /// </remarks>
    public async ValueTask HandleRequestAsync(Player player, MiniGameType miniGameType, byte eventLevel)
    {
        var context = player.GameContext;
        if (context.PlugInManager.GetStrategy<MiniGameType, IPeriodicMiniGameStartPlugIn>(miniGameType) is not { } start
            || player.GetSuitableMiniGameDefinition(miniGameType, eventLevel) is not { } definition)
        {
            player.ShowMessage(() => miniGameType switch
            {
                MiniGameType.BloodCastle or MiniGameType.DevilSquare => PlayerMessage.EventMapCreatedOnEntranceWithoutTimetable,
                MiniGameType.Doppelganger => PlayerMessage.EventNotImplementedYet,
                _ => PlayerMessage.MiniGameNotConfigured,
            });
            return;
        }

        var timeUntilOpening = await start.GetDurationUntilNextStartAsync(context, definition).ConfigureAwait(false);
        var playerCount = (await start.GetMiniGameContextAsync(context, definition).ConfigureAwait(false))?.PlayerCount ?? 0;
        player.Show<IShowMiniGameOpeningStatePlugIn>(x => x.ShowOpeningStateAsync(miniGameType, timeUntilOpening, playerCount));
    }
}
