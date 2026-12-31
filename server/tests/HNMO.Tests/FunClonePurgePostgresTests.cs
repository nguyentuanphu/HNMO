// <copyright file="FunClonePurgePostgresTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.FunMode;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.EntityFramework;
using HNMO.Persistence.Initialization.VersionSeasonSix;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

/// <summary>
/// Verifies with PostgreSQL that purging Fun-Clone items deletes the database row (not leaving orphaned rows)
/// and that targeted account-ID lookup skips unrelated accounts.
/// </summary>
[TestFixture]
[NonParallelizable]
internal sealed class FunClonePurgePostgresTests
{
    private readonly string _dbName = $"fc_{Guid.NewGuid():N}"[..16];
    private string _serverConnection = string.Empty;
    private bool _created;

    [OneTimeSetUp]
    public async Task CreateDatabaseAsync()
    {
        var connection = Environment.GetEnvironmentVariable("HNMO_TEST_POSTGRES");
        if (string.IsNullOrWhiteSpace(connection) || connection.Trim() == "1")
        {
            Assert.Ignore("Set HNMO_TEST_POSTGRES to a PostgreSQL connection string to run these tests.");
        }

        this._serverConnection = connection!;
        this._created = true;
        await using var conn = new NpgsqlConnection(this._serverConnection);
        await conn.OpenAsync().ConfigureAwait(false);
        await using var cmd = new NpgsqlCommand($"CREATE DATABASE \"{this._dbName}\"", conn);
        await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
    }

    [OneTimeTearDown]
    public async Task DropDatabaseAsync()
    {
        if (!this._created)
        {
            return;
        }

        NpgsqlConnection.ClearAllPools();
        await using var conn = new NpgsqlConnection(this._serverConnection);
        await conn.OpenAsync().ConfigureAwait(false);
        await using var cmd = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{this._dbName}\" WITH (FORCE)", conn);
        await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
    }

    [Test]
    public async Task PurgeOfflineFunClone_DeletesItemRowFromPostgresAndKeepsNormalItems()
    {
        GiftItemRegistry.ResetForTests();
        var dbConn = new NpgsqlConnectionStringBuilder(this._serverConnection) { Database = this._dbName }.ConnectionString;
        using var connScope = ConnectionConfigurator.UseTemporarily(new OneDatabase(dbConn));
        var provider = new PersistenceContextProvider(NullLoggerFactory.Instance, null);
        await provider.ApplyAllPendingUpdatesAsync().ConfigureAwait(false);
        var initializer = new DataInitialization(provider, NullLoggerFactory.Instance);
        await initializer.CreateInitialDataAsync(1, false).ConfigureAwait(false);

        var clonedSerial = Guid.NewGuid();
        var normalSerial = Guid.NewGuid();
        FunCloneTag.Register(clonedSerial, bindToAccount: false, "LuckyX2", "system", "test", DateTimeOffset.UtcNow);

        Guid clonedItemId;
        Guid normalItemId;
        GameConfiguration gameConfig;
        using (var ctx = provider.CreateNewPlayerContext(null!))
        {
            gameConfig = (await ctx.GetAsync<GameConfiguration>().ConfigureAwait(false)).First();
            var def = gameConfig.Items.First();

            var accWithClone = ctx.CreateNew<Account>();
            accWithClone.LoginName = "clone1";
            accWithClone.PasswordHash = "hash";
            var ch = ctx.CreateNew<Character>();
            ch.Name = "CloneHero";
            ch.CharacterClass = gameConfig.CharacterClasses.First();
            ch.Inventory = ctx.CreateNew<ItemStorage>();
            var clonedItem = ctx.CreateNew<Item>();
            clonedItem.Definition = def;
            clonedItem.Serial = clonedSerial;
            ch.Inventory.Items.Add(clonedItem);
            accWithClone.Characters.Add(ch);

            var cleanAcc = ctx.CreateNew<Account>();
            cleanAcc.LoginName = "clean1";
            cleanAcc.PasswordHash = "hash";
            cleanAcc.Vault = ctx.CreateNew<ItemStorage>();
            var normalItem = ctx.CreateNew<Item>();
            normalItem.Definition = def;
            normalItem.Serial = normalSerial;
            cleanAcc.Vault.Items.Add(normalItem);

            await ctx.SaveChangesAsync().ConfigureAwait(false);
            clonedItemId = ((HNMO.Persistence.EntityFramework.Model.Item)clonedItem).Id;
            normalItemId = ((HNMO.Persistence.EntityFramework.Model.Item)normalItem).Id;
        }

        var serials = GiftItemRegistry.GetSerialsBySourcePrefix(FunCloneTag.SourcePrefix);
        Assert.That(serials, Contains.Item(clonedSerial));

        IReadOnlyList<Guid> matchedAccountIds;
        using (var idCtx = provider.CreateNewPlayerContext(null!))
        {
            matchedAccountIds = await idCtx.GetAccountIdsWithItemSerialsAsync(serials).ConfigureAwait(false);
        }

        Assert.That(matchedAccountIds, Has.Count.EqualTo(1));

        using (var accCtx = provider.CreateNewPlayerContext(gameConfig))
        {
            var acc = await accCtx.GetByIdAsync<Account>(matchedAccountIds[0]).ConfigureAwait(false);
            Assert.That(acc, Is.Not.Null);
            foreach (var ch in acc!.Characters)
            {
                var inv = ch.Inventory?.Items;
                if (inv is null)
                {
                    continue;
                }

                var toDelete = inv.Where(FunCloneTag.IsFunClone).ToList();
                foreach (var item in toDelete)
                {
                    inv.Remove(item);
                    await accCtx.DeleteAsync(item).ConfigureAwait(false);
                }
            }

            await accCtx.SaveChangesAsync().ConfigureAwait(false);
        }

        await using var sqlConn = new NpgsqlConnection(dbConn);
        await sqlConn.OpenAsync().ConfigureAwait(false);
        await using (var cmd = new NpgsqlCommand("""SELECT COUNT(*) FROM data."Item" WHERE "Id" = @id;""", sqlConn))
        {
            cmd.Parameters.AddWithValue("id", clonedItemId);
            var remaining = (long)(await cmd.ExecuteScalarAsync().ConfigureAwait(false))!;
            Assert.That(remaining, Is.EqualTo(0), "Purged Fun-Clone item row must be deleted, not orphaned.");
        }

        await using (var cmd = new NpgsqlCommand("""SELECT COUNT(*) FROM data."Item" WHERE "Id" = @id;""", sqlConn))
        {
            cmd.Parameters.AddWithValue("id", normalItemId);
            var remaining = (long)(await cmd.ExecuteScalarAsync().ConfigureAwait(false))!;
            Assert.That(remaining, Is.EqualTo(1), "Normal item row must stay untouched.");
        }
    }

    private sealed class OneDatabase(string connectionString) : IDatabaseConnectionSettingProvider
    {
        public Task? Initialization => null;

        public Task InitializeAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public ConnectionSetting GetConnectionSetting<TContextType>()
            where TContextType : DbContext
            => this.GetConnectionSetting(typeof(TContextType));

        public ConnectionSetting GetConnectionSetting(Type contextType)
            => new() { ContextTypeName = contextType.FullName, ConnectionString = connectionString, DatabaseEngine = DatabaseEngine.Npgsql };
    }
}
