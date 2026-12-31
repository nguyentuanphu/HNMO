// <copyright file="BotHourReport.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots;

using System.Runtime.CompilerServices;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Bots.TestRuns;

/// <summary>
/// Counts how often the bots of a game server died and stood still without a reason, for one line per hour in the log.
/// </summary>
/// <param name="timeProvider">The time.</param>
internal sealed class BotHourReport(TimeProvider timeProvider)
{
    /// <summary>
    /// The time between two lines.
    /// </summary>
    internal static readonly TimeSpan Interval = TimeSpan.FromHours(1);

    private static readonly ConditionalWeakTable<IGameContext, BotHourReport> Reports = new();

    private readonly Lock _lock = new();

    private readonly Dictionary<string, int> _deaths = new(StringComparer.Ordinal);

    private readonly Dictionary<string, int> _stuck = new(StringComparer.Ordinal);

    private DateTimeOffset _since = timeProvider.GetUtcNow();

    /// <summary>
    /// Gets the number of deaths since the last line.
    /// </summary>
    internal int DeathCount
    {
        get
        {
            lock (this._lock)
            {
                return this._deaths.Values.Sum();
            }
        }
    }

    /// <summary>
    /// Gets the report of a game server.
    /// </summary>
    /// <param name="gameContext">The game server.</param>
    /// <returns>The report.</returns>
    public static BotHourReport Of(IGameContext gameContext)
        => Reports.GetValue(gameContext, context => new BotHourReport(context is BotTestWorld test ? test.Clock : TimeProvider.System));

    internal static BotHourReport CreateForTest(IGameContext gameContext, TimeProvider testTimeProvider)
    {
        var report = new BotHourReport(testTimeProvider);
        Reports.AddOrUpdate(gameContext, report);
        return report;
    }

    /// <summary>
    /// Counts a bot which a monster killed.
    /// </summary>
    /// <param name="map">The map.</param>
    public void AddDeath(GameMapDefinition? map) => this.Add(this._deaths, map);

    /// <summary>
    /// Counts a bot which stood still without a reason, until it was sent to another place.
    /// </summary>
    /// <param name="map">The map.</param>
    public void AddStuck(GameMapDefinition? map) => this.Add(this._stuck, map);

    /// <summary>
    /// Gets the line for the log, once an hour, and starts to count again.
    /// </summary>
    /// <param name="botCount">The number of bots which are online. Without any, there is no line, and the hour begins with the first one.</param>
    /// <returns>The line; <c>null</c>, if it isn't due.</returns>
    public string? TakeIfDue(int botCount)
    {
        lock (this._lock)
        {
            var now = timeProvider.GetUtcNow();
            if (botCount == 0 && this._deaths.Count == 0 && this._stuck.Count == 0)
            {
                this._since = now;
                return null;
            }

            if (now - this._since < Interval)
            {
                return null;
            }

            var line = $"{botCount} online, {Describe(this._deaths)} killed by monsters, {Describe(this._stuck)} times stuck";
            this._since = now;
            this._deaths.Clear();
            this._stuck.Clear();
            return line;
        }
    }

    private static string Describe(Dictionary<string, int> counts)
        => counts.Count == 0
            ? "0"
            : $"{counts.Values.Sum()} ({string.Join(", ", counts.OrderByDescending(c => c.Value).ThenBy(c => c.Key, StringComparer.Ordinal).Select(c => $"{c.Key} {c.Value}"))})";

    private void Add(Dictionary<string, int> counts, GameMapDefinition? map)
    {
        var name = map?.Name.ValueInNeutralLanguage ?? "unknown map";
        lock (this._lock)
        {
            counts[name] = counts.GetValueOrDefault(name) + 1;
        }
    }
}
