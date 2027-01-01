// <copyright file="Row104HostFeatureTableTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System;
using System.Collections.Generic;
using HNMO.Integrity;
using HNMO.Web.AdminPanel.Services;
using NUnit.Framework;

/// <summary>Regression tests for Rows 104/105: read-only /licence table names and Explain() decision layers.</summary>
[TestFixture]
public class Row104HostFeatureTableTests
{
    /// <summary>Every HostFeatureRules.All item has friendly EN and VI menu names (never raw key).</summary>
    [Test]
    public void DisplayCatalog_CoversEveryFeatureWithFriendlyNames()
    {
        foreach (var feature in HostFeatureRules.All)
        {
            var meta = HostFeatureDisplayCatalog.Describe(feature.Key);
            Assert.That(meta.LabelEn, Is.Not.Null.And.Not.Empty.And.Not.EqualTo(feature.Key), $"Missing EN label for {feature.Key}");
            Assert.That(meta.LabelVi, Is.Not.Null.And.Not.Empty.And.Not.EqualTo(feature.Key), $"Missing VI label for {feature.Key}");
        }
    }

    /// <summary>Explain returns the exact winning source layer (host, notice, hub, or default).</summary>
    [Test]
    public void Explain_ReportsWinningSourceLayer()
    {
        var now = DateTimeOffset.UtcNow;
        var rules = new HostFeatureRules(
            isLinked: true,
            noticeEndsUtc: null,
            nowUtc: now,
            kindSwitches: new HostFeatureSwitches(new Dictionary<string, bool> { [HostFeatureKeys.WebMarket] = false }),
            hostSwitches: new HostFeatureSwitches(new Dictionary<string, bool> { [HostFeatureKeys.CashShop] = false }));

        Assert.That(rules.Explain(HostFeatureKeys.CashShop), Is.EqualTo((false, "host")));
        Assert.That(rules.Explain(HostFeatureKeys.WebMarket), Is.EqualTo((false, "hub")));
        Assert.That(rules.Explain(HostFeatureKeys.Rates), Is.EqualTo((true, "default")));

        var noticeRules = new HostFeatureRules(isLinked: false, noticeEndsUtc: now.AddDays(5), nowUtc: now);
        Assert.That(noticeRules.Explain(HostFeatureKeys.CashShop), Is.EqualTo((true, "notice")));
    }
}
