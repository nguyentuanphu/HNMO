// <copyright file="DiscordScheduledEventSync.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Discord;

/// <summary>Castle Siege Discord scheduled-event window normalization (§6).</summary>
public static class DiscordScheduledEventSync
{
    private static readonly TimeSpan MinimumLeadTime = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan DefaultDuration = TimeSpan.FromHours(2);

    /// <summary>Computes the normalized scheduled event window, or <c>null</c> if too close/past (§6).</summary>
    /// <param name="nextBattleStartUtc">Next battle start UTC.</param>
    /// <param name="nextBattleEndUtc">Optional next battle end UTC.</param>
    /// <param name="utcNow">Current UTC timestamp.</param>
    /// <returns>Normalized (<c>StartUtc</c>, <c>EndUtc</c>) or <c>null</c>.</returns>
    public static (DateTime StartUtc, DateTime EndUtc)? NormalizeWindow(
        DateTime nextBattleStartUtc,
        DateTime? nextBattleEndUtc,
        DateTime utcNow)
    {
        var start = DateTime.SpecifyKind(nextBattleStartUtc, DateTimeKind.Utc);
        var now = DateTime.SpecifyKind(utcNow, DateTimeKind.Utc);
        if (start <= now + MinimumLeadTime)
        {
            return null;
        }

        var end = nextBattleEndUtc is { } rawEnd
            ? DateTime.SpecifyKind(rawEnd, DateTimeKind.Utc)
            : start + DefaultDuration;

        if (end <= start)
        {
            end = start + DefaultDuration;
        }

        return (start, end);
    }
}
