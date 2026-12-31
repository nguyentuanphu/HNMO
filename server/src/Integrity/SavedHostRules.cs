// <copyright file="SavedHostRules.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Integrity;

using System;
using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;
using HNMO.Interfaces;
using HNMO.Security.Core;

/// <summary>
/// The functions which this host may use, read from its save folder: for the launcher, which has no hub module. The game
/// servers use <see cref="HostFeatureRules"/> through their own source.
/// </summary>
public static class SavedHostRules
{
    private static readonly ConcurrentDictionary<string, bool> LastLinked =
        new(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);

    private static readonly ConcurrentDictionary<string, HostRuleClaims?> LastSwitches = new(LastLinked.Comparer);

    /// <summary>Gets or sets a replacement of the Hub's public key (tests).</summary>
    internal static byte[]? PublicKeyForTests { get; set; }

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
        return SignedHostSwitches.ToRules(isLinked, noticeEnds, now, ReadSwitches(System.IO.Path.GetFullPath(saveDirectory)));
    }

    /// <summary>Reads the rules for season admission without the pre-notice fallback (linked = on, not linked = off, host switch wins).</summary>
    internal static HostFeatureRules ReadForAdmission(string saveDirectory, bool isLinked, DateTimeOffset nowUtc)
        => SignedHostSwitches.ToRules(isLinked, noticeEndsUtc: null, nowUtc, ReadSwitches(System.IO.Path.GetFullPath(saveDirectory)));

    /// <summary>Determines whether the host may use a function.</summary>
    /// <param name="key">The function, one of <see cref="HostFeatureKeys"/>.</param>
    /// <param name="saveDirectory">The save folder.</param>
    /// <param name="nowUtc">The time now; <c>null</c> = the clock.</param>
    /// <returns><c>true</c>, when it may.</returns>
    public static bool IsAllowed(string key, string saveDirectory, DateTimeOffset? nowUtc = null) => Read(saveDirectory, nowUtc).IsAllowed(key);

    /// <summary>Forgets what was read before (tests).</summary>
    internal static void Forget()
    {
        LastLinked.Clear();
        LastSwitches.Clear();
    }

    private static HostRuleClaims? ReadSwitches(string folder)
    {
        var path = System.IO.Path.Combine(folder, "developer-hub.json");
        try
        {
            if (!System.IO.File.Exists(path))
            {
                return null;
            }

            var root = JsonNode.Parse(System.IO.File.ReadAllText(path)) as JsonObject;
            var policy = (root?["FeaturePolicy"] ?? root?["featurePolicy"]) as JsonObject;
            return LastSwitches[folder] = SignedHostSwitches.Read(policy, HostMachineIdentity.MachineId, HostMachineIdentity.LegacyMachineId, PublicKeyForTests);
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or JsonException)
        {
            // The game server writes the file at this moment: what was read before still counts.
            return LastSwitches.GetValueOrDefault(folder);
        }
    }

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
