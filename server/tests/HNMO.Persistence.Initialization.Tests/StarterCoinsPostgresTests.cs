// <copyright file="StarterCoinsPostgresTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using Microsoft.Extensions.Logging.Abstractions;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.Persistence.EntityFramework;

/// <summary>
/// Real PostgreSQL tests for <c>i015</c>: repeatable-read account overview snapshot and
/// idempotent welcome grant reference checks.
/// </summary>
[TestFixture]
[NonParallelizable]
internal class StarterCoinsPostgresTests
{
    private const string Login = "starterpg";

    private PersistenceContextProvider _provider = null!;
    private GameConfiguration _configuration = null!;

    /// <summary>Creates the database from migrations and Season 6 data when <c>HNMO_TEST_POSTGRES=1</c>.</summary>
    /// <returns>A task.</returns>
    [OneTimeSetUp]
    public async Task CreateDatabaseAsync()
    {
        if (Environment.GetEnvironmentVariable("HNMO_TEST_POSTGRES") != "1")
        {
            Assert.Ignore("Needs a PostgreSQL database; set HNMO_TEST_POSTGRES=1.");
        }

        HNMO.PlugIns.JsonConverterRegistry.RegisterConverter(new HNMO.Persistence.EntityFramework.Json.BinaryAsHexJsonConverter());
        var recreate = new PersistenceContextProvider(new NullLoggerFactory(), null);
        using (await recreate.ReCreateDatabaseAsync().ConfigureAwait(false))
        {
        }

        this._provider = new PersistenceContextProvider(new NullLoggerFactory(), null);
        await new VersionSeasonSix.DataInitialization(this._provider, new NullLoggerFactory()).CreateInitialDataAsync(1, true).ConfigureAwait(false);
        var source = new GameConfigurationDataSource(new NullLogger<GameConfigurationDataSource>(), this._provider);
        this._configuration = (GameConfiguration)await source.GetOwnerAsync().ConfigureAwait(false);
    }

    /// <summary>Gives each test a fresh account.</summary>
    /// <returns>A task.</returns>
    [SetUp]
    public async Task CreateAccountAsync()
    {
        using var context = this._provider.CreateNewPlayerContext(this._configuration);
        if (await context.GetAccountByLoginNameAsync(Login).ConfigureAwait(false) is { } old)
        {
            await context.DeleteAsync(old).ConfigureAwait(false);
            await context.SaveChangesAsync().ConfigureAwait(false);
        }

        var account = context.CreateNew<Account>();
        account.LoginName = Login;
        account.PasswordHash = BCrypt.Net.BCrypt.HashPassword("secret123");
        account.EMail = "starterpg@example.com";
        account.WCoinC = 100;
        await context.SaveChangesAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// i393: a database which was made anew (a first setup, or a restored backup file, which keeps the balances but not
    /// who got coins) has nobody who missed the welcome coins: its accounts must not get them a second time.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task NewDatabaseHasNoMissedWelcomeCoinsAsync()
    {
        using var database = new EntityDataContext();
        using (var context = this._provider.CreateNewPlayerContext(this._configuration))
        {
            var account = await context.GetAccountByLoginNameAsync(Login).ConfigureAwait(false);
            account!.RegistrationDate = DateTime.UtcNow;
            await context.SaveChangesAsync().ConfigureAwait(false);
        }

        var given = await PostgresMissedWelcomeCoins.GiveOnceAsync(
            Microsoft.EntityFrameworkCore.RelationalDatabaseFacadeExtensions.GetConnectionString(database.Database)!, 1000, CashShopCoinType.WCoinC, "server", "Welcome coins", []).ConfigureAwait(false);

        Assert.That(given, Is.Null);
    }

    /// <summary>Verifies <see cref="IContext.InReadSnapshotAsync{TResult}"/> sees a consistent snapshot across concurrent commits.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task OverviewSnapshotIsolatesConcurrentCommitAsync()
    {
        using var reader = this._provider.CreateNewPlayerContext(this._configuration);
        var (wCoinC, pendingTotal) = await reader.InReadSnapshotAsync(async () =>
        {
            var account = await reader.GetAccountByLoginNameAsync(Login).ConfigureAwait(false);
            Assert.That(account, Is.Not.Null);

            // Commit a concurrent grant from a second context while the repeatable-read snapshot is open.
            using (var writer = this._provider.CreateNewPlayerContext(this._configuration))
            {
                var target = await writer.GetAccountByLoginNameAsync(Login).ConfigureAwait(false);
                var grant = writer.CreateNew<CashShopCoinGrant>();
                grant.AccountId = target!.GetId();
                grant.CoinType = CashShopCoinType.WCoinC;
                grant.Amount = 500;
                grant.Reason = "Concurrent grant";
                grant.Reference = $"welcome-{Login}-concurrent";
                grant.CreatedAt = DateTime.UtcNow;
                await writer.SaveChangesAsync().ConfigureAwait(false);
            }

            var pending = await reader.GetPendingCashShopCoinGrantsAsync(account!.GetId()).ConfigureAwait(false);
            return (account!.WCoinC, pending.Sum(p => p.Amount));
        }).ConfigureAwait(false);

        Assert.That(wCoinC, Is.EqualTo(100));
        Assert.That(pendingTotal, Is.EqualTo(0), "Repeatable-read snapshot must not see grants committed after the snapshot began.");
    }
}
