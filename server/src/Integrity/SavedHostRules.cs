// <copyright file="SavedHostRules.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Integrity;

using System;
using System.Collections.Concurrent;
using HNMO.Interfaces;

/// <summary>
/// The functions which this host may use, read from its save folder: for the launcher, which has no hub module. The game
/// servers use <see cref="HostFeatureRules"/> through their own source.
/// </summary>
public static class SavedHostRules
{
    private static readonly ConcurrentDictionary<string, bool> LastLinked =
        new(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);

    /// <summary>Gets or sets a replacement of the linked account's state (tests); its argument is the save folder.</summary>
    internal static Func<string, HostHubLinkStatus>? LinkStatusForTests { get; set; }

    /// <summary>Reads the rules.</summary>
    /// <param name="saveDirectory">The save folder.</param>
    /// <param name="nowUtc">The time now; <c>null</c> = the clock.</param>
    /// <returns>The rules in force.</returns>
    public static HostFeatureRules Read(string saveDirectory, DateTimeOffset? nowUtc = null)
    {
        var now = nowUtc ?? DateTimeOffset.UtcNow;
        var isLinked = IsLinked(saveDirectory);

        // No start is noted before the first start of the game server, which notes it: nothing is taken away until then.
        var noticeEnds = HostRulesNotice.EndsUtc(saveDirectory) is { } end
            ? new DateTimeOffset(DateTime.SpecifyKind(end, DateTimeKind.Utc))
            : DateTimeOffset.MaxValue;
        return new HostFeatureRules(isLinked, noticeEnds, now);
    }

    /// <summary>Determines whether the host may use a function.</summary>
    /// <param name="key">The function, one of <see cref="HostFeatureKeys"/>.</param>
    /// <param name="saveDirectory">The save folder.</param>
    /// <param name="nowUtc">The time now; <c>null</c> = the clock.</param>
    /// <returns><c>true</c>, when it may.</returns>
    public static bool IsAllowed(string key, string saveDirectory, DateTimeOffset? nowUtc = null) => Read(saveDirectory, nowUtc).IsAllowed(key);

    /// <summary>Forgets what was read before (tests).</summary>
    internal static void Forget() => LastLinked.Clear();

    private static bool IsLinked(string saveDirectory)
    {
        var folder = System.IO.Path.GetFullPath(saveDirectory);
        var status = LinkStatusForTests?.Invoke(folder) ?? new SeasonAdmissionService(folder).GetLinkStatus();
        if (status.Reason == HostAccountLinkStore.UnreadableReason)
        {
            // Another program holds the file for a moment. A linked host must not lose its public address because of that.
            return LastLinked.GetValueOrDefault(folder, true);
        }

        LastLinked[folder] = status.IsLinked;
        return status.IsLinked;
    }
}
