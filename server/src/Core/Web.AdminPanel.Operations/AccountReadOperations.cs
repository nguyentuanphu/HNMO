// <copyright file="AccountReadOperations.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

using System.Threading;
using HNMO.DataModel.Entities;
using HNMO.Persistence.AdminAuth;

/// <summary>Read operations for accounts and soft-deleted accounts.</summary>
public sealed class AccountReadOperations(
    AdminOperationExecutor executor,
    AccountReadOperations.IAccountQuerySource? source = null)
{
    /// <summary>Abstraction for querying accounts.</summary>
    public interface IAccountQuerySource
    {
        /// <summary>Searches accounts matching <paramref name="query"/>.</summary>
        /// <param name="query">Optional filter.</param>
        /// <param name="offset">Page offset.</param>
        /// <param name="limit">Page size.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <returns>The matching accounts and total count.</returns>
        Task<(IReadOnlyList<Account> Items, int Total)> SearchAsync(string? query, int offset, int limit, CancellationToken cancellationToken);

        /// <summary>Gets an account by login name.</summary>
        /// <param name="loginName">The login name.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <returns>The account, or <c>null</c>.</returns>
        Task<Account?> GetByLoginNameAsync(string loginName, CancellationToken cancellationToken);

        /// <summary>Lists soft-deleted accounts.</summary>
        /// <param name="offset">Page offset.</param>
        /// <param name="limit">Page size.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <returns>The deleted accounts and total count.</returns>
        Task<(IReadOnlyList<Account> Items, int Total)> ListDeletedAsync(int offset, int limit, CancellationToken cancellationToken);

        /// <summary>Gets a character by exact name.</summary>
        /// <param name="characterName">The character name.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <returns>The character, or <c>null</c>.</returns>
        Task<Character?> GetCharacterByNameAsync(string characterName, CancellationToken cancellationToken)
            => Task.FromResult<Character?>(null);
    }

    /// <summary>Searches accounts (<c>Viewer</c>).</summary>
    /// <param name="query">Optional query.</param>
    /// <param name="offset">Zero-based offset.</param>
    /// <param name="limit">Page size (1..100).</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Paged result envelope.</returns>
    public async ValueTask<object> SearchAsync(string? query, int offset = 0, int limit = 25, CancellationToken cancellationToken = default)
    {
        await executor.RequireAsync(nameof(AdminRole.Viewer), cancellationToken, "accounts_search").ConfigureAwait(false);
        AdminReadResult.ValidatePage(offset, limit);
        if (source is null)
        {
            return AdminReadResult.Page(Array.Empty<object>(), 0, offset, limit);
        }

        var (items, total) = await source.SearchAsync(query, offset, limit, cancellationToken).ConfigureAwait(false);
        return AdminReadResult.Page(items.Select(a => new { a.LoginName, State = a.State.ToString() }), total, offset, limit);
    }

    /// <summary>Gets account details by login name (<c>Viewer</c>).</summary>
    /// <param name="loginName">The login name.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The account summary.</returns>
    public async ValueTask<object> GetAsync(string loginName, CancellationToken cancellationToken = default)
    {
        await executor.RequireAsync(nameof(AdminRole.Viewer), cancellationToken, "accounts_get").ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(loginName))
        {
            throw new AdminOperationException("Login name is required.", AdminOperationErrorKind.InvalidInput);
        }

        var account = source is null ? null : await source.GetByLoginNameAsync(loginName, cancellationToken).ConfigureAwait(false);
        if (account is null)
        {
            throw new AdminResourceNotFoundException($"Account '{loginName}' was not found.", nameof(loginName));
        }

        return new { account.LoginName, State = account.State.ToString(), account.EMail };
    }

    /// <summary>Lists soft-deleted accounts (<c>Operator</c>).</summary>
    /// <param name="offset">Zero-based offset.</param>
    /// <param name="limit">Page size (1..100).</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Paged result envelope.</returns>
    public async ValueTask<object> ListDeletedAsync(int offset = 0, int limit = 25, CancellationToken cancellationToken = default)
    {
        await executor.RequireAsync(nameof(AdminRole.Operator), cancellationToken, "accounts_deleted_list").ConfigureAwait(false);
        AdminReadResult.ValidatePage(offset, limit);
        if (source is null)
        {
            return AdminReadResult.Page(Array.Empty<object>(), 0, offset, limit);
        }

        var (items, total) = await source.ListDeletedAsync(offset, limit, cancellationToken).ConfigureAwait(false);
        return AdminReadResult.Page(items.Select(a => new { a.LoginName, State = a.State.ToString() }), total, offset, limit);
    }

    /// <summary>Gets character details by exact name (<c>Viewer</c>).</summary>
    /// <param name="characterName">The character name.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The character summary.</returns>
    public async ValueTask<object> GetCharacterAsync(string characterName, CancellationToken cancellationToken = default)
    {
        await executor.RequireAsync(nameof(AdminRole.Viewer), cancellationToken, "characters_get").ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(characterName))
        {
            throw new AdminOperationException("Character name is required.", AdminOperationErrorKind.InvalidInput);
        }

        if (source is null)
        {
            throw new AdminOperationException("Account query source is unavailable.", AdminOperationErrorKind.Unavailable);
        }

        var character = await source.GetCharacterByNameAsync(characterName, cancellationToken).ConfigureAwait(false)
            ?? throw new AdminResourceNotFoundException($"Character '{characterName}' was not found.", nameof(characterName));

        return new
        {
            character.Name,
            character.CharacterSlot,
            character.CreateDate,
            character.State,
            CurrentMap = character.CurrentMap?.Name.ToString(),
            character.PositionX,
            character.PositionY,
        };
    }
}
