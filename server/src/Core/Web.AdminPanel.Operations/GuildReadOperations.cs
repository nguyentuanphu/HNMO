// <copyright file="GuildReadOperations.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

using System.Threading;
using HNMO.Persistence.AdminAuth;

/// <summary>Read operations for guilds and guild search (§2.4.2).</summary>
public sealed class GuildReadOperations(
    AdminOperationExecutor executor,
    GuildReadOperations.IGuildQuerySource? source = null)
{
    /// <summary>Abstraction for querying guild data.</summary>
    public interface IGuildQuerySource
    {
        /// <summary>Gets guild details by exact name.</summary>
        /// <param name="name">The guild name.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <returns>The guild summary, or <c>null</c>.</returns>
        Task<object?> GetAsync(string name, CancellationToken cancellationToken);

        /// <summary>Searches guilds by text.</summary>
        /// <param name="text">Search text.</param>
        /// <param name="offset">Zero-based offset.</param>
        /// <param name="limit">Page size.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <returns>Matching guild rows and total count.</returns>
        Task<(IReadOnlyList<object> Items, int Total)> SearchAsync(string text, int offset, int limit, CancellationToken cancellationToken);
    }

    /// <summary>Gets guild details by exact name (<c>Viewer</c>).</summary>
    /// <param name="name">The guild name.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The guild payload.</returns>
    public async ValueTask<object> GetAsync(string name, CancellationToken cancellationToken = default)
    {
        await executor.RequireAsync(nameof(AdminRole.Viewer), cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new AdminOperationException("Guild name is required.", AdminOperationErrorKind.InvalidInput);
        }

        if (source is null)
        {
            throw new AdminOperationException("Guild query source is unavailable.", AdminOperationErrorKind.Unavailable);
        }

        return await source.GetAsync(name, cancellationToken).ConfigureAwait(false)
            ?? throw new AdminResourceNotFoundException($"Guild '{name}' was not found.", nameof(name));
    }

    /// <summary>Searches guilds by name (<c>Viewer</c>).</summary>
    /// <param name="text">Search text.</param>
    /// <param name="offset">Zero-based offset.</param>
    /// <param name="limit">Page size (1..100).</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The paginated guild list.</returns>
    public async ValueTask<object> SearchAsync(
        string text = "",
        int offset = 0,
        int limit = 50,
        CancellationToken cancellationToken = default)
    {
        await executor.RequireAsync(nameof(AdminRole.Viewer), cancellationToken).ConfigureAwait(false);
        if (offset < 0 || limit < 1 || limit > 100)
        {
            throw new AdminOperationException("Offset must be non-negative and limit must be in 1..100.", AdminOperationErrorKind.InvalidInput);
        }

        if (source is null)
        {
            return AdminReadResult.Page(Array.Empty<object>(), 0, offset, limit);
        }

        var (items, total) = await source.SearchAsync(text, offset, limit, cancellationToken).ConfigureAwait(false);
        return AdminReadResult.Page(items, total, offset, limit);
    }
}
