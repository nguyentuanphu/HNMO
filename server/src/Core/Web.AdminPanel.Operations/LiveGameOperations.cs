// <copyright file="LiveGameOperations.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

using System.Text.Json.Nodes;
using System.Threading;
using HNMO.Persistence.AdminAuth;

/// <summary>Live game read and write operations (§2.4.2).</summary>
public sealed class LiveGameOperations(
    AdminOperationExecutor executor,
    LiveGameOperations.ILiveGameBridge? bridge = null,
    AdminChangeConfirmation? confirmations = null,
    AdminWriteSettings? writeSettings = null)
{
    private readonly AdminChangeConfirmation _confirmations = confirmations ?? new AdminChangeConfirmation();
    private readonly AdminWriteSettings _writeSettings = writeSettings ?? new AdminWriteSettings();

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

        /// <summary>Starts or restarts a scheduled mini-game or world event on a server.</summary>
        /// <param name="serverId">The target server identifier.</param>
        /// <param name="eventType">The invariant event type name.</param>
        /// <param name="restart">Whether to restart an already-running event.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <returns><c>true</c> if started.</returns>
        Task<bool> StartEventAsync(int serverId, string eventType, bool restart, CancellationToken cancellationToken)
            => Task.FromResult(false);

        /// <summary>Delivers an item to an online player.</summary>
        /// <param name="characterName">The exact online character name.</param>
        /// <param name="item">The item specification.</param>
        /// <param name="reason">Optional grant reason.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <returns><c>true</c> if delivered.</returns>
        Task<bool> GiveItemAsync(string characterName, AdminItemGrantSpec item, string? reason, CancellationToken cancellationToken)
            => Task.FromResult(false);

        /// <summary>Returns whether <paramref name="characterName"/> belongs to a privileged GM/Admin account.</summary>
        /// <param name="characterName">The character name.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <returns><c>true</c> if privileged.</returns>
        Task<bool> IsPrivilegedCharacterAsync(string characterName, CancellationToken cancellationToken)
            => Task.FromResult(false);
    }

    /// <summary>Gets live player details (<c>Viewer</c>).</summary>
    /// <param name="characterName">The character name.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The player details.</returns>
    public async ValueTask<object> GetPlayerAsync(string characterName, CancellationToken cancellationToken = default)
    {
        await executor.RequireAsync(nameof(AdminRole.Viewer), cancellationToken, "players_get").ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(characterName))
        {
            throw new AdminOperationException("Character name is required.", AdminOperationErrorKind.InvalidInput);
        }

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
        await executor.RequireAsync(nameof(AdminRole.Viewer), cancellationToken, "events_schedule").ConfigureAwait(false);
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
            async actor =>
            {
                if (string.IsNullOrWhiteSpace(characterName))
                {
                    throw new AdminOperationException("Character name is required.", AdminOperationErrorKind.InvalidInput);
                }

                if (bridge is null)
                {
                    throw new AdminOperationException("Live game bridge is unavailable.", AdminOperationErrorKind.Unavailable);
                }

                AdminOperationExecutor.EnsureCanTargetPrivileged(
                    actor,
                    await bridge.IsPrivilegedCharacterAsync(characterName, cancellationToken).ConfigureAwait(false),
                    characterName);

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
            async actor =>
            {
                if (string.IsNullOrWhiteSpace(characterName))
                {
                    throw new AdminOperationException("Character name is required.", AdminOperationErrorKind.InvalidInput);
                }

                if (level < 1)
                {
                    throw new AdminOperationException("Level must be at least 1.", AdminOperationErrorKind.InvalidInput);
                }

                if (bridge is null)
                {
                    throw new AdminOperationException("Live game bridge is unavailable.", AdminOperationErrorKind.Unavailable);
                }

                AdminOperationExecutor.EnsureCanTargetPrivileged(
                    actor,
                    await bridge.IsPrivilegedCharacterAsync(characterName, cancellationToken).ConfigureAwait(false),
                    characterName);

                if (!await bridge.SetPlayerLevelAsync(characterName, level, cancellationToken).ConfigureAwait(false))
                {
                    throw new AdminResourceNotFoundException($"Player '{characterName}' is not online.", nameof(characterName));
                }

                return new { characterName, level };
            },
            cancellationToken);

    /// <summary>Triggers an eligible mini-game or world event start (<c>Operator</c>).</summary>
    /// <param name="serverId">The target game server identifier.</param>
    /// <param name="eventType">The invariant event type.</param>
    /// <param name="restart">Whether to restart a running event.</param>
    /// <param name="apply"><c>false</c> returns a preview; <c>true</c> applies with <paramref name="confirmationToken"/>.</param>
    /// <param name="confirmationToken">The single-use confirmation token.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The preview or applied outcome JSON.</returns>
    public async ValueTask<JsonObject> StartEventAsync(
        int serverId,
        string eventType,
        bool restart = false,
        bool apply = false,
        string? confirmationToken = null,
        CancellationToken cancellationToken = default)
    {
        var actor = await AdminChangeExecution.RequireAsync(executor, this._writeSettings, nameof(AdminRole.Operator), cancellationToken, "events_start").ConfigureAwait(false);
        if (serverId < 0 || string.IsNullOrWhiteSpace(eventType))
        {
            throw new AdminOperationException("ServerId and eventType are required.", AdminOperationErrorKind.InvalidInput);
        }

        var args = new { serverId, eventType, restart };
        var change = new JsonObject
        {
            ["serverId"] = serverId,
            ["eventType"] = eventType,
            ["restart"] = restart,
        };

        if (!apply)
        {
            return this._confirmations.Preview(actor, "events_start", args, change);
        }

        return await AdminChangeExecution.RunAsync(
            executor,
            this._confirmations,
            actor,
            nameof(AdminRole.Operator),
            "events_start",
            args,
            change,
            confirmationToken,
            async () =>
            {
                if (bridge is null)
                {
                    throw new AdminOperationException("Live game bridge is unavailable.", AdminOperationErrorKind.Unavailable);
                }

                if (!await bridge.StartEventAsync(serverId, eventType, restart, cancellationToken).ConfigureAwait(false))
                {
                    throw new AdminResourceNotFoundException($"Event '{eventType}' on server {serverId} could not be started.", nameof(eventType));
                }
            },
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Delivers an item to an online player (<c>Operator</c>).</summary>
    /// <param name="characterName">The exact online character name.</param>
    /// <param name="item">The item specification.</param>
    /// <param name="apply"><c>false</c> returns a preview; <c>true</c> applies with <paramref name="confirmationToken"/>.</param>
    /// <param name="confirmationToken">The single-use confirmation token.</param>
    /// <param name="reason">Optional grant reason.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The preview or applied outcome JSON.</returns>
    public async ValueTask<JsonObject> GiveItemAsync(
        string characterName,
        AdminItemGrantSpec item,
        bool apply = false,
        string? confirmationToken = null,
        string? reason = null,
        CancellationToken cancellationToken = default)
    {
        var actor = await AdminChangeExecution.RequireAsync(executor, this._writeSettings, nameof(AdminRole.Operator), cancellationToken, "players_give_item").ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(characterName) || item is null)
        {
            throw new AdminOperationException("CharacterName and item are required.", AdminOperationErrorKind.InvalidInput);
        }

        if (bridge is not null)
        {
            AdminOperationExecutor.EnsureCanTargetPrivileged(
                actor,
                await bridge.IsPrivilegedCharacterAsync(characterName, cancellationToken).ConfigureAwait(false),
                characterName);
        }

        var args = new { characterName, item, reason };
        var change = new JsonObject
        {
            ["characterName"] = characterName,
            ["group"] = item.Group,
            ["number"] = item.Number,
            ["level"] = item.Level,
            ["reason"] = reason,
        };

        if (!apply)
        {
            return this._confirmations.Preview(actor, "players_give_item", args, change);
        }

        return await AdminChangeExecution.RunAsync(
            executor,
            this._confirmations,
            actor,
            nameof(AdminRole.Operator),
            "players_give_item",
            args,
            change,
            confirmationToken,
            async () =>
            {
                if (bridge is null)
                {
                    throw new AdminOperationException("Live game bridge is unavailable.", AdminOperationErrorKind.Unavailable);
                }

                if (!await bridge.GiveItemAsync(characterName, item, reason, cancellationToken).ConfigureAwait(false))
                {
                    throw new AdminResourceNotFoundException($"Player '{characterName}' is not online.", nameof(characterName));
                }
            },
            cancellationToken).ConfigureAwait(false);
    }
}
