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
}
