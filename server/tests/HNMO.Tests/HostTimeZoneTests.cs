// <copyright file="HostTimeZoneTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using HNMO.GameLogic.PlugIns;

/// <summary>
/// Regression tests for i178: host timezone resolution keeps Sydney when unset/unknown.
/// </summary>
[TestFixture]
public class HostTimeZoneTests
{
    /// <summary>
    /// Null, whitespace, or unknown timezone IDs keep Sydney (existing server schedules do not shift on upgrade).
    /// </summary>
    [Test]
    public void ResolveTimeZone_UnsetOrUnknown_KeepsSydney()
    {
        var sydney = TimeZoneInfo.FindSystemTimeZoneById("Australia/Sydney");
        Assert.That(HnmoStateStore.ResolveTimeZone(null).Id, Is.EqualTo(sydney.Id));
        Assert.That(HnmoStateStore.ResolveTimeZone("   ").Id, Is.EqualTo(sydney.Id));
        Assert.That(HnmoStateStore.ResolveTimeZone("NoSuch/TimeZone_Test").Id, Is.EqualTo(sydney.Id));
        Assert.That(HNMO.Interfaces.HostSettings.ResolveTimeZone(null).Id, Is.EqualTo(sydney.Id));
        Assert.That(HNMO.Interfaces.HostSettings.ResolveTimeZone("   ").Id, Is.EqualTo(sydney.Id));
        Assert.That(HNMO.Interfaces.HostSettings.ResolveTimeZone("NoSuch/TimeZone_Test").Id, Is.EqualTo(sydney.Id));
    }

    /// <summary>
    /// An explicit valid timezone ID resolves directly.
    /// </summary>
    [Test]
    public void ResolveTimeZone_ExplicitValid_ResolvesDirect()
    {
        var utc = HnmoStateStore.ResolveTimeZone("UTC");
        Assert.That(utc.Id, Is.EqualTo(TimeZoneInfo.Utc.Id));
    }

    /// <summary>
    /// An id of the other kind resolves to its zone, not to Sydney: IANA ids on Windows (the launcher runs without ICU
    /// there: the list of common zones covers it), Windows ids elsewhere. Negative control: an unknown id is still Sydney.
    /// </summary>
    [Test]
    public void ResolveTimeZone_OtherKindOfId_IsConvertedNotSydney()
    {
        var when = new DateTime(2026, 7, 1, 0, 0, 0, DateTimeKind.Utc);
        Assert.That(HNMO.Interfaces.HostSettings.ResolveTimeZone("Asia/Ho_Chi_Minh").GetUtcOffset(when), Is.EqualTo(TimeSpan.FromHours(7)));
        Assert.That(HNMO.Interfaces.HostSettings.ResolveTimeZone("SE Asia Standard Time").GetUtcOffset(when), Is.EqualTo(TimeSpan.FromHours(7)));
        Assert.That(HNMO.Interfaces.HostSettings.ResolveTimeZone("Australia/Perth").GetUtcOffset(when), Is.EqualTo(TimeSpan.FromHours(8)));
        Assert.That(HNMO.Interfaces.HostSettings.ResolveTimeZone("NoSuch/TimeZone_Test").GetUtcOffset(when), Is.EqualTo(TimeSpan.FromHours(10)));
    }

    /// <summary>
    /// Every zone of the built-in IANA to Windows list exists on this system under its Windows id (or its IANA id
    /// elsewhere) and has the same offsets as the IANA zone, in winter and in summer.
    /// </summary>
    [Test]
    public void CommonIanaToWindowsList_MatchesTheSystemZones()
    {
        // Legacy link names: a system with the slim tzdata package (Ubuntu CI) has no file for them. They stay in the list for
        // a host who typed one; the canonical zone of each is in the list too and is checked below.
        var legacyLinks = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Asia/Saigon", "Australia/Canberra" };
        var skipped = 0;
        foreach (var (iana, windows) in HNMO.Interfaces.HostSettings.CommonIanaToWindows)
        {
            TimeZoneInfo byIana;
            try
            {
                byIana = TimeZoneInfo.FindSystemTimeZoneById(iana);
            }
            catch (TimeZoneNotFoundException) when (legacyLinks.Contains(iana))
            {
                skipped++;
                continue;
            }

            var byWindows = OperatingSystem.IsWindows() ? TimeZoneInfo.FindSystemTimeZoneById(windows) : byIana;
            foreach (var when in new[] { new DateTime(2026, 1, 15, 12, 0, 0, DateTimeKind.Utc), new DateTime(2026, 7, 15, 12, 0, 0, DateTimeKind.Utc) })
            {
                Assert.That(byWindows.GetUtcOffset(when), Is.EqualTo(byIana.GetUtcOffset(when)), $"{iana} -> {windows} at {when:yyyy-MM-dd}");
            }
        }

        Assert.That(skipped, Is.LessThanOrEqualTo(legacyLinks.Count));
        Assert.That(HNMO.Interfaces.HostSettings.CommonIanaToWindows.Keys, Does.Contain("Asia/Ho_Chi_Minh").And.Contain("Australia/Sydney"), "the canonical zones are checked, not skipped");
    }
}
