// <copyright file="HostTimeZoneTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using HNMO.GameLogic.PlugIns;
using HNMO.Interfaces;

/// <summary>
/// Regression tests for i178: host timezone resolution via <see cref="HostSettings"/>.
/// </summary>
[TestFixture]
public class HostTimeZoneTests
{
    /// <summary>
    /// Null or whitespace delegates to <see cref="HostSettings.CurrentTimeZone"/> rather than hardcoding Sydney.
    /// </summary>
    [Test]
    public void ResolveTimeZone_NullOrEmpty_UsesHostCurrentTimeZone()
    {
        var expected = HostSettings.CurrentTimeZone();
        Assert.That(HnmoStateStore.ResolveTimeZone(null).Id, Is.EqualTo(expected.Id));
        Assert.That(HnmoStateStore.ResolveTimeZone("   ").Id, Is.EqualTo(expected.Id));
    }

    /// <summary>
    /// Explicit timezone IDs resolve directly, and unknown IDs fall back to local timezone.
    /// </summary>
    [Test]
    public void ResolveTimeZone_ExplicitAndFallback_MatchHostSettings()
    {
        var utc = HnmoStateStore.ResolveTimeZone("UTC");
        Assert.That(utc.Id, Is.EqualTo(TimeZoneInfo.Utc.Id));

        var fallback = HnmoStateStore.ResolveTimeZone("NoSuch/TimeZone_Test");
        Assert.That(fallback.Id, Is.EqualTo(TimeZoneInfo.Local.Id));
    }
}
