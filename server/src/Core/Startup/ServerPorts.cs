// <copyright file="ServerPorts.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup;

using HNMO.DataModel.Configuration;
using HNMO.Persistence;

/// <summary>Moves the ports of all servers of a realm, so that the realms can run beside each other.</summary>
public static class ServerPorts
{
    /// <summary>The port at which a realm still has the ports of the first one.</summary>
    private const int FirstWebPort = 44406;

    /// <summary>Moves the ports of a realm once: only as long as a connect server has the port of the first realm.</summary>
    /// <param name="contextProvider">Gives the settings.</param>
    /// <param name="offset">The distance of the ports of this realm.</param>
    /// <returns><c>true</c>, if they moved.</returns>
    /// <exception cref="StartupCancelledException">A port would be outside of what is possible.</exception>
    public static async Task<bool> MoveOnceAsync(IPersistenceContextProvider contextProvider, int offset)
    {
        if (offset == 0)
        {
            return false;
        }

        using var context = contextProvider.CreateNewContext();
        List<ConnectServerDefinition> connectServers = [.. await context.GetAsync<ConnectServerDefinition>().ConfigureAwait(false)];
        if (!connectServers.Exists(x => x.ClientListenerPort == FirstWebPort))
        {
            return false;
        }

        foreach (var server in connectServers)
        {
            server.ClientListenerPort = Move(server.ClientListenerPort, offset);
        }

        foreach (var endpoint in (await context.GetAsync<GameServerDefinition>().ConfigureAwait(false)).SelectMany(x => x.Endpoints))
        {
            endpoint.NetworkPort = Move(endpoint.NetworkPort, offset);
        }

        foreach (var endpoint in (await context.GetAsync<ChatServerDefinition>().ConfigureAwait(false)).SelectMany(x => x.Endpoints))
        {
            endpoint.NetworkPort = Move(endpoint.NetworkPort, offset);
        }

        return await context.SaveChangesAsync().ConfigureAwait(false) ? true : throw new InvalidOperationException("The ports couldn't be saved.");
    }

    private static int Move(int port, int offset)
        => (long)port + offset is > 0 and <= ushort.MaxValue and var result ? (int)result : throw new StartupCancelledException($"The port {port} can't be moved by {offset}.");
}
