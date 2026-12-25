// <copyright file="SharedPlugInSettingsFallbackTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Api;

using System;
using System.Threading;
using System.Threading.Tasks;
using HNMO.GameLogic;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.Escrow;
using HNMO.GameLogic.PlugIns.ItemMarket;
using HNMO.GameLogic.PlugIns.JewelBank;
using HNMO.Interfaces;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.API;
using Moq;

/// <summary>
/// Verifies <see cref="PlugInSettings"/> routes shared host/website plug-ins through
/// <see cref="ISharedPlugInSettingsStore"/> first with fallback to local <see cref="PlugInConfiguration"/>,
/// and never consults the shared store for per-realm plug-ins.
/// </summary>
[TestFixture]
public class SharedPlugInSettingsFallbackTests
{
    /// <summary>Verifies a shared plug-in reads from the shared store first when present.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task SharedPlugInPrefersSharedStoreOverLocalAsync()
    {
        var persistence = new InMemoryPersistenceContextProvider();
        await SaveLocalAsync(persistence, typeof(WebsitePlugIn).GUID, isActive: true, "{\"adminPath\":\"local-panel\"}").ConfigureAwait(false);

        var shared = new InMemorySharedPlugInSettingsStore();
        await shared.UpsertAsync(new SharedPlugInSettingRecord(typeof(WebsitePlugIn).GUID, true, "{\"adminPath\":\"shared-panel\"}", DateTime.UtcNow)).ConfigureAwait(false);

        var active = await PlugInSettings.ReadActiveAsync<WebsiteConfiguration>(persistence, typeof(WebsitePlugIn), () => new WebsiteConfiguration(), AllowAllGate(), shared, CancellationToken.None).ConfigureAwait(false);
        var stored = await PlugInSettings.ReadStoredAsync<WebsiteConfiguration>(persistence, typeof(WebsitePlugIn), shared, CancellationToken.None).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(active, Is.Not.Null);
            Assert.That(active!.AdminPath, Is.EqualTo("shared-panel"));
            Assert.That(stored.Exists, Is.True);
            Assert.That(stored.IsActive, Is.True);
            Assert.That(stored.Settings!.AdminPath, Is.EqualTo("shared-panel"));
        });
    }

    /// <summary>Verifies an inactive shared row disables the plug-in without falling back to an active local row.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task InactiveSharedRowDoesNotFallBackToLocalAsync()
    {
        var persistence = new InMemoryPersistenceContextProvider();
        await SaveLocalAsync(persistence, typeof(WebsitePlugIn).GUID, isActive: true, "{\"adminPath\":\"local-panel\"}").ConfigureAwait(false);

        var shared = new InMemorySharedPlugInSettingsStore();
        await shared.UpsertAsync(new SharedPlugInSettingRecord(typeof(WebsitePlugIn).GUID, false, "{\"adminPath\":\"shared-panel\"}", DateTime.UtcNow)).ConfigureAwait(false);

        var active = await PlugInSettings.ReadActiveAsync<WebsiteConfiguration>(persistence, typeof(WebsitePlugIn), () => new WebsiteConfiguration(), AllowAllGate(), shared, CancellationToken.None).ConfigureAwait(false);
        var stored = await PlugInSettings.ReadStoredAsync<WebsiteConfiguration>(persistence, typeof(WebsitePlugIn), shared, CancellationToken.None).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(active, Is.Null);
            Assert.That(stored.Exists, Is.True);
            Assert.That(stored.IsActive, Is.False);
        });
    }

    /// <summary>Verifies a missing shared row falls back to the local <see cref="PlugInConfiguration"/> row.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task MissingSharedRowFallsBackToLocalAsync()
    {
        var persistence = new InMemoryPersistenceContextProvider();
        await SaveLocalAsync(persistence, typeof(WebsitePlugIn).GUID, isActive: true, "{\"adminPath\":\"local-only\"}").ConfigureAwait(false);

        var shared = new InMemorySharedPlugInSettingsStore();
        var active = await PlugInSettings.ReadActiveAsync<WebsiteConfiguration>(persistence, typeof(WebsitePlugIn), () => new WebsiteConfiguration(), AllowAllGate(), shared, CancellationToken.None).ConfigureAwait(false);
        var stored = await PlugInSettings.ReadStoredAsync<WebsiteConfiguration>(persistence, typeof(WebsitePlugIn), shared, CancellationToken.None).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(active, Is.Not.Null);
            Assert.That(active!.AdminPath, Is.EqualTo("local-only"));
            Assert.That(stored.Exists, Is.True);
            Assert.That(stored.IsActive, Is.True);
            Assert.That(stored.Settings!.AdminPath, Is.EqualTo("local-only"));
        });
    }

    /// <summary>Negative control: per-realm plug-ins must never read from the shared store even when bogus rows exist.</summary>
    /// <param name="realmPlugInType">Per-realm plug-in type to test.</param>
    /// <returns>A task representing the asynchronous test.</returns>
    [TestCase(typeof(MarketPlugIn))]
    [TestCase(typeof(EscrowContractsPlugIn))]
    [TestCase(typeof(JewelBankPlugIn))]
    [TestCase(typeof(CashShopFeaturePlugIn))]
    public async Task PerRealmPlugInNeverReadsFromSharedStoreAsync(Type realmPlugInType)
    {
        var persistence = new InMemoryPersistenceContextProvider();
        await SaveLocalAsync(persistence, realmPlugInType.GUID, isActive: true, "{\"enabled\":true}").ConfigureAwait(false);

        var shared = new InMemorySharedPlugInSettingsStore();
        await shared.UpsertAsync(new SharedPlugInSettingRecord(realmPlugInType.GUID, false, "{\"enabled\":false}", DateTime.UtcNow)).ConfigureAwait(false);

        var active = await PlugInSettings.ReadActiveAsync<DummyToggleConfig>(persistence, realmPlugInType, () => new DummyToggleConfig(), AllowAllGate(), shared, CancellationToken.None).ConfigureAwait(false);
        var stored = await PlugInSettings.ReadStoredAsync<DummyToggleConfig>(persistence, realmPlugInType, shared, CancellationToken.None).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(active, Is.Not.Null);
            Assert.That(active!.Enabled, Is.True);
            Assert.That(stored.Exists, Is.True);
            Assert.That(stored.IsActive, Is.True);
            Assert.That(stored.Settings!.Enabled, Is.True);
        });
    }

    private static async Task SaveLocalAsync(InMemoryPersistenceContextProvider persistence, Guid typeId, bool isActive, string json)
    {
        using var context = persistence.CreateNewTypedContext(typeof(PlugInConfiguration), false);
        var row = context.CreateNew<PlugInConfiguration>();
        row.TypeId = typeId;
        row.IsActive = isActive;
        row.CustomConfiguration = json;
        await context.SaveChangesAsync().ConfigureAwait(false);
    }

    private sealed class DummyToggleConfig
    {
        public bool Enabled { get; set; }
    }

    private static IHubFeatureGate AllowAllGate()
        => Mock.Of<IHubFeatureGate>(g =>
            g.IsFeatureAllowed(It.IsAny<string?>()) == true
            && g.IsFeatureAllowed(It.IsAny<string?>(), It.IsAny<DateTime?>()) == true);
}
