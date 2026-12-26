// <copyright file="HostSetupTimeZoneLabelTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using HNMO.Interfaces;
using HNMO.Web.AdminPanel.Auth;

/// <summary>Unit tests for DST-aware UTC offset formatting in <see cref="HostSetupEndpoints"/>.</summary>
[TestFixture]
public class HostSetupTimeZoneLabelTests
{
    /// <summary>Sydney shows UTC+11:00 in summer DST and UTC+10:00 in winter standard time.</summary>
    [Test]
    public void FormatCurrentTimeZoneLabelReflectsSydneySummerAndWinterOffset()
    {
        var sydney = HostSettings.ResolveTimeZone("Australia/Sydney");
        var summer = new DateTimeOffset(2026, 12, 27, 0, 0, 0, TimeSpan.Zero);
        var winter = new DateTimeOffset(2026, 6, 27, 0, 0, 0, TimeSpan.Zero);

        Assert.Multiple(() =>
        {
            Assert.That(HostSetupEndpoints.FormatCurrentTimeZoneLabel(sydney, summer), Does.StartWith("(UTC+11:00)"));
            Assert.That(HostSetupEndpoints.FormatCurrentTimeZoneLabel(sydney, winter), Does.StartWith("(UTC+10:00)"));
            Assert.That(HostSetupEndpoints.FormatCurrentTimeZoneLabel(TimeZoneInfo.Utc, summer), Does.StartWith("(UTC+00:00)"));
        });
    }
}
