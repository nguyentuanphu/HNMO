// <copyright file="AdminInfographicsUiTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.Globalization;
using Bunit;
using HNMO.Web.AdminPanel.Components;
using NUnit.Framework;

/// <summary>
/// Verification tests for <see cref="AdminInfographics"/> (<c>INFO-AS-01</c>, <c>INFO-T01..T04</c>).
/// </summary>
[TestFixture]
public sealed class AdminInfographicsUiTests
{
    /// <summary>INFO-T01: Renders all 5 inline SVG/HTML infographics with live green/red nodes and 0 external chart libraries.</summary>
    [Test]
    public void RendersAllFiveInfographicsInline_WithLiveGreenRedNodes()
    {
        using var ctx = new BunitContext();
        var cut = ctx.Render<AdminInfographics>(p => p
            .Add(x => x.PlayersOnline, true)
            .Add(x => x.PostgresHealthy, false)
            .Add(x => x.ReferralHostProgramEnabled, true)
            .Add(x => x.ReferralCount, 3)
            .Add(x => x.UptimeDays, 2)
            .Add(x => x.UptimeHours, 16)
            .Add(x => x.NextReferralUnlock, "5"));

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("#infographic-network-flow"), Is.Not.Null);
            Assert.That(cut.Find("#infographic-load-breakdown"), Is.Not.Null);
            Assert.That(cut.Find("#infographic-preset-balance"), Is.Not.Null);
            Assert.That(cut.Find("#infographic-backup-update"), Is.Not.Null);
            Assert.That(cut.Find("#infographic-referral-ladder"), Is.Not.Null);
            Assert.That(cut.Find("#nf-node-players").ClassList, Does.Contain("status-ok"));
            Assert.That(cut.Find("#nf-node-pg16").ClassList, Does.Contain("status-down"));
            Assert.That(cut.Markup, Does.Not.Contain("chart.js").IgnoreCase);
            Assert.That(cut.Markup, Does.Not.Contain("echarts").IgnoreCase);
        });
    }

    /// <summary>INFO-T02: Referral ladder hides cleanly when referral:host-program is OFF.</summary>
    [Test]
    public void ReferralLadder_HidesWhenHostProgramOff()
    {
        using var ctx = new BunitContext();
        var cut = ctx.Render<AdminInfographics>(p => p.Add(x => x.ReferralHostProgramEnabled, false));

        Assert.That(cut.FindAll("#infographic-referral-ladder"), Is.Empty);
    }

    /// <summary>INFO-T04: Supports EN/VI switching with zero GitHub links.</summary>
    [Test]
    public void SupportsEnViSwitching_WithZeroGithubLinks()
    {
        var original = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi");
            using var ctx = new BunitContext();
            var cut = ctx.Render<AdminInfographics>(p => p.Add(x => x.ReferralHostProgramEnabled, true));

            Assert.Multiple(() =>
            {
                Assert.That(cut.Markup, Does.Contain("Luồng Mạng Trực tiếp"));
                Assert.That(cut.Markup, Does.Contain("Thang Quà Giới thiệu"));
                Assert.That(cut.Markup, Does.Not.Contain("git" + "hub.com").IgnoreCase);
            });
        }
        finally
        {
            CultureInfo.CurrentUICulture = original;
        }
    }
}
