// <copyright file="CharacterWriteOperations.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

using System.Text.Json.Nodes;
using System.Threading;
using HNMO.Persistence.AdminAuth;

/// <summary>Audited write operations for characters and online player moderation (§2.4.2).</summary>
public sealed class CharacterWriteOperations(
    AdminOperationExecutor executor,
    CharacterWriteOperations.ICharacterAdminBridge? bridge = null,
    AdminChangeConfirmation? confirmations = null,
    AdminWriteSettings? writeSettings = null)
{
    private readonly AdminChangeConfirmation _confirmations = confirmations ?? new AdminChangeConfirmation();
    private readonly AdminWriteSettings _writeSettings = writeSettings ?? new AdminWriteSettings();

    /// <summary>Abstraction for character updates, item grants, bans, and disconnects.</summary>
    public interface ICharacterAdminBridge
    {
        /// <summary>Disconnects an online player.</summary>
        /// <param name="characterName">The character name.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <returns><c>true</c> if disconnected.</returns>
        Task<bool> DisconnectAsync(string characterName, CancellationToken cancellationToken);

        /// <summary>Bans a player's account.</summary>
        /// <param name="characterName">The character name.</param>
        /// <param name="reason">The ban reason.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <returns><c>true</c> if banned.</returns>
        Task<bool> BanAsync(string characterName, string reason, CancellationToken cancellationToken);

        /// <summary>Adds an item to a character's inventory.</summary>
        /// <param name="characterName">The character name.</param>
        /// <param name="group">The item group.</param>
        /// <param name="number">The item number.</param>
        /// <param name="level">The item level.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <returns><c>true</c> if added.</returns>
        Task<bool> AddItemAsync(string characterName, byte group, short number, byte level, CancellationToken cancellationToken);

        /// <summary>Updates character fields using a JSON patch.</summary>
        /// <param name="characterName">The character name.</param>
        /// <param name="patch">The JSON merge patch.</param>
        /// <param name="reason">Optional reason.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <returns><c>true</c> if updated.</returns>
        Task<bool> UpdateCharacterAsync(string characterName, string patch, string? reason, CancellationToken cancellationToken)
            => Task.FromResult(false);

        /// <summary>Returns whether <paramref name="characterName"/> belongs to a privileged GM/Admin account.</summary>
        /// <param name="characterName">The character name.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <returns><c>true</c> if privileged.</returns>
        Task<bool> IsPrivilegedCharacterAsync(string characterName, CancellationToken cancellationToken)
            => Task.FromResult(false);
    }

    /// <summary>Disconnects an online player (<c>Operator</c>).</summary>
    /// <param name="characterName">The character name.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Outcome payload.</returns>
    public ValueTask<object> DisconnectAsync(string characterName, CancellationToken cancellationToken = default)
        => executor.ExecuteAsync<object>(
            nameof(AdminRole.Operator),
            "players_disconnect",
            new { characterName },
            async actor =>
            {
                if (string.IsNullOrWhiteSpace(characterName))
                {
                    throw new AdminOperationException("Character name is required.", AdminOperationErrorKind.InvalidInput);
                }

                if (bridge is null)
                {
                    throw new AdminOperationException("Character bridge is unavailable.", AdminOperationErrorKind.Unavailable);
                }

                AdminOperationExecutor.EnsureCanTargetPrivileged(
                    actor,
                    await bridge.IsPrivilegedCharacterAsync(characterName, cancellationToken).ConfigureAwait(false),
                    characterName);

                if (!await bridge.DisconnectAsync(characterName, cancellationToken).ConfigureAwait(false))
                {
                    throw new AdminResourceNotFoundException($"Player '{characterName}' is not online.", nameof(characterName));
                }

                return new { characterName, disconnected = true };
            },
            cancellationToken);

    /// <summary>Bans a player (<c>Operator</c>).</summary>
    /// <param name="characterName">The character name.</param>
    /// <param name="reason">The ban reason.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Outcome payload.</returns>
    public ValueTask<object> BanAsync(string characterName, string reason, CancellationToken cancellationToken = default)
        => executor.ExecuteAsync<object>(
            nameof(AdminRole.Operator),
            "players_ban",
            new { characterName, reason },
            async actor =>
            {
                if (string.IsNullOrWhiteSpace(characterName) || string.IsNullOrWhiteSpace(reason))
                {
                    throw new AdminOperationException("Character name and ban reason are required.", AdminOperationErrorKind.InvalidInput);
                }

                if (bridge is null)
                {
                    throw new AdminOperationException("Character bridge is unavailable.", AdminOperationErrorKind.Unavailable);
                }

                AdminOperationExecutor.EnsureCanTargetPrivileged(
                    actor,
                    await bridge.IsPrivilegedCharacterAsync(characterName, cancellationToken).ConfigureAwait(false),
                    characterName);

                if (!await bridge.BanAsync(characterName, reason, cancellationToken).ConfigureAwait(false))
                {
                    throw new AdminResourceNotFoundException($"Character '{characterName}' was not found.", nameof(characterName));
                }

                return new { characterName, banned = true };
            },
            cancellationToken);

    /// <summary>Adds an item to a character's inventory (<c>Operator</c>).</summary>
    /// <param name="characterName">The character name.</param>
    /// <param name="group">The item group.</param>
    /// <param name="number">The item number.</param>
    /// <param name="level">The item level.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Outcome payload.</returns>
    public ValueTask<object> AddItemAsync(string characterName, byte group, short number, byte level = 0, CancellationToken cancellationToken = default)
        => executor.ExecuteAsync<object>(
            nameof(AdminRole.Operator),
            "characters_add_item",
            new { characterName, group, number, level },
            async actor =>
            {
                if (string.IsNullOrWhiteSpace(characterName))
                {
                    throw new AdminOperationException("Character name is required.", AdminOperationErrorKind.InvalidInput);
                }

                if (level > 15)
                {
                    throw new AdminOperationException("Item level must be between 0 and 15.", AdminOperationErrorKind.InvalidInput);
                }

                if (bridge is null)
                {
                    throw new AdminOperationException("Character bridge is unavailable.", AdminOperationErrorKind.Unavailable);
                }

                AdminOperationExecutor.EnsureCanTargetPrivileged(
                    actor,
                    await bridge.IsPrivilegedCharacterAsync(characterName, cancellationToken).ConfigureAwait(false),
                    characterName);

                if (!await bridge.AddItemAsync(characterName, group, number, level, cancellationToken).ConfigureAwait(false))
                {
                    throw new AdminResourceNotFoundException($"Character '{characterName}' was not found.", nameof(characterName));
                }

                return new { characterName, group, number, level, added = true };
            },
            cancellationToken);

    /// <summary>Updates character fields using a JSON merge patch (<c>Operator</c>).</summary>
    /// <param name="characterName">The character name.</param>
    /// <param name="patch">The JSON merge patch.</param>
    /// <param name="apply"><c>false</c> returns a preview; <c>true</c> applies with <paramref name="confirmationToken"/>.</param>
    /// <param name="confirmationToken">Single-use confirmation token.</param>
    /// <param name="reason">Optional reason.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The preview or applied outcome JSON.</returns>
    public async ValueTask<JsonObject> UpdateAsync(
        string characterName,
        string patch,
        bool apply = false,
        string? confirmationToken = null,
        string? reason = null,
        CancellationToken cancellationToken = default)
    {
        var actor = await AdminChangeExecution.RequireAsync(executor, this._writeSettings, nameof(AdminRole.Operator), cancellationToken, "characters_update").ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(characterName))
        {
            throw new AdminOperationException("Character name is required.", AdminOperationErrorKind.InvalidInput);
        }

        if (bridge is not null)
        {
            AdminOperationExecutor.EnsureCanTargetPrivileged(
                actor,
                await bridge.IsPrivilegedCharacterAsync(characterName, cancellationToken).ConfigureAwait(false),
                characterName);
        }

        var patchNode = ConfigurationPatch.Parse(patch);
        var args = new { characterName, patch, reason };
        var change = new JsonObject
        {
            ["characterName"] = characterName,
            ["patch"] = patchNode.DeepClone(),
            ["reason"] = reason,
        };

        if (!apply)
        {
            return this._confirmations.Preview(actor, "characters_update", args, change);
        }

        return await AdminChangeExecution.RunAsync(
            executor,
            this._confirmations,
            actor,
            nameof(AdminRole.Operator),
            "characters_update",
            args,
            change,
            confirmationToken,
            async () =>
            {
                if (bridge is null)
                {
                    throw new AdminOperationException("Character bridge is unavailable.", AdminOperationErrorKind.Unavailable);
                }

                if (!await bridge.UpdateCharacterAsync(characterName, patch, reason, cancellationToken).ConfigureAwait(false))
                {
                    throw new AdminResourceNotFoundException($"Character '{characterName}' was not found.", nameof(characterName));
                }
            },
            cancellationToken).ConfigureAwait(false);
    }
}
