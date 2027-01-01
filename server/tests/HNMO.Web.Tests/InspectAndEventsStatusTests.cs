// <copyright file="InspectAndEventsStatusTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Bunit;
using HNMO.Web.AdminPanel.Pages;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;

/// <summary>
/// Verifies <c>QOL-AL-01</c>: <c>PlayerQol.{en,vi}.resx</c> EN/VI key parity (12 slots + events reminders),
/// zero GitHub links, zero retired terms, and <see cref="InspectAndEventsStatus"/> fail-closed rendering.
/// </summary>
[TestFixture]
public class InspectAndEventsStatusTests
{
    [Test]
    public void PlayerQolResx_HasEnViParity_12Slots_AndZeroHygieneViolations()
    {
        const string disallowedHost = "git" + "hub.com";
        var resDir = Path.GetFullPath(Path.Combine(NUnit.Framework.TestContext.CurrentContext.TestDirectory, "..", "..", "..", "..", "src", "Web", "AdminPanel", "Resources"));
        var enPath = Path.Combine(resDir, "PlayerQol.en.resx");
        var viPath = Path.Combine(resDir, "PlayerQol.vi.resx");

        Assert.That(File.Exists(enPath), Is.True, $"Missing {enPath}");
        Assert.That(File.Exists(viPath), Is.True, $"Missing {viPath}");

        static Dictionary<string, string> LoadResx(string path) =>
            XDocument.Load(path)
                .Root!
                .Elements("data")
                .ToDictionary(
                    e => e.Attribute("name")!.Value,
                    e => e.Element("value")!.Value,
                    StringComparer.Ordinal);

        var en = LoadResx(enPath);
        var vi = LoadResx(viPath);

        Assert.That(en.Keys, Is.EquivalentTo(vi.Keys));
        for (var i = 0; i < 12; i++)
        {
            Assert.That(en.ContainsKey($"Inspect_Slot_{i}"), Is.True, $"Missing Inspect_Slot_{i}");
        }

        foreach (var kv in en.Concat(vi))
        {
            Assert.That(string.IsNullOrWhiteSpace(kv.Value), Is.False, $"Empty value for {kv.Key}");
            Assert.That(kv.Value, Does.Not.Contain(disallowedHost).IgnoreCase);
            Assert.That(kv.Value, Does.Not.Contain("máy chủ").IgnoreCase);
            Assert.That(kv.Value, Does.Not.Contain("realm").IgnoreCase);
        }
    }

    [Test]
    public void InspectAndEventsStatus_RendersFailClosedSwitches_PrivacyToggle_AndEnViCopy()
    {
        var originalCulture = CultureInfo.CurrentUICulture;
        try
        {
            using var ctx = new Bunit.BunitContext();
            ctx.Services.AddSingleton<HNMO.Web.Shared.Services.NavigationHistory>();

            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi-VN");
            var cut = ctx.Render<InspectAndEventsStatus>();

            Assert.That(cut.Markup, Does.Not.Contain("git" + "hub.com"));
            Assert.That(cut.Find("#inspect-switch-badge").TextContent, Does.Contain("TẮT"));
            Assert.That(cut.Find("#events-switch-badge").TextContent, Does.Contain("TẮT"));

            var toggle = cut.Find("#player-hide-equipment-preview");
            toggle.Change(true);
            Assert.That(cut.Find("details.page-help").TextContent, Does.Contain("hideEquipment"));
        }
        finally
        {
            CultureInfo.CurrentUICulture = originalCulture;
        }
    }

    [Test]
    public void AddPortalQolServices_SharesStateRowPrivacyStoreWithGameSocket()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        HNMO.Web.Api.PlayerInspectEndpoints.AddPortalQolServices(services);
        using var provider = services.BuildServiceProvider();

        var webStore = provider.GetRequiredService<HNMO.GameLogic.Inspect.IPlayerInspectPrivacyStore>();
        Assert.That(webStore, Is.InstanceOf<HNMO.GameLogic.Inspect.StateRowPlayerInspectPrivacyStore>());

        var statePath = Path.Combine(AppContext.BaseDirectory, "save", HNMO.GameLogic.PlugIns.HnmoStateStore.StateFileName);
        var gameBackend = HNMO.Persistence.HnmoPlayerStateRowStoreRegistry.GetBackend(statePath);
        var gameStore = new HNMO.GameLogic.Inspect.StateRowPlayerInspectPrivacyStore(gameBackend);

        webStore.SetHideEquipment("s9", "acct_di_test", "DiHero", hideEquipment: true, applyToAccount: false, DateTime.UtcNow);
        Assert.That(gameStore.GetHideEquipment("s9", "acct_di_test", "DiHero"), Is.True);

        gameStore.SetHideEquipment("s9", "acct_di_test", "DiHero", hideEquipment: false, applyToAccount: false, DateTime.UtcNow);
        Assert.That(webStore.GetHideEquipment("s9", "acct_di_test", "DiHero"), Is.False);
    }
}
