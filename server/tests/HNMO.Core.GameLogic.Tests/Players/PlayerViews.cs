// <copyright file="PlayerViews.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Players;

using System.Collections.Concurrent;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views.Character;
using HNMO.GameLogic.Views.Inventory;
using HNMO.GameLogic.Views.World;
using HNMO.Interfaces;
using IViewPlugIn = HNMO.Core.PlugIns.IViewPlugIn;

/// <summary>Writes down what the client of a player is told.</summary>
internal sealed class PlayerViews : ICustomPlugInContainer<IViewPlugIn>, IObjectMovedPlugIn, IMapChangePlugIn, IUpdateMoneyPlugIn,
    INewPlayersInScopePlugIn, IObjectsOutOfScopePlugIn, GameLogic.Views.IShowMessagePlugIn, IUpdateCharacterStatsPlugIn, IUpdateInventoryListPlugIn
{
    private readonly ConcurrentQueue<string> _log = new();

    /// <summary>Gets or sets the player.</summary>
    public Player Player { get; set; } = null!;

    /// <summary>Gets or sets what happens when the client gets its stats.</summary>
    public Func<ValueTask>? OnStats { get; set; }

    /// <summary>Gets or sets what happens when the client gets a message.</summary>
    public Func<ValueTask>? OnMessage { get; set; }

    /// <summary>Gets for each group of players who came whether they were new in the world.</summary>
    public List<bool> Spawned { get; } = [];

    /// <summary>Returns the entries since the last call.</summary>
    /// <returns>The entries.</returns>
    public string[] TakeLog()
    {
        var result = new List<string>();
        while (this._log.TryDequeue(out var entry))
        {
            result.Add(entry);
        }

        return [.. result];
    }

    /// <inheritdoc />
    public T? GetPlugIn<T>()
        where T : class, IViewPlugIn => this as T;

    /// <inheritdoc />
    public ValueTask ObjectMovedAsync(ILocateable movedObject, MoveType moveType)
        => this.Write($"{this.NameOf(movedObject)} {moveType} {movedObject.Position.X}/{movedObject.Position.Y}");

    /// <inheritdoc />
    public ValueTask MapChangeAsync() => this.Write("map");

    /// <inheritdoc />
    public ValueTask MapChangeFailedAsync() => this.Write("map failed");

    /// <inheritdoc />
    public ValueTask UpdateMoneyAsync() => this.Write($"money {this.Player.Money}");

    /// <inheritdoc />
    public ValueTask NewPlayersInScopeAsync(IEnumerable<Player> newObjects, bool isSpawned = true)
    {
        this.Spawned.Add(isSpawned);
        return this.Write(string.Join(",", newObjects.Select(this.NameOf).Order()) + " here");
    }

    /// <inheritdoc />
    public ValueTask ObjectsOutOfScopeAsync(IEnumerable<IIdentifiable> objects) => this.Write($"{objects.Count()} gone");

    /// <inheritdoc />
    public async ValueTask ShowMessageAsync(string message, MessageType messageType)
    {
        await this.Write($"{messageType}: {message}").ConfigureAwait(false);
        await (this.OnMessage?.Invoke() ?? default).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask UpdateCharacterStatsAsync()
    {
        await this.Write("stats").ConfigureAwait(false);
        await (this.OnStats?.Invoke() ?? default).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public ValueTask UpdateInventoryListAsync() => this.Write("items");

    private string NameOf(IIdentifiable obj) => obj == this.Player ? "me" : "other";

    private ValueTask Write(string entry)
    {
        this._log.Enqueue(entry);
        return default;
    }
}
