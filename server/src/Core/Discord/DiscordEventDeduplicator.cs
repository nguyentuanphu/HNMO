// <copyright file="DiscordEventDeduplicator.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Discord;

using System.Threading;

/// <summary>Deduplicates <c>MiniGameEntranceOpenedEvent</c> across levels within a 1-hour window (§5.2).</summary>
public sealed class DiscordEventDeduplicator
{
    private const long TicksPerMinute = 600_000_000L;
    private static readonly TimeSpan Retention = TimeSpan.FromHours(1);

    private readonly Lock _sync = new();
    private readonly Dictionary<(byte ServerId, string MiniGameType, long MinuteTicks), DateTime> _seen = new();

    /// <summary>Returns <c>true</c> if this opening has not yet been announced in the current 1-hour window.</summary>
    /// <param name="serverId">The server ID.</param>
    /// <param name="miniGameType">The mini-game type name.</param>
    /// <param name="enterEndsAtUtc">The entrance end UTC timestamp.</param>
    /// <param name="eventTimestampUtc">The event timestamp UTC.</param>
    /// <returns><c>true</c> if it should be announced.</returns>
    public bool TryMarkAnnounced(byte serverId, string miniGameType, DateTime enterEndsAtUtc, DateTime eventTimestampUtc)
    {
        var enterUtc = DateTime.SpecifyKind(enterEndsAtUtc, DateTimeKind.Utc);
        var nowUtc = DateTime.SpecifyKind(eventTimestampUtc, DateTimeKind.Utc);
        var flooredTicks = enterUtc.Ticks - (enterUtc.Ticks % TicksPerMinute);
        var key = (serverId, miniGameType ?? string.Empty, flooredTicks);

        lock (this._sync)
        {
            List<(byte, string, long)>? expired = null;
            foreach (var (existingKey, announcedAt) in this._seen)
            {
                if (nowUtc - announcedAt > Retention)
                {
                    expired ??= [];
                    expired.Add(existingKey);
                }
            }

            if (expired is not null)
            {
                foreach (var oldKey in expired)
                {
                    this._seen.Remove(oldKey);
                }
            }

            if (this._seen.ContainsKey(key))
            {
                return false;
            }

            this._seen[key] = nowUtc;
            return true;
        }
    }
}
