// <copyright file="HubStatistics.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic;

using System.Threading;
using HNMO.Interfaces;

/// <summary>
/// Counts what the statistics report for the HNMO developer's hub needs from the running game: logins, new characters and
/// the most players at once, per Sydney day and hour. Only numbers are kept, never who it was. Nothing is counted until
/// <see cref="Start"/> (a server with the hub switched off never starts it), and nothing here touches the disk: a
/// background service takes the numbers with <see cref="Take"/>.
/// </summary>
public static class HubStatistics
{
    private static readonly Lock Sync = new();
    private static readonly TimeZoneInfo Sydney = HnmoTime.ResolveZone(null);
    private static Dictionary<DateOnly, HubStatisticsCount> _counts = [];
    private static bool _isCollecting;

    /// <summary>Gets a value indicating whether the numbers are counted.</summary>
    public static bool IsCollecting => Volatile.Read(ref _isCollecting);

    /// <summary>Starts counting.</summary>
    public static void Start() => Volatile.Write(ref _isCollecting, true);

    /// <summary>Stops counting and forgets what wasn't taken.</summary>
    public static void Stop()
    {
        Volatile.Write(ref _isCollecting, false);
        Take();
    }

    /// <summary>Counts a login which reached the character selection (the caller leaves out bots and templates).</summary>
    /// <param name="nowUtc">The time; none: now.</param>
    public static void NoteLogin(DateTime? nowUtc = null) => Change(nowUtc, static (count, _) => count.Logins++);

    /// <summary>Counts a character a player created.</summary>
    /// <param name="nowUtc">The time; none: now.</param>
    public static void NoteNewCharacter(DateTime? nowUtc = null) => Change(nowUtc, static (count, _) => count.NewCharacters++);

    /// <summary>Notes the players in the game now, for the hour's and the day's highest number.</summary>
    /// <param name="realm">The players in this program.</param>
    /// <param name="folder">The players in every program of the folder, each account once.</param>
    /// <param name="nowUtc">The time; none: now.</param>
    public static void NoteOnline(int realm, int folder, DateTime? nowUtc = null)
        => Change(nowUtc, (count, hour) =>
        {
            count.Hours[hour] = Math.Max(count.Hours[hour] ?? 0, realm);
            count.FolderPeak = Math.Max(count.FolderPeak, folder);
        });

    /// <summary>Takes what was counted since the last call.</summary>
    /// <returns>The numbers per Sydney day.</returns>
    public static IReadOnlyDictionary<DateOnly, HubStatisticsCount> Take()
    {
        lock (Sync)
        {
            var taken = _counts;
            if (taken.Count > 0)
            {
                _counts = [];
            }

            return taken;
        }
    }

    /// <summary>
    /// The Sydney day and hour of a time. The hour which comes twice when summer time ends has one number, the hour which
    /// is left out when it begins never appears.
    /// </summary>
    /// <param name="utc">The time (UTC).</param>
    /// <returns>The day and the hour (0 to 23).</returns>
    public static (DateOnly Day, int Hour) SydneyTimeOf(DateTime utc)
    {
        var local = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), Sydney);
        return (DateOnly.FromDateTime(local), local.Hour);
    }

    private static void Change(DateTime? nowUtc, Action<HubStatisticsCount, int> change)
    {
        if (!IsCollecting)
        {
            return;
        }

        var (day, hour) = SydneyTimeOf(nowUtc ?? DateTime.UtcNow);
        lock (Sync)
        {
            if (!_counts.TryGetValue(day, out var count))
            {
                _counts.Add(day, count = new HubStatisticsCount());
            }

            change(count, hour);
        }
    }
}
