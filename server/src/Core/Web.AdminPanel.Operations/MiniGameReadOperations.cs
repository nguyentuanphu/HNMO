// <copyright file="MiniGameReadOperations.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

using System.Threading;
using HNMO.Persistence.AdminAuth;

/// <summary>Read operations for mini-game leaderboards (§2.4.2).</summary>
public sealed class MiniGameReadOperations(
    AdminOperationExecutor executor,
    MiniGameReadOperations.IMiniGameQuerySource? source = null)
{
    /// <summary>Abstraction for querying mini-game leaderboard entries.</summary>
    public interface IMiniGameQuerySource
    {
        /// <summary>Gets leaderboard entries.</summary>
        /// <param name="miniGameType">Optional mini-game type filter.</param>
        /// <param name="days">Optional trailing day window.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <returns>The leaderboard entries.</returns>
        Task<IReadOnlyList<object>> LeaderboardAsync(string? miniGameType, int? days, CancellationToken cancellationToken);
    }

    /// <summary>Gets mini-game leaderboard rankings (<c>Viewer</c>).</summary>
    /// <param name="miniGameType">Optional mini-game type filter.</param>
    /// <param name="days">Optional trailing day window.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The leaderboard envelope.</returns>
    public async ValueTask<object> LeaderboardAsync(
        string? miniGameType = null,
        int? days = null,
        CancellationToken cancellationToken = default)
    {
        await executor.RequireAsync(nameof(AdminRole.Viewer), cancellationToken).ConfigureAwait(false);
        if (days is < 1)
        {
            throw new AdminOperationException("Days must be at least 1.", AdminOperationErrorKind.InvalidInput);
        }

        if (source is null)
        {
            return AdminReadResult.Page(Array.Empty<object>(), 0, 0, 25);
        }

        var items = await source.LeaderboardAsync(miniGameType, days, cancellationToken).ConfigureAwait(false);
        return AdminReadResult.Page(items, items.Count, 0, Math.Max(items.Count, 1));
    }
}
