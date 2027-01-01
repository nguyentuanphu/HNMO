// <copyright file="DeveloperFolderPortPlanner.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Interfaces;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net.NetworkInformation;

/// <summary>
/// Allocates collision-free port blocks for multiple HNMO server folders running concurrently on one
/// signed developer computer, covering web, admin, connect, game, and chat ports.
/// </summary>
public static class DeveloperFolderPortPlanner
{
    /// <summary>Environment variable carrying a folder's runtime port offset.</summary>
    public const string EnvironmentVariableName = "HNMO_PORT_OFFSET";

    /// <summary>Port step between concurrent server folders on one developer computer.</summary>
    public const int DefaultStep = 1000;

    /// <summary>Maximum automatic offset tried before giving up (<c>55432 + 10000 = 65432 &lt;= 65535</c>).</summary>
    public const int MaxOffset = 10000;

    /// <summary>File name inside <c>save/</c> persisting this folder's chosen port offset across restarts.</summary>
    public const string SavedOffsetFileName = "developer-port-offset.txt";

    /// <summary>Highest valid TCP/UDP port.</summary>
    public const int MaxAllowedPort = 65535;

    private static readonly int[] SeasonPortOffsets =
    [
        0,
        HnmoSeasonInstance.SeasonNinePortOffset,
        HnmoSeasonInstance.ArenaPortOffset,
        HnmoSeasonInstance.ClassicPortOffset,
    ];

    /// <summary>Reads a non-negative port offset from <see cref="EnvironmentVariableName"/>.</summary>
    /// <param name="getEnvironmentVariable">Optional env lookup (defaults to <see cref="Environment.GetEnvironmentVariable(string)"/>).</param>
    /// <returns>The parsed offset (&gt; 0), or <c>0</c> if absent/invalid.</returns>
    public static int ResolveRuntimePortOffset(Func<string, string?>? getEnvironmentVariable = null)
    {
        var read = getEnvironmentVariable ?? Environment.GetEnvironmentVariable;
        return int.TryParse(read(EnvironmentVariableName), NumberStyles.Integer, CultureInfo.InvariantCulture, out var offset)
            && offset > 0
            ? offset
            : 0;
    }

    /// <summary>Applies <paramref name="offset"/> to <paramref name="basePort"/> when within <c>1..65535</c>.</summary>
    /// <param name="basePort">Base TCP port.</param>
    /// <param name="offset">Non-negative folder offset.</param>
    /// <returns>The shifted port, or <paramref name="basePort"/> when <paramref name="offset"/> is 0 or would overflow.</returns>
    public static int ApplyOffset(int basePort, int offset)
        => offset > 0 && basePort > 0 && basePort + offset <= MaxAllowedPort
            ? basePort + offset
            : basePort;

    /// <summary>Collects currently bound TCP listener ports on the local computer.</summary>
    /// <returns>A set of bound TCP ports.</returns>
    public static IReadOnlySet<int> CollectBoundTcpPorts()
    {
        var ports = new HashSet<int>();
        try
        {
            foreach (var endpoint in IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners())
            {
                ports.Add(endpoint.Port);
            }
        }
        catch (NetworkInformationException)
        {
        }

        return ports;
    }

    /// <summary>
    /// Finds the smallest non-negative multiple of <see cref="DefaultStep"/> (up to <see cref="MaxOffset"/>)
    /// whose web, admin, connect, game, and chat ports across all 4 seasons do not collide with <paramref name="occupiedPorts"/>.
    /// </summary>
    /// <param name="occupiedPorts">Ports already bound on this computer.</param>
    /// <param name="baseWebPort">Base web bridge port (default 8080).</param>
    /// <param name="baseAdminPort">Base admin panel port (default 8095).</param>
    /// <param name="baseConnectPort">Base ConnectServer port (default 44406).</param>
    /// <param name="baseGameStartPort">Base GameServer start port (default 45901).</param>
    /// <param name="gameServerCount">Number of GameServer ports per season (default 6).</param>
    /// <param name="baseChatPort">Base ChatServer port (default 45980).</param>
    /// <returns>A collision-free offset (<c>0</c>, <c>1000</c>, <c>2000</c>, ...), or <c>0</c> if none fits.</returns>
    /// <summary>Reads a previously saved folder port offset from <c>save/developer-port-offset.txt</c>.</summary>
    public static int ReadSavedOffset(string? saveDirectory)
    {
        if (string.IsNullOrWhiteSpace(saveDirectory))
        {
            return 0;
        }

        try
        {
            var path = Path.Combine(saveDirectory, SavedOffsetFileName);
            if (!File.Exists(path))
            {
                return 0;
            }

            return int.TryParse(File.ReadAllText(path).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var offset)
                && offset > 0
                ? offset
                : 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return 0;
        }
    }

    /// <summary>Atomically saves the chosen folder port offset to <c>save/developer-port-offset.txt</c>.</summary>
    public static void SaveOffset(string? saveDirectory, int offset)
    {
        if (string.IsNullOrWhiteSpace(saveDirectory) || offset <= 0)
        {
            return;
        }

        try
        {
            Directory.CreateDirectory(saveDirectory);
            var path = Path.Combine(saveDirectory, SavedOffsetFileName);
            var temp = $"{path}.{Guid.NewGuid():N}.tmp";
            File.WriteAllText(temp, offset.ToString(CultureInfo.InvariantCulture));
            File.Move(temp, path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    public static int FindFreeOffset(
        IReadOnlySet<int> occupiedPorts,
        int baseWebPort = 8080,
        int baseAdminPort = 8095,
        int baseConnectPort = 44406,
        int baseGameStartPort = 45901,
        int gameServerCount = 6,
        int baseChatPort = 45980,
        int baseDatabasePort = 55432)
    {
        return TryFindFreeOffset(
            occupiedPorts,
            out var offset,
            baseWebPort,
            baseAdminPort,
            baseConnectPort,
            baseGameStartPort,
            gameServerCount,
            baseChatPort,
            baseDatabasePort)
            ? offset
            : 0;
    }

    /// <summary>
    /// Attempts to find a collision-free multiple of <see cref="DefaultStep"/> (up to <see cref="MaxOffset"/>).
    /// Returns <see langword="false"/> when no free block is available.
    /// </summary>
    public static bool TryFindFreeOffset(
        IReadOnlySet<int> occupiedPorts,
        out int offset,
        int baseWebPort = 8080,
        int baseAdminPort = 8095,
        int baseConnectPort = 44406,
        int baseGameStartPort = 45901,
        int gameServerCount = 6,
        int baseChatPort = 45980,
        int baseDatabasePort = 55432)
    {
        ArgumentNullException.ThrowIfNull(occupiedPorts);

        for (var candidate = 0; candidate <= MaxOffset; candidate += DefaultStep)
        {
            if (IsBlockFree(occupiedPorts, candidate, baseWebPort, baseAdminPort, baseConnectPort, baseGameStartPort, gameServerCount, baseChatPort, baseDatabasePort))
            {
                offset = candidate;
                return true;
            }
        }

        offset = 0;
        return false;
    }

    /// <summary>
    /// Returns <see langword="true"/> only when every port in the shifted block stays within <c>1..65535</c>.
    /// </summary>
    public static bool IsBlockInRange(
        int offset,
        int baseWebPort = 8080,
        int baseAdminPort = 8095,
        int baseConnectPort = 44406,
        int baseGameStartPort = 45901,
        int gameServerCount = 6,
        int baseChatPort = 45980,
        int baseDatabasePort = 55432)
    {
        if (offset < 0)
        {
            return false;
        }

        return IsBlockFree(EmptyPorts, offset, baseWebPort, baseAdminPort, baseConnectPort, baseGameStartPort, gameServerCount, baseChatPort, baseDatabasePort);
    }

    private static readonly HashSet<int> EmptyPorts = [];

    private static bool IsBlockFree(
        IReadOnlySet<int> occupiedPorts,
        int offset,
        int baseWebPort,
        int baseAdminPort,
        int baseConnectPort,
        int baseGameStartPort,
        int gameServerCount,
        int baseChatPort,
        int baseDatabasePort)
    {
        if (!IsPortFree(baseWebPort + offset)
            || (baseDatabasePort > 0 && !IsPortFree(baseDatabasePort + offset)))
        {
            return false;
        }

        for (var i = 0; i < SeasonPortOffsets.Length; i++)
        {
            var seasonOffset = SeasonPortOffsets[i];
            if (!IsPortFree(baseAdminPort + i + offset)
                || !IsPortFree(baseConnectPort + seasonOffset + offset)
                || !IsPortFree(baseChatPort + seasonOffset + offset))
            {
                return false;
            }

            if (baseConnectPort + seasonOffset - 1 + offset > 0 && !IsPortFree(baseConnectPort + seasonOffset - 1 + offset))
            {
                return false;
            }

            for (var gs = 0; gs < gameServerCount; gs++)
            {
                if (!IsPortFree(baseGameStartPort + seasonOffset + gs + offset))
                {
                    return false;
                }
            }
        }

        return true;

        bool IsPortFree(int port) => port is >= 1 and <= MaxAllowedPort && !occupiedPorts.Contains(port);
    }
}
