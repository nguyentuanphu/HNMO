// <copyright file="ServerWriteOperations.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

using System.Threading;
using HNMO.Interfaces;
using HNMO.Persistence.AdminAuth;

/// <summary>Audited write operations for starting, stopping, and messaging servers (§2.4.2).</summary>
public sealed class ServerWriteOperations(
    AdminOperationExecutor executor,
    IEnumerable<IManageableServer> servers)
{
    /// <summary>Starts a manageable server by ID (<c>Operator</c>).</summary>
    /// <param name="serverId">The server ID.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Outcome payload.</returns>
    public ValueTask<object> StartAsync(int serverId, CancellationToken cancellationToken = default)
        => executor.ExecuteAsync<object>(
            nameof(AdminRole.Operator),
            "server_start",
            new { serverId },
            async _ =>
            {
                var server = servers.FirstOrDefault(s => s.Id == serverId)
                    ?? throw new AdminResourceNotFoundException($"Server {serverId} was not found.", nameof(serverId));
                await server.StartAsync().ConfigureAwait(false);
                return new { serverId, state = server.ServerState.ToString() };
            },
            cancellationToken);

    /// <summary>Stops a manageable server by ID (<c>Operator</c>).</summary>
    /// <param name="serverId">The server ID.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Outcome payload.</returns>
    public ValueTask<object> StopAsync(int serverId, CancellationToken cancellationToken = default)
        => executor.ExecuteAsync<object>(
            nameof(AdminRole.Operator),
            "server_stop",
            new { serverId },
            async _ =>
            {
                var server = servers.FirstOrDefault(s => s.Id == serverId)
                    ?? throw new AdminResourceNotFoundException($"Server {serverId} was not found.", nameof(serverId));
                await server.ShutdownAsync().ConfigureAwait(false);
                return new { serverId, state = server.ServerState.ToString() };
            },
            cancellationToken);
}
