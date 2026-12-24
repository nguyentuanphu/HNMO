// <copyright file="IGameServerAdministration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

using System.Threading;

/// <summary>Looks after the players and events of a running game server.</summary>
public interface IGameServerAdministration : IGameServerPluginOperations
{
    /// <summary>Gets everybody who is in the game now.</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The players, sorted by the names of their characters.</returns>
    ValueTask<IReadOnlyList<LivePlayerInfo>> GetPlayerSnapshotAsync(CancellationToken cancellationToken);

    /// <summary>Gets a part of the players.</summary>
    /// <param name="mapNumber">The number of a map, to get only the players there.</param>
    /// <param name="guildId">The number of a guild, to get only its members.</param>
    /// <param name="offset">How many are left out at the beginning.</param>
    /// <param name="limit">How many come at most, up to 100.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The players, and how many there are without the limit.</returns>
    ValueTask<LivePlayerPage> GetPlayersAsync(ushort? mapNumber, uint? guildId, int offset, int limit, CancellationToken cancellationToken);

    /// <summary>Gets a player.</summary>
    /// <param name="characterName">The name of the character.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The player; <c>null</c> if the character isn't in the game.</returns>
    ValueTask<LivePlayerInfo?> GetPlayerAsync(string characterName, CancellationToken cancellationToken);

    /// <summary>Moves a player.</summary>
    /// <param name="characterName">The name of the character.</param>
    /// <param name="characterId">The identifier of the character.</param>
    /// <param name="mapNumber">The number of the map.</param>
    /// <param name="x">The x-coordinate.</param>
    /// <param name="y">The y-coordinate.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The result.</returns>
    ValueTask<GameServerAdminResult> TeleportAsync(string characterName, Guid characterId, ushort mapNumber, byte x, byte y, CancellationToken cancellationToken);

    /// <summary>Puts a new item into the bag of a player.</summary>
    /// <param name="characterName">The name of the character.</param>
    /// <param name="characterId">The identifier of the character.</param>
    /// <param name="item">What the item is like.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The result.</returns>
    ValueTask<GameServerAdminResult> GiveItemAsync(string characterName, Guid characterId, ItemSpecification item, CancellationToken cancellationToken);

    /// <summary>Gives a character another level.</summary>
    /// <param name="characterName">The name of the character.</param>
    /// <param name="characterId">The identifier of the character.</param>
    /// <param name="level">The level.</param>
    /// <param name="master">If set to <c>true</c>, it's the master level.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The result.</returns>
    ValueTask<GameServerAdminResult> SetLevelAsync(string characterName, Guid characterId, int level, bool master, CancellationToken cancellationToken);

    /// <summary>Begins an effect.</summary>
    /// <param name="characterName">The name of the character.</param>
    /// <param name="characterId">The identifier of the character.</param>
    /// <param name="effectNumber">The number of the effect.</param>
    /// <param name="durationSeconds">How long it lasts, in seconds.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The result.</returns>
    ValueTask<GameServerAdminResult> ApplyBuffAsync(string characterName, Guid characterId, short effectNumber, int durationSeconds, CancellationToken cancellationToken);

    /// <summary>Ends all effects.</summary>
    /// <param name="characterName">The name of the character.</param>
    /// <param name="characterId">The identifier of the character.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The result.</returns>
    ValueTask<GameServerAdminResult> ClearBuffsAsync(string characterName, Guid characterId, CancellationToken cancellationToken);

    /// <summary>Gets the events which can be started.</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The events.</returns>
    ValueTask<IReadOnlyList<LiveEventInfo>> GetEventsAsync(CancellationToken cancellationToken);

    /// <summary>Starts an event.</summary>
    /// <param name="eventType">The type, as in <see cref="LiveEventInfo.Type"/>.</param>
    /// <param name="restart">If set to <c>true</c>, running games of the event are stopped before.</param>
    /// <param name="expectedEvent">The event as it was seen before. If it isn't like that any more, nothing starts.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The result.</returns>
    ValueTask<GameServerAdminResult> StartEventAsync(string eventType, bool restart, LiveEventInfo expectedEvent, CancellationToken cancellationToken);
}
