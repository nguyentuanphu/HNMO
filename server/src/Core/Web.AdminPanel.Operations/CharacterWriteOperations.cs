// <copyright file="CharacterWriteOperations.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

using System.Threading;
using HNMO.Persistence.AdminAuth;

/// <summary>Audited write operations for characters and online player moderation (§2.4.2).</summary>
public sealed class CharacterWriteOperations(
    AdminOperationExecutor executor,
    CharacterWriteOperations.ICharacterAdminBridge? bridge = null)
{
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
            async _ =>
            {
                if (bridge is null)
                {
                    throw new AdminOperationException("Character bridge is unavailable.", AdminOperationErrorKind.Unavailable);
                }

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
            async _ =>
            {
                if (string.IsNullOrWhiteSpace(reason))
                {
                    throw new AdminOperationException("Ban reason is required.", AdminOperationErrorKind.InvalidInput);
                }

                if (bridge is null)
                {
                    throw new AdminOperationException("Character bridge is unavailable.", AdminOperationErrorKind.Unavailable);
                }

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
            async _ =>
            {
                if (level > 15)
                {
                    throw new AdminOperationException("Item level must be between 0 and 15.", AdminOperationErrorKind.InvalidInput);
                }

                if (bridge is null)
                {
                    throw new AdminOperationException("Character bridge is unavailable.", AdminOperationErrorKind.Unavailable);
                }

                if (!await bridge.AddItemAsync(characterName, group, number, level, cancellationToken).ConfigureAwait(false))
                {
                    throw new AdminResourceNotFoundException($"Character '{characterName}' was not found.", nameof(characterName));
                }

                return new { characterName, group, number, level, added = true };
            },
            cancellationToken);
}
