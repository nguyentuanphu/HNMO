// <copyright file="MultiVaultSwitchPostgreSqlTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.GameplayRules;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.EntityFramework;
using PersistenceIdentifiable = HNMO.Persistence.IIdentifiable;

/// <summary>
/// Verifies <see cref="MultiVaultPlugIn"/> keeps items and zen across all vault pages in PostgreSQL when a switch
/// save fails or the server stops mid-switch (<c>HNMO_TEST_POSTGRES</c>).
/// </summary>
[TestFixture]
[NonParallelizable]
internal class MultiVaultSwitchPostgreSqlTests : PlayerPostgreSqlTestBase
{
    /// <summary>
    /// Items and zen on every page remain intact in PostgreSQL after a failed save or mid-switch stop, and a
    /// previously unconfirmed page can still be opened afterwards.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task SwitchVault_PreservesItemsAndZenAcrossAllPagesOnFailureAndStopAsync()
    {
        var rowBackend = new PostgresHnmoPlayerStateRowBackend(this.DatabaseConnection);
        rowBackend.EnsureSchema();

        var plugIn = new MultiVaultPlugIn
        {
            Configuration = new MultiVaultConfiguration
            {
                DefaultVaultCount = 3,
                FileName = $"pg-vault-switch-{Guid.NewGuid():N}.json",
            },
        };

        var statePath = HnmoStateStore.ResolveStateFilePath(plugIn.Configuration.FileName)!;
        HnmoPlayerStateRowStoreRegistry.RegisterBackend(statePath, rowBackend);
        try
        {
            var player = await this.LoadAccountAsync("test0").ConfigureAwait(false);
            var itemDef = this.Configuration.Items.First(i => i.Width == 1 && i.Height <= 2);

            // Seed Page 0 with an item and 5,000 Zen.
            var item0 = player.PersistenceContext.CreateNew<Item>();
            item0.Definition = itemDef;
            item0.Durability = itemDef.Durability;
            item0.ItemSlot = 0;
            player.Account!.Vault!.Items.Add(item0);
            player.Account.Vault.Money = 5000;
            Assert.That(await player.SaveProgressAsync().ConfigureAwait(false), Is.True);
            var page0Id = ((PersistenceIdentifiable)player.Account.Vault).Id;

            // Open Page 1 and seed it with an item and 12,000 Zen.
            var (ok1, msg1) = await plugIn.SwitchVaultAsync(player, 1).ConfigureAwait(false);
            Assert.That(ok1, Is.True, msg1);
            var item1 = player.PersistenceContext.CreateNew<Item>();
            item1.Definition = itemDef;
            item1.Durability = itemDef.Durability;
            item1.ItemSlot = 1;
            player.Account.Vault!.Items.Add(item1);
            player.Account.Vault.Money = 12000;
            Assert.That(await player.SaveProgressAsync().ConfigureAwait(false), Is.True);
            var page1Id = ((PersistenceIdentifiable)player.Account.Vault).Id;

            // 1. Simulate save exception when switching 1 -> 0: account.Vault rolls back and PostgreSQL keeps both pages.
            CoinConcurrencyD5BatchATests.SaveOutcomeProxy.Install(
                player,
                onSave: () => ValueTask.FromException<bool>(new InvalidOperationException("db write error")));
            Assert.ThrowsAsync<InvalidOperationException>(async () => await plugIn.SwitchVaultAsync(player, 0).ConfigureAwait(false));
            Assert.That(((PersistenceIdentifiable)player.Account.Vault!).Id, Is.EqualTo(page1Id));

            // 2. Simulate stop between recording Page 2's id and saving its storage, then reload from PostgreSQL.
            var playerReloaded = await this.LoadAccountAsync("test0").ConfigureAwait(false);
            plugIn.StopAfterVaultPageIdSaved = () => true;
            Assert.ThrowsAsync<InvalidOperationException>(async () => await plugIn.SwitchVaultAsync(playerReloaded, 2).ConfigureAwait(false));
            plugIn.StopAfterVaultPageIdSaved = null;

            // 3. After reload, Page 2 can still be opened and Pages 0 & 1 still have all items and Zen in PostgreSQL.
            var playerAfterStop = await this.LoadAccountAsync("test0").ConfigureAwait(false);
            var (ok2, msg2) = await plugIn.SwitchVaultAsync(playerAfterStop, 2).ConfigureAwait(false);
            Assert.That(ok2, Is.True, msg2);

            using var verifyContext = this.ContextProvider.CreateNewPlayerContext(this.Configuration);
            var persistedPage0 = (await verifyContext.GetByIdAsync<ItemStorage>(page0Id).ConfigureAwait(false))!;
            var persistedPage1 = (await verifyContext.GetByIdAsync<ItemStorage>(page1Id).ConfigureAwait(false))!;
            Assert.That(persistedPage0.Money, Is.EqualTo(5000));
            Assert.That(persistedPage0.Items, Has.Count.EqualTo(1));
            Assert.That(persistedPage1.Money, Is.EqualTo(12000));
            Assert.That(persistedPage1.Items, Has.Count.EqualTo(1));
        }
        finally
        {
            HnmoPlayerStateRowStoreRegistry.ResetForTests();
        }
    }
}
