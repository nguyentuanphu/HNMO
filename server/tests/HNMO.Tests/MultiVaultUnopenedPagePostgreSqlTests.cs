// <copyright file="MultiVaultUnopenedPagePostgreSqlTests.cs" company="HNMO">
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
/// Verifies <see cref="MultiVaultPlugIn"/> recovers when the server stops after saving a new vault page id
/// and before saving the storage itself in PostgreSQL (<c>HNMO_TEST_POSTGRES</c>).
/// </summary>
[TestFixture]
[NonParallelizable]
internal class MultiVaultUnopenedPagePostgreSqlTests : PlayerPostgreSqlTestBase
{
    /// <summary>
    /// If the server stops after recording a new page id and before saving its <see cref="ItemStorage"/>,
    /// the page can still be opened on the next attempt against PostgreSQL.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task SwitchVault_RecoversWhenServerStopsBetweenSavingPageIdAndStorageAsync()
    {
        var rowBackend = new PostgresHnmoPlayerStateRowBackend(this.DatabaseConnection);
        rowBackend.EnsureSchema();

        var plugIn = new MultiVaultPlugIn
        {
            Configuration = new MultiVaultConfiguration
            {
                DefaultVaultCount = 3,
                FileName = $"pg-vault-{Guid.NewGuid():N}.json",
            },
        };

        var statePath = HnmoStateStore.ResolveStateFilePath(plugIn.Configuration.FileName)!;
        HnmoPlayerStateRowStoreRegistry.RegisterBackend(statePath, rowBackend);
        try
        {
            var player1 = await this.LoadAccountAsync("test0").ConfigureAwait(false);

            // Simulate crash right after SaveAccountState records page 2's StorageId, before SaveProgressAsync writes ItemStorage.
            plugIn.StopAfterVaultPageIdSaved = () => true;
            Assert.ThrowsAsync<InvalidOperationException>(async () => await plugIn.SwitchVaultAsync(player1, 2).ConfigureAwait(false));
            plugIn.StopAfterVaultPageIdSaved = null;

            // Reload fresh player from PostgreSQL and retry opening page 2.
            var player2 = await this.LoadAccountAsync("test0").ConfigureAwait(false);
            var (ok, message) = await plugIn.SwitchVaultAsync(player2, 2).ConfigureAwait(false);
            Assert.That(ok, Is.True, message);
            Assert.That(player2.Account?.Vault, Is.Not.Null);

            using var verifyContext = this.ContextProvider.CreateNewPlayerContext(this.Configuration);
            var persisted = (await verifyContext.GetAccountByLoginNameAsync("test0").ConfigureAwait(false))!;
            var page2Id = ((PersistenceIdentifiable)player2.Account!.Vault!).Id;
            Assert.That(((PersistenceIdentifiable)persisted.Vault!).Id, Is.EqualTo(page2Id));
            Assert.That(await verifyContext.GetByIdAsync<ItemStorage>(page2Id).ConfigureAwait(false), Is.Not.Null);
        }
        finally
        {
            HnmoPlayerStateRowStoreRegistry.ResetForTests();
        }
    }
}
