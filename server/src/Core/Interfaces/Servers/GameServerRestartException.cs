// <copyright file="GameServerRestartException.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

/// <summary>Game servers didn't start again.</summary>
/// <param name="failedCount">The number of these servers.</param>
/// <param name="totalCount">The number of all servers which had to start.</param>
/// <param name="failedServers">The servers which didn't start.</param>
/// <remarks>Each entry in <paramref name="failedServers"/> is the server's description, or <c>GameServer &lt;id&gt;</c> when it has none.</remarks>
public class GameServerRestartException(int failedCount, int totalCount, IReadOnlyList<string> failedServers)
    : InvalidOperationException($"{failedCount} of {totalCount} game servers didn't start again: {string.Join(", ", failedServers)}.")
{
    /// <summary>Gets the number of servers which didn't start.</summary>
    public int FailedCount { get; } = failedCount;

    /// <summary>Gets the number of all servers which had to start.</summary>
    public int TotalCount { get; } = totalCount;

    /// <summary>Gets the servers which didn't start.</summary>
    public IReadOnlyList<string> FailedServers { get; } = failedServers;
}
