// <copyright file="SeasonDiagnostics.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System.Diagnostics;
using System.Threading;
using HNMO.GameLogic;
using HNMO.GameLogic.Offline;
using HNMO.Interfaces;

/// <summary>
/// What this season's server program really does at the moment. Every value is measured; what can't be measured isn't in here.
/// </summary>
/// <param name="Realm">The season of this program.</param>
/// <param name="Players">The players with a character in the game, without bots and without characters which play on offline.</param>
/// <param name="OfflinePlayers">The characters of real accounts which play on while their player is offline.</param>
/// <param name="Bots">The bots in the game.</param>
/// <param name="ActiveMaps">The maps (event copies included) with at least one of these characters on it.</param>
/// <param name="CpuPercent">The share of the whole computer's processor time this program used during the measurement.</param>
/// <param name="RamMb">The memory of this program, in megabytes.</param>
public sealed record SeasonDiagnostics(
    string Realm,
    int Players,
    int OfflinePlayers,
    int Bots,
    int ActiveMaps,
    double CpuPercent,
    long RamMb)
{
    /// <summary>How long the processor time is measured.</summary>
    internal static readonly TimeSpan CpuSampleTime = TimeSpan.FromMilliseconds(500);

    /// <summary>
    /// Measures this program.
    /// </summary>
    /// <param name="servers">The game servers of this program.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The measured values.</returns>
    public static async Task<SeasonDiagnostics> MeasureAsync(IEnumerable<IGameServer> servers, CancellationToken cancellationToken)
    {
        using var process = Process.GetCurrentProcess();
        var cpuBefore = process.TotalProcessorTime;
        var startedAt = Stopwatch.GetTimestamp();

        int players = 0, offlinePlayers = 0, bots = 0;
        var maps = new HashSet<GameMap>(ReferenceEqualityComparer.Instance);
        foreach (var provider in servers.OfType<IGameServerContextProvider>())
        {
            foreach (var player in await provider.Context.GetPlayersAsync().ConfigureAwait(false))
            {
                if (player.SelectedCharacter is null || player.Account is not { } account)
                {
                    continue; // still at the login or at the character selection
                }

                if (account.IsBot)
                {
                    bots++;
                }
                else if (player is OfflinePlayer)
                {
                    offlinePlayers++;
                }
                else
                {
                    players++;
                }

                if (player.CurrentMap is { } map)
                {
                    maps.Add(map);
                }
            }
        }

        await Task.Delay(CpuSampleTime, cancellationToken).ConfigureAwait(false);
        process.Refresh();
        var cpuPercent = CalculateCpuPercent(process.TotalProcessorTime - cpuBefore, Stopwatch.GetElapsedTime(startedAt), Environment.ProcessorCount);
        return new SeasonDiagnostics(
            HnmoSeasonInstance.Current,
            players,
            offlinePlayers,
            bots,
            maps.Count,
            cpuPercent,
            process.WorkingSet64 / (1024 * 1024));
    }

    /// <summary>
    /// Calculates the share of the whole computer's processor time.
    /// </summary>
    /// <param name="used">The processor time the program used.</param>
    /// <param name="elapsed">The time in which it was used.</param>
    /// <param name="processors">The number of processors.</param>
    /// <returns>The share in percent, from 0 to 100, with one decimal.</returns>
    internal static double CalculateCpuPercent(TimeSpan used, TimeSpan elapsed, int processors)
        => elapsed <= TimeSpan.Zero || processors <= 0
            ? 0
            : Math.Round(Math.Clamp(used / (elapsed * processors) * 100, 0, 100), 1);
}
