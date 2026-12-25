// <copyright file="TestPorts.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

using System.Net;
using System.Net.Sockets;

namespace HNMO.Launcher.Tests;

/// <summary>
/// Finds the ports of a server with all seasons. The ports are chosen together: when the game ports and the admin
/// ports are chosen one after the other, one season can get a game port which is the admin port of another one, and
/// then one of them doesn't start.
/// </summary>
internal static class TestPorts
{
    /// <summary>The distance from the first game port to the first admin port; no season has a game port there.</summary>
    internal const int AdminOffset = 20;

    /// <summary>The distance from the first game port to the port of the database.</summary>
    internal const int DatabaseOffset = 40;

    /// <summary>The distance from the first game port to the port of the website.</summary>
    internal const int WebOffset = 60;

    // The admin ports have some to spare for a program without a season.
    private static readonly int[] Offsets =
    [
        0, 100, 200, 300, 400,
        AdminOffset, AdminOffset + 1, AdminOffset + 2, AdminOffset + 3, AdminOffset + 4, AdminOffset + 5,
        DatabaseOffset,
        WebOffset,
    ];

    /// <summary>
    /// Finds free ports for the games, the admin panels and the database, which never overlap.
    /// </summary>
    /// <returns>The first game port, the first admin port and the port of the database.</returns>
    internal static (int Connect, int Admin, int Database) FindForAllSeasons()
    {
        for (var attempt = 0; attempt < 200; attempt++)
        {
            // Below the ports which Windows (from 49152) and Linux (from 32768) give to outgoing connections:
            // another program can take one of those between this check and the start.
            var first = Random.Shared.Next(21_000, 32_000);
            if (Offsets.All(offset => IsFree(first + offset)))
            {
                return (first, first + AdminOffset, first + DatabaseOffset);
            }
        }

        throw new InvalidOperationException("No free ports were found for a server with all seasons.");
    }

    /// <summary>
    /// Finds free ports as <see cref="FindForAllSeasons"/> does, with one for the website.
    /// </summary>
    /// <returns>The first game port, the first admin port and the ports of the database and the website.</returns>
    internal static (int Connect, int Admin, int Database, int Web) FindForAllSeasonsAndWeb()
    {
        var (connect, admin, database) = FindForAllSeasons();
        return (connect, admin, database, connect + WebOffset);
    }

    private static bool IsFree(int port)
    {
        try
        {
            using var listener = new TcpListener(IPAddress.Loopback, port);
            listener.Start();
            return true;
        }
        catch (SocketException)
        {
            return false;
        }
    }
}
