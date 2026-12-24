// <copyright file="Player.MiniGames.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.MiniGames;
using HNMO.Pathfinding;

/// <content>The mini game in which the player is.</content>
public partial class Player
{
    private volatile MiniGameContext? _miniGame;

    /// <summary>Gets the mini game in which the player is, or to which it goes.</summary>
    public MiniGameContext? CurrentMiniGame => this._miniGame;

    /// <summary>Enters a mini game. Only the game calls it.</summary>
    /// <param name="game">The game.</param>
    /// <returns><c>false</c> without a character in the world, or if there is a game already.</returns>
    internal bool TryEnterMiniGame(MiniGameContext game)
    {
        lock (this._lock)
        {
            if (this._miniGame is not null || this._loaded is not { IsLeaving: false })
            {
                return false;
            }

            this._miniGame = game;
            return true;
        }
    }

    /// <summary>Brings the player back to a game, before it comes to a map.</summary>
    /// <param name="game">The game.</param>
    /// <param name="place">Where the player stood.</param>
    /// <returns><c>false</c> if that's not possible now.</returns>
    internal bool TryRejoinMiniGame(MiniGameContext game, Point place)
    {
        lock (this._lock)
        {
            if (this._miniGame is not null || this._loaded is not { IsLeaving: false } || this._currentMap is not null || this._destination is not null)
            {
                return false;
            }

            this._miniGame = game;
            this._place = game.Map.Definition;
            this.Position = place;
            return true;
        }
    }

    /// <summary>Leaves a mini game.</summary>
    /// <param name="game">The game. Nothing happens if the player isn't in it.</param>
    /// <param name="place">Where the player stands, if it can come back there.</param>
    internal void LeaveMiniGame(MiniGameContext game, Point? place = null)
    {
        lock (this._lock)
        {
            if (this._miniGame == game)
            {
                this._miniGame = null;
                game.Remove(this, place);
            }
        }
    }

    /// <summary>Goes to the map of the mini game which the player has just entered.</summary>
    /// <param name="game">The game.</param>
    /// <param name="entrance">The gate at which the player arrives.</param>
    /// <returns><c>false</c> if that's not possible, or if the player isn't in the game any more.</returns>
    internal ValueTask<bool> WarpToMiniGameAsync(MiniGameContext game, ExitGate entrance) => this.WarpToAsync(entrance, null, () => this._miniGame == game);

    /// <summary>Gets a map. The one of the own mini game comes before the common one with the same definition.</summary>
    private ValueTask<GameMap?> GetMapAsync(GameMapDefinition definition)
        => this._miniGame?.Map is { } map && map.Definition == definition ? new(map) : this.GameContext.GetMapForPlayerAsync(definition);
}
