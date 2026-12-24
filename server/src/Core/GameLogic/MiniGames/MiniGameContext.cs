// <copyright file="MiniGameContext.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MiniGames;

using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlayerActions.MiniGames;
using HNMO.GameLogic.Properties;
using HNMO.Pathfinding;

/// <summary>One running mini game with its players.</summary>
/// <remarks>This part only knows who is in it and who can enter. What happens in it is in the derived types.</remarks>
/// <param name="definition">What it is.</param>
/// <param name="map">Its own map.</param>
public class MiniGameContext(MiniGameDefinition definition, GameMap map) : IEventStateProvider, IAsyncDisposable
{
    // It's the innermost lock: a player holds its own one when it leaves.
    private readonly Lock _lock = new();
    private readonly HashSet<Player> _players = [];
    private readonly Dictionary<Guid, Point> _places = [];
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

    /// <inheritdoc />
    public bool IsEventRunning => this.State == MiniGameState.Playing;

    /// <summary>Gets who is in the game at this moment.</summary>
    public IReadOnlyList<Player> Players
    {
        get
        {
            lock (this._lock)
            {
                return [.. this._players];
            }
        }
    }

    /// <summary>Gets a value indicating whether players can also enter after the beginning.</summary>
    public virtual bool AllowEnterWhilePlaying => false;

    /// <summary>Gets a value indicating whether players can hurt each other here.</summary>
    public virtual bool AllowPlayerKilling => false;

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

    /// <inheritdoc />
    public virtual bool IsSpawnWaveActive(byte waveNumber) => false;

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
        if (player.Account is not { } account || (account.IsBot && !player.GameContext.MiniGameRules.AreBotsAllowed) || player.Inventory is not { } inventory)
        {
            return new(EnterResult.Failed);
        }

        if (inventory.EquippedItems.FirstOrDefault(x => !this.IsItemAllowedToEquip(x)) is { } refused)
        {
            player.ShowMessage(() => string.Format(PlayerMessage.Culture, PlayerMessage.CantEnterEventWithItem, refused.Definition?.Name));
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

            // Whoever pays again doesn't come back to the old place.
            this._places.Remove(player.SelectedCharacter?.Id ?? default);
        }

        if (player.TryEnterMiniGame(this))
        {
            return new(EnterResult.Success);
        }

        this.Remove(player);
        return new(EnterResult.Failed);
    }

    /// <summary>Brings a player back who has lost the connection. It's called before the player comes to a map.</summary>
    /// <param name="player">The player.</param>
    /// <returns><c>false</c> if the player wasn't here, if others have taken the last place, or if the game is already over.</returns>
    public ValueTask<bool> TryRejoinAsync(Player player)
    {
        Point place;
        lock (this._lock)
        {
            if (this.State is not (MiniGameState.Open or MiniGameState.Closed or MiniGameState.Playing)
                || player.SelectedCharacter is not { } character
                || !this._places.Remove(character.Id, out place)
                || this._players.Count >= this.Definition.MaximumPlayerCount
                || !this._players.Add(player))
            {
                return new(false);
            }
        }

        if (player.TryRejoinMiniGame(this, place))
        {
            return new(true);
        }

        this.Remove(player);
        return new(false);
    }

    /// <summary>Ends the game with everything in it.</summary>
    /// <returns>The task.</returns>
    public virtual ValueTask DisposeAsync()
    {
        this.State = MiniGameState.Disposed;
        GC.SuppressFinalize(this);
        return default;
    }

    /// <summary>Gives the place of a player free. Only the player calls it.</summary>
    /// <param name="player">The player.</param>
    /// <param name="place">Where the player stood, if it can come back there.</param>
    internal void Remove(Player player, Point? place = null)
    {
        lock (this._lock)
        {
            if (!this._players.Remove(player))
            {
                return;
            }

            if (place is { } point && player.SelectedCharacter is { } character)
            {
                this._places[character.Id] = point;
            }
        }

        this.OnPlayerRemoved(player);
    }

    /// <summary>Finds out whether a player who has left can come back.</summary>
    /// <param name="player">The player.</param>
    /// <returns><c>true</c> after a lost connection.</returns>
    internal bool CanComeBack(Player player)
    {
        lock (this._lock)
        {
            return player.SelectedCharacter is { } character && this._places.ContainsKey(character.Id);
        }
    }

    /// <summary>Is called when a player has just left, before its character is saved or comes to another map.</summary>
    /// <param name="player">The player.</param>
    /// <param name="position">Where the player stood.</param>
    /// <returns>The task.</returns>
    internal virtual ValueTask OnLeftAsync(Player player, Point position) => default;

    /// <summary>Finds out whether two players of this game can hurt each other.</summary>
    /// <param name="attacker">The attacker.</param>
    /// <param name="target">The other one.</param>
    /// <returns>The answer.</returns>
    internal virtual bool AreOpponents(Player attacker, Player target) => this.AllowPlayerKilling;

    /// <summary>Gets the place at which a dead player comes back into the game.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The place; <c>null</c> if the player goes where the map sends it.</returns>
    internal virtual ExitGate? GetReturnGate(Player player) => null;

    /// <summary>Gets the place at which players arrive now.</summary>
    /// <returns>The place.</returns>
    internal virtual ExitGate? GetEntrance() => this.Definition.Entrance;

    /// <summary>Finds out whether an item belongs to the quest of this game. Then everybody in the game may take it.</summary>
    /// <param name="item">The item.</param>
    /// <returns>The answer.</returns>
    internal virtual bool IsQuestItem(Item item) => false;

    /// <summary>Is called after a player has taken an item from the ground.</summary>
    /// <param name="player">The player.</param>
    /// <param name="item">The item.</param>
    internal virtual void OnItemTaken(Player player, Item item)
    {
    }

    /// <summary>Is called after a player has left, while the player is locked. So it mustn't wait for anything.</summary>
    /// <param name="player">The player.</param>
    protected virtual void OnPlayerRemoved(Player player)
    {
    }
}
