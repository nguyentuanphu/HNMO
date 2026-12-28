// <copyright file="LiveGameOperations.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

using System.Threading;
using HNMO.Persistence.AdminAuth;

/// <summary>Live game read and write operations (§2.4.2).</summary>
public sealed class LiveGameOperations(
    AdminOperationExecutor executor,
    LiveGameOperations.ILiveGameBridge? bridge = null)
{
    /// <summary>Abstraction over live game server player/event operations.</summary>
    public interface ILiveGameBridge
    {
        /// <summary>Gets live player details by character name.</summary>
        /// <param name="characterName">The character name.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <returns>The player summary, or <c>null</c>.</returns>
        Task<object?> GetPlayerAsync(string characterName, CancellationToken cancellationToken);

        /// <summary>Gets scheduled event statuses.</summary>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <returns>The schedule entries.</returns>
        Task<IReadOnlyList<object>> GetEventScheduleAsync(CancellationToken cancellationToken);

        /// <summary>Teleports a player to map coordinates.</summary>
        /// <param name="characterName">The character name.</param>
        /// <param name="mapNumber">The destination map number.</param>
        /// <param name="x">The X coordinate.</param>
        /// <param name="y">The Y coordinate.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <returns><c>true</c> if teleported.</returns>
        Task<bool> TeleportPlayerAsync(string characterName, short mapNumber, byte x, byte y, CancellationToken cancellationToken);

        /// <summary>Sets a player's level.</summary>
        /// <param name="characterName">The character name.</param>
        /// <param name="level">The target level.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <returns><c>true</c> if updated.</returns>
        Task<bool> SetPlayerLevelAsync(string characterName, int level, CancellationToken cancellationToken);
    }

    /// <summary>Gets live player details (<c>Viewer</c>).</summary>
    /// <param name="characterName">The character name.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The player details.</returns>
    public async ValueTask<object> GetPlayerAsync(string characterName, CancellationToken cancellationToken = default)
    {
        await executor.RequireAsync(nameof(AdminRole.Viewer), cancellationToken).ConfigureAwait(false);
        if (bridge is null)
        {
            throw new AdminOperationException("Live game bridge is unavailable.", AdminOperationErrorKind.Unavailable);
        }

        return await bridge.GetPlayerAsync(characterName, cancellationToken).ConfigureAwait(false)
            ?? throw new AdminResourceNotFoundException($"Player '{characterName}' is not online.", nameof(characterName));
    }

    /// <summary>Gets the event schedule (<c>Viewer</c>).</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The schedule envelope.</returns>
    public async ValueTask<object> GetEventScheduleAsync(CancellationToken cancellationToken = default)
    {
        await executor.RequireAsync(nameof(AdminRole.Viewer), cancellationToken).ConfigureAwait(false);
        if (bridge is null)
        {
            return AdminReadResult.Page(Array.Empty<object>(), 0, 0, 25);
        }

        var items = await bridge.GetEventScheduleAsync(cancellationToken).ConfigureAwait(false);
        return AdminReadResult.Page(items, items.Count, 0, Math.Max(items.Count, 1));
    }

    /// <summary>Teleports an online player (<c>Operator</c>).</summary>
    /// <param name="characterName">The character name.</param>
    /// <param name="mapNumber">The map number.</param>
    /// <param name="x">The X coordinate.</param>
    /// <param name="y">The Y coordinate.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The outcome payload.</returns>
    public ValueTask<object> TeleportPlayerAsync(string characterName, short mapNumber, byte x, byte y, CancellationToken cancellationToken = default)
        => executor.ExecuteAsync<object>(
            nameof(AdminRole.Operator),
            "players_teleport",
            new { characterName, mapNumber, x, y },
            async _ =>
            {
                if (bridge is null)
                {
                    throw new AdminOperationException("Live game bridge is unavailable.", AdminOperationErrorKind.Unavailable);
                }

                if (!await bridge.TeleportPlayerAsync(characterName, mapNumber, x, y, cancellationToken).ConfigureAwait(false))
                {
                    throw new AdminResourceNotFoundException($"Player '{characterName}' is not online.", nameof(characterName));
                }

                return new { characterName, mapNumber, x, y, teleported = true };
            },
            cancellationToken);

    /// <summary>Sets an online player's level (<c>Operator</c>).</summary>
    /// <param name="characterName">The character name.</param>
    /// <param name="level">The target level.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The outcome payload.</returns>
    public ValueTask<object> SetPlayerLevelAsync(string characterName, int level, CancellationToken cancellationToken = default)
        => executor.ExecuteAsync<object>(
            nameof(AdminRole.Operator),
            "players_set_level",
            new { characterName, level },
            async _ =>
            {
                if (level < 1)
                {
                    throw new AdminOperationException("Level must be at least 1.", AdminOperationErrorKind.InvalidInput);
                }

                if (bridge is null)
                {
                    throw new AdminOperationException("Live game bridge is unavailable.", AdminOperationErrorKind.Unavailable);
                }

                if (!await bridge.SetPlayerLevelAsync(characterName, level, cancellationToken).ConfigureAwait(false))
                {
                    throw new AdminResourceNotFoundException($"Player '{characterName}' is not online.", nameof(characterName));
                }

                return new { characterName, level };
            },
            cancellationToken);
}
