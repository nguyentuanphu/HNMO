// <copyright file="EnterDoppelgangerAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.MiniGames;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Views.MiniGames;

/// <summary>Brings a player into the Doppelganger event.</summary>
/// <param name="random">The random source; by default the static one.</param>
public class EnterDoppelgangerAction(IRandomizer? random = null)
{
    private readonly EnterMiniGameAction _action = new();

    /// <summary>Lets the player in if it fulfills all conditions.</summary>
    /// <param name="player">The player.</param>
    /// <param name="ticketInventoryIndex">The slot of the ticket; 0xFF if the client doesn't name any.</param>
    /// <returns>The task.</returns>
    /// <remarks>
    /// The player comes into the game of its party. If there is none, one of the maps is taken by chance; its level plays no part in that.
    /// Unconfirmed: without the feature the entry just fails.
    /// </remarks>
    public ValueTask TryEnterAsync(Player player, byte ticketInventoryIndex)
    {
        var context = player.GameContext;
        var games = context.Configuration.MiniGameDefinitions.Where(x => x.Type == MiniGameType.Doppelganger && x.IsAvailable(context)).OrderBy(x => x.GameLevel).ToList();
        if (new FeaturePlugInContainer(context.PlugInManager).GetPlugIn<DoppelgangerFeaturePlugIn>() is null
            || (games.Find(IsWaiting) ?? games.SelectRandom(random)) is not { } definition)
        {
            player.Show<IShowMiniGameEnterResultPlugIn>(x => x.ShowResultAsync(MiniGameType.Doppelganger, EnterResult.Failed));
            return default;
        }

        return this._action.TryEnterMiniGameAsync(player, MiniGameType.Doppelganger, definition.GameLevel, ticketInventoryIndex);

        bool IsWaiting(MiniGameDefinition definition)
            => context.MiniGames.TryGetRunningMiniGame(definition, player) is { IsJoinable: true } game && game.PlayerCount < definition.MaximumPlayerCount;
    }
}
