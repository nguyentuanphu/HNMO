// <copyright file="IEventPublisher.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

/// <summary>Tells other servers what happened on a game server.</summary>
public interface IEventPublisher
{
    /// <summary>Publishes that a player entered the game.</summary>
    /// <param name="serverId">The identifier of the game server.</param>
    /// <param name="characterId">The identifier of the character.</param>
    /// <param name="characterName">The name of the character.</param>
    /// <returns>The task.</returns>
    ValueTask PlayerEnteredGameAsync(byte serverId, Guid characterId, string characterName);

    /// <summary>Publishes that a player left the game.</summary>
    /// <param name="serverId">The identifier of the game server.</param>
    /// <param name="characterId">The identifier of the character.</param>
    /// <param name="characterName">The name of the character.</param>
    /// <param name="guildId">The identifier of the guild, or 0 without a guild.</param>
    /// <returns>The task.</returns>
    ValueTask PlayerLeftGameAsync(byte serverId, Guid characterId, string characterName, uint guildId = 0);

    /// <summary>Publishes a message to a guild.</summary>
    /// <param name="guildId">The identifier of the guild.</param>
    /// <param name="sender">The name of the sender.</param>
    /// <param name="message">The message.</param>
    /// <returns>The task.</returns>
    ValueTask GuildMessageAsync(uint guildId, string sender, string message);

    /// <summary>Publishes a message to an alliance.</summary>
    /// <param name="guildId">The identifier of the guild of the sender.</param>
    /// <param name="sender">The name of the sender.</param>
    /// <param name="message">The message.</param>
    /// <returns>The task.</returns>
    ValueTask AllianceMessageAsync(uint guildId, string sender, string message);

    /// <summary>Publishes an event.</summary>
    /// <param name="gameEvent">The event.</param>
    /// <returns>The task.</returns>
    ValueTask GameEventAsync(GameEvent gameEvent);

    /// <summary>Stops the offline session of an account on any game server.</summary>
    /// <param name="accountLoginName">The login name.</param>
    /// <returns><c>true</c>, if a session was stopped.</returns>
    ValueTask<bool> StopOfflineSessionAsync(string accountLoginName) => ValueTask.FromResult(false);
}
