// <copyright file="ServerReadOperations.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

using System.Threading;
using HNMO.Interfaces;
using HNMO.Persistence.AdminAuth;

/// <summary>Read operations for server overview and connection statistics.</summary>
public sealed class ServerReadOperations(
    AdminOperationExecutor executor,
    IEnumerable<IManageableServer> servers)
{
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
}
