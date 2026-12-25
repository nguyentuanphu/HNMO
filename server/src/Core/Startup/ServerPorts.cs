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

    /// <summary>The port of the chat server of the first realm.</summary>
    private const int FirstChatPort = 45980;

    /// <summary>Moves the ports of a realm once: only as long as they are the ones of the first realm.</summary>
    /// <param name="contextProvider">Gives the settings.</param>
    /// <param name="offset">The distance of the ports of this realm.</param>
    /// <returns><c>true</c>, if any moved.</returns>
    /// <exception cref="StartupCancelledException">A port would be outside of what is possible.</exception>
    /// <remarks>Connect and game servers move together. The chat has its own check, because older versions didn't move it.</remarks>
    public static async Task<bool> MoveOnceAsync(IPersistenceContextProvider contextProvider, int offset)
    {
        if (offset == 0)
        {
            return false;
        }

        using var context = contextProvider.CreateNewContext();
        List<ConnectServerDefinition> connectServers = [.. await context.GetAsync<ConnectServerDefinition>().ConfigureAwait(false)];
        var moved = connectServers.Exists(x => x.ClientListenerPort == FirstWebPort);
        if (moved)
        {
            foreach (var server in connectServers)
            {
                server.ClientListenerPort = Move(server.ClientListenerPort, offset);
            }

            foreach (var endpoint in (await context.GetAsync<GameServerDefinition>().ConfigureAwait(false)).SelectMany(x => x.Endpoints))
            {
                endpoint.NetworkPort = Move(endpoint.NetworkPort, offset);
            }
        }

        foreach (var endpoint in (await context.GetAsync<ChatServerDefinition>().ConfigureAwait(false)).SelectMany(x => x.Endpoints).Where(x => x.NetworkPort == FirstChatPort))
        {
            endpoint.NetworkPort = Move(endpoint.NetworkPort, offset);
            moved = true;
        }

        if (moved && !await context.SaveChangesAsync().ConfigureAwait(false))
        {
            throw new InvalidOperationException("The ports couldn't be saved.");
        }

        return moved;
    }

    private static int Move(int port, int offset)
        => (long)port + offset is > 0 and <= ushort.MaxValue and var result ? (int)result : throw new StartupCancelledException($"The port {port} can't be moved by {offset}.");
}
