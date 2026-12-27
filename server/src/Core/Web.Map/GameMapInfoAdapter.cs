// <copyright file="GameMapInfoAdapter.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Map;

using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Threading;
using HNMO.GameLogic;
using HNMO.Web.Shared;

/// <summary>Adapts a live <see cref="GameMap"/> to <see cref="IGameMapInfo"/> (§2.2).</summary>
public sealed class GameMapInfoAdapter : IGameMapInfo, IDisposable
{
    private readonly GameMap _map;
    private readonly ObservableCollection<IPlayerInfo> _players = [];
    private int _disposed;

    /// <summary>Initializes a new instance of the <see cref="GameMapInfoAdapter"/> class.</summary>
    /// <param name="map">The live game map.</param>
    /// <param name="subscribeEvents">Whether to subscribe to player add/remove events.</param>
    public GameMapInfoAdapter(GameMap map, bool subscribeEvents = true)
    {
        this._map = map;
        this.Id = map.Definition.GetId();
        this.MapNumber = map.Definition.Number;
        this.MapName = map.Definition.Name.ToString() ?? string.Empty;
        this.TerrainData = map.Definition.TerrainData;

        if (subscribeEvents)
        {
            foreach (var player in map.GetObjects().OfType<Player>())
            {
                this._players.Add(new PlayerInfoAdapter(player));
            }

            this._map.ObjectAdded += this.OnObjectAddedAsync;
            this._map.ObjectRemoved += this.OnObjectRemovedAsync;
        }
    }

    /// <inheritdoc />
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <inheritdoc />
    public Guid Id { get; }

    /// <inheritdoc />
    public short MapNumber { get; }

    /// <inheritdoc />
    public string MapName { get; }

    /// <inheritdoc />
    public byte[]? TerrainData { get; }

    /// <inheritdoc />
    public IList<IPlayerInfo> Players => this._players;

    /// <inheritdoc />
    public int PlayerCount => this._players.Count;

    /// <inheritdoc />
    public void Dispose()
    {
        if (Interlocked.Exchange(ref this._disposed, 1) != 0)
        {
            return;
        }

        this._map.ObjectAdded -= this.OnObjectAddedAsync;
        this._map.ObjectRemoved -= this.OnObjectRemovedAsync;
    }

    private ValueTask OnObjectAddedAsync(BucketItemEventArgs<ILocateable> args)
    {
        if (args.Item is Player player && this._players.All(p => p.CharacterName != player.Name))
        {
            this._players.Add(new PlayerInfoAdapter(player));
            this.OnPropertyChanged(nameof(this.PlayerCount));
        }

        return ValueTask.CompletedTask;
    }

    private ValueTask OnObjectRemovedAsync(BucketItemEventArgs<ILocateable> args)
    {
        if (args.Item is Player player)
        {
            var existing = this._players.FirstOrDefault(p => p.CharacterName == player.Name);
            if (existing is not null)
            {
                this._players.Remove(existing);
                this.OnPropertyChanged(nameof(this.PlayerCount));
            }
        }

        return ValueTask.CompletedTask;
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        => this.PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));

    private sealed class PlayerInfoAdapter(Player player) : IPlayerInfo
    {
        public string CharacterName => player.Name;

        public string AccountName => player.Account?.LoginName ?? string.Empty;

        public byte LocationX => player.Position.X;

        public byte LocationY => player.Position.Y;
    }
}
