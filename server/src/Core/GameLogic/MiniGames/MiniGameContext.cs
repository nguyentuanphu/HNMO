// <copyright file="MiniGameContext.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MiniGames;

using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlayerActions.MiniGames;

/// <summary>One running mini game with its players.</summary>
/// <remarks>Missing until the events are there: everything which happens in it. This part only knows who is in it and who can enter.</remarks>
/// <param name="definition">What it is.</param>
/// <param name="map">Its own map.</param>
public class MiniGameContext(MiniGameDefinition definition, GameMap map)
{
    // It's the innermost lock: a player holds its own one when it leaves.
    private readonly Lock _lock = new();
    private readonly HashSet<Player> _players = [];
    private volatile MiniGameState _state = MiniGameState.Open;

    /// <summary>Gets what it is.</summary>
    public MiniGameDefinition Definition { get; } = definition;

    /// <summary>Gets its own map.</summary>
    public GameMap Map { get; } = map;

    /// <summary>Gets or sets how far it is.</summary>
    public MiniGameState State
    {
        get => this._state;
        protected set => this._state = value;
    }

    /// <summary>Gets the number of players.</summary>
    public int PlayerCount
    {
        get
        {
            lock (this._lock)
            {
                return this._players.Count;
            }
        }
    }

    /// <summary>Gets a value indicating whether players can also enter after the beginning.</summary>
    public virtual bool AllowEnterWhilePlaying => false;

    /// <summary>Gets a value indicating whether players need not fulfill the requirements of the map now.</summary>
    public virtual bool SkipMapEntryRequirements => false;

    /// <summary>Gets a value indicating whether somebody can enter now.</summary>
    /// <remarks>Unconfirmed: nobody can enter any more after the end, also if players can enter after the beginning.</remarks>
    internal bool IsJoinable => this.State switch
    {
        MiniGameState.Open => true,
        MiniGameState.Closed or MiniGameState.Playing => this.AllowEnterWhilePlaying,
        _ => false,
    };

    /// <summary>Checks whether an item can be worn in this game.</summary>
    /// <param name="item">The item.</param>
    /// <returns><c>false</c> for mounts and transformation rings in a chaos castle.</returns>
    public virtual bool IsItemAllowedToEquip(Item item)
        => this.Definition.Type != MiniGameType.ChaosCastle
            || item.Definition is not { Group: 13, Number: 2 or 3 or 37 or 10 or 39 or 40 or 41 or 42 or 68 or 76 or 122 };

    /// <summary>Gives a player a place in the game. The player goes to the map afterwards.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The answer.</returns>
    public ValueTask<EnterResult> TryEnterAsync(Player player)
    {
        if (player.Account is not { IsBot: false } || player.Inventory?.EquippedItems.All(this.IsItemAllowedToEquip) is not true)
        {
            return new(EnterResult.Failed);
        }

        lock (this._lock)
        {
            if (!this.IsJoinable)
            {
                return new(EnterResult.NotOpen);
            }

            if (this._players.Count >= this.Definition.MaximumPlayerCount)
            {
                return new(EnterResult.Full);
            }

            if (!this._players.Add(player))
            {
                return new(EnterResult.Failed);
            }
        }

        if (player.TryEnterMiniGame(this))
        {
            return new(EnterResult.Success);
        }

        this.Remove(player);
        return new(EnterResult.Failed);
    }

    /// <summary>Gives the place of a player free. Only the player calls it.</summary>
    /// <param name="player">The player.</param>
    internal void Remove(Player player)
    {
        lock (this._lock)
        {
            this._players.Remove(player);
        }
    }
}
