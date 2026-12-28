// <copyright file="ServerReadOperations.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

using System.Threading;
using HNMO.Interfaces;
using HNMO.Persistence.AdminAuth;

/// <summary>Read operations for server overview, diagnostics, online players, and connection statistics.</summary>
public sealed class ServerReadOperations(
    AdminOperationExecutor executor,
    IEnumerable<IManageableServer> servers,
    ServerReadOperations.IPlayerQuerySource? playerSource = null)
{
    /// <summary>Abstraction for querying online players across servers.</summary>
    public interface IPlayerQuerySource
    {
        /// <summary>Lists online players with optional filters.</summary>
        /// <param name="serverId">Optional server identifier.</param>
        /// <param name="mapNumber">Optional map number.</param>
        /// <param name="guildName">Optional guild name.</param>
        /// <param name="offset">Zero-based offset.</param>
        /// <param name="limit">Page size.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <returns>Matching player entries and total count.</returns>
        Task<(IReadOnlyList<object> Items, int Total)> ListPlayersAsync(
            int? serverId,
            int? mapNumber,
            string? guildName,
            int offset,
            int limit,
            CancellationToken cancellationToken);
    }

    /// <summary>Returns an overview of all manageable servers (<c>Viewer</c>).</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The server overview envelope.</returns>
    public async ValueTask<object> GetOverviewAsync(CancellationToken cancellationToken = default)
    {
        await executor.RequireAsync(nameof(AdminRole.Viewer), cancellationToken).ConfigureAwait(false);
        var items = servers.Select(s => new
        {
            s.Id,
            s.Description,
            Type = s.Type.ToString(),
            State = s.ServerState.ToString(),
            s.CurrentConnections,
            s.MaximumConnections,
        }).ToList();

        return AdminReadResult.Page(items, items.Count, offset: 0, limit: Math.Max(items.Count, 1));
    }

    /// <summary>Returns aggregate online player and capacity statistics (<c>Viewer</c>).</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The aggregate statistics.</returns>
    public async ValueTask<object> GetStatisticsAsync(CancellationToken cancellationToken = default)
    {
        await executor.RequireAsync(nameof(AdminRole.Viewer), cancellationToken).ConfigureAwait(false);
        var list = servers.ToList();
        var online = list.Where(s => s.Type == ServerType.GameServer && s.ServerState != ServerState.Timeout).Sum(s => s.CurrentConnections);
        var started = list.Where(s => s.Type == ServerType.GameServer && s.ServerState == ServerState.Started).ToList();
        int? capacity = started.Any(s => s.MaximumConnections == int.MaxValue)
            ? null
            : (int)Math.Min(started.Sum(s => (long)s.MaximumConnections), int.MaxValue);

        return new
        {
            onlinePlayers = online,
            playerCapacity = capacity,
            serverCount = list.Count,
        };
    }

    /// <summary>Runs basic server health diagnostics (<c>Viewer</c>).</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The diagnostics summary.</returns>
    public async ValueTask<object> DiagnosticsAsync(CancellationToken cancellationToken = default)
    {
        await executor.RequireAsync(nameof(AdminRole.Viewer), cancellationToken).ConfigureAwait(false);
        var list = servers.ToList();
        return new
        {
            status = "ok",
            totalServers = list.Count,
            startedServers = list.Count(s => s.ServerState == ServerState.Started),
            totalConnections = list.Sum(s => s.CurrentConnections),
            checkedAtUtc = DateTimeOffset.UtcNow,
        };
    }

    /// <summary>Lists online players with optional filters (<c>Viewer</c>).</summary>
    /// <param name="serverId">Optional server identifier.</param>
    /// <param name="mapNumber">Optional map number.</param>
    /// <param name="guildName">Optional guild name.</param>
    /// <param name="offset">Zero-based offset.</param>
    /// <param name="limit">Page size (1..100).</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The paginated player list.</returns>
    public async ValueTask<object> PlayersAsync(
        int? serverId = null,
        int? mapNumber = null,
        string? guildName = null,
        int offset = 0,
        int limit = 50,
        CancellationToken cancellationToken = default)
    {
        await executor.RequireAsync(nameof(AdminRole.Viewer), cancellationToken).ConfigureAwait(false);
        if (offset < 0 || limit < 1 || limit > 100)
        {
            throw new AdminOperationException("Offset must be non-negative and limit must be in 1..100.", AdminOperationErrorKind.InvalidInput);
        }

        if (playerSource is null)
        {
            return AdminReadResult.Page(Array.Empty<object>(), 0, offset, limit);
        }

        var (items, total) = await playerSource.ListPlayersAsync(serverId, mapNumber, guildName, offset, limit, cancellationToken).ConfigureAwait(false);
        return AdminReadResult.Page(items, total, offset, limit);
    }
}
