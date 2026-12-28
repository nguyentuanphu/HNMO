// <copyright file="ServerStatistics.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using HNMO.Interfaces;

/// <summary>Computes aggregate online player count and capacity across game servers (§5.2).</summary>
public static class ServerStatistics
{
    /// <summary>Sums <see cref="IManageableServer.CurrentConnections"/> across active game servers.</summary>
    /// <param name="servers">The manageable servers.</param>
    /// <returns>The total online player count.</returns>
    public static int GetOnlinePlayerCount(IEnumerable<IManageableServer> servers)
    {
        ArgumentNullException.ThrowIfNull(servers);
        return servers
            .Where(s => s.Type == ServerType.GameServer && s.ServerState != ServerState.Timeout)
            .Sum(s => s.CurrentConnections);
    }

    /// <summary>Sums <see cref="IManageableServer.MaximumConnections"/> across started game servers, or <c>null</c> if any is unlimited.</summary>
    /// <param name="servers">The manageable servers.</param>
    /// <returns>The clamped total capacity, or <c>null</c> if unlimited.</returns>
    public static int? GetPlayerCapacity(IEnumerable<IManageableServer> servers)
    {
        ArgumentNullException.ThrowIfNull(servers);
        long total = 0;
        foreach (var server in servers.Where(s => s.Type == ServerType.GameServer && s.ServerState == ServerState.Started))
        {
            if (server.MaximumConnections == int.MaxValue)
            {
                return null;
            }

            total += server.MaximumConnections;
        }

        return (int)Math.Min(total, int.MaxValue);
    }
}
