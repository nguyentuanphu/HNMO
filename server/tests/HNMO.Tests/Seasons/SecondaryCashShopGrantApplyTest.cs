// <copyright file="SecondaryCashShopGrantApplyTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests.Seasons;

using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.Seasons;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

/// <summary>
/// Regression test for Must-Fix #1 (coin grant side): a pending <see cref="CashShopCoinGrant"/>
/// written to the shared <c>hnmo</c> database while Season 6.3 is off must be applied cleanly when a
/// Season 9 player collects pending grants in-game, without losing grants or double-adding them via sync.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class SecondaryCashShopGrantApplyTest
{
    private ISharedAccountStore? _previous;

    /// <summary>Captures the previous shared account store.</summary>
    [SetUp]
    public void SetUp() => this._previous = SharedAccountStore.Current;

    /// <summary>Restores the shared account store.</summary>
    [TearDown]
    public void TearDown() => SharedAccountStore.Current = this._previous;

    /// <summary>
    /// Verifies that <see cref="CashShopCoinExtensions.ApplyPendingCashShopCoinGrantsAsync"/> applies pending
    /// grants from the shared database on a secondary realm and advances balances once without double-syncing.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task ApplyPendingGrantsOnSecondaryRealmAppliesFromSharedStoreOnceAsync()
    {
        var sharedPersistence = new InMemoryPersistenceContextProvider();
        var s9Persistence = new InMemoryPersistenceContextProvider();

        GameConfiguration sharedConfig;
        using (var setup = sharedPersistence.CreateNewContext())
        {
            sharedConfig = setup.CreateNew<GameConfiguration>();
            await setup.SaveChangesAsync().ConfigureAwait(false);
        }

        Guid sharedAccountId;
        using (var sharedPlayers = sharedPersistence.CreateNewPlayerContext(sharedConfig))
        {
            var account = sharedPlayers.CreateNew<Account>();
            account.LoginName = "alice";
            account.PasswordHash = BCrypt.Net.BCrypt.HashPassword("secret1", 4);
            account.WCoinC = 100;
            await sharedPlayers.SaveChangesAsync().ConfigureAwait(false);
            sharedAccountId = account.GetId();

            var grant = sharedPlayers.CreateNew<CashShopCoinGrant>();
            grant.AccountId = sharedAccountId;
            grant.CoinType = CashShopCoinType.WCoinC;
            grant.Amount = 250;
            grant.Reason = "Bank top-up";
            grant.Reference = "topup:shared:apply-1";
            grant.CreatedAt = DateTime.UtcNow;
            await sharedPlayers.SaveChangesAsync().ConfigureAwait(false);
        }

        var sharedStore = new InMemorySharedStore(sharedPersistence, sharedConfig);
        SharedAccountStore.Current = sharedStore;

        GameConfiguration s9Config;
        using (var s9Setup = s9Persistence.CreateNewContext())
        {
            var cfg = s9Setup.CreateNew<HNMO.Persistence.BasicModel.GameConfiguration>();
            var map = s9Setup.CreateNew<HNMO.Persistence.BasicModel.GameMapDefinition>();
            map.Number = 0;
            map.TerrainData = new byte[ushort.MaxValue + 3];
            cfg.Maps.Add(map);
            cfg.MaximumPartySize = 5;
            cfg.RecoveryInterval = int.MaxValue;
            cfg.MaximumInventoryMoney = int.MaxValue;
            cfg.ItemDropDuration = TimeSpan.FromMinutes(1);
            await s9Setup.SaveChangesAsync().ConfigureAwait(false);
            s9Config = cfg;
        }

        await SeasonSharedAccounts.MirrorAsync(sharedStore, () => s9Persistence.CreateNewPlayerContext(s9Config), "alice").ConfigureAwait(false);

        var mapInitializer = new MapInitializer(s9Config, new NullLogger<MapInitializer>(), NullDropGenerator.Instance, null);
        var plugInManager = new PlugInManager([], new NullLoggerFactory(), null, null);
        var s9Context = new GameContext(s9Config, s9Persistence, mapInitializer, new NullLoggerFactory(), plugInManager, NullDropGenerator.Instance, new ConfigurationChangeMediator());
        mapInitializer.PlugInManager = s9Context.PlugInManager;
        mapInitializer.PathFinderPool = s9Context.PathFinderPool;

        var player = await PlayerTestHelper.CreatePlayerAsync(s9Context).ConfigureAwait(false);
        var s9Account = await player.PersistenceContext.GetAccountByLoginNameAsync("alice").ConfigureAwait(false);
        Assert.That(s9Account, Is.Not.Null);
        player.Account = s9Account;

        await player.ApplyPendingCashShopCoinGrantsAsync().ConfigureAwait(false);

        Assert.That(player.Account!.WCoinC, Is.EqualTo(350), "Pending shared grant (+250) must reach live S9 player account.");

        // Saving S9 progress afterwards must not re-credit the +250 on top of the shared DB.
        await player.SaveProgressAsync().ConfigureAwait(false);

        var finalShared = await sharedStore.FindAsync("alice").ConfigureAwait(false);
        Assert.That(finalShared, Is.Not.Null);
        Assert.That(finalShared!.Coins.WCoinC, Is.EqualTo(350), "Shared DB must hold 350 WCoinC without loss or double-crediting.");

        using var verifyShared = sharedPersistence.CreateNewPlayerContext(sharedConfig);
        var stillPending = await verifyShared.GetPendingCashShopCoinGrantsAsync(sharedAccountId).ConfigureAwait(false);
        Assert.That(stillPending, Is.Empty, "Shared grant must be marked AppliedAt so it is never applied again.");
    }

    private sealed class InMemorySharedStore(InMemoryPersistenceContextProvider shared, GameConfiguration config)
        : ISharedAccountStore, IPersistenceContextProvider
    {
        public IRepositoryProvider RepositoryProvider => shared.RepositoryProvider;

        public async ValueTask<SharedAccount?> FindAsync(string loginName, CancellationToken cancellationToken = default)
        {
            using var ctx = shared.CreateNewPlayerContext(config);
            var account = await ctx.GetAccountByLoginNameAsync(loginName, cancellationToken).ConfigureAwait(false);
            return account is null
                ? null
                : new SharedAccount(
                    account.LoginName,
                    account.PasswordHash,
                    account.SecurityCode,
                    account.EMail,
                    account.State,
                    account.LanguageIsoCode,
                    account.ChatBanUntil,
                    CoinBalances.Of(account));
        }

        public async ValueTask<CoinBalances?> AddCoinsAsync(string loginName, CoinBalances change, CancellationToken cancellationToken = default)
        {
            using var ctx = shared.CreateNewPlayerContext(config);
            var account = await ctx.GetAccountByLoginNameAsync(loginName, cancellationToken).ConfigureAwait(false);
            if (account is null)
            {
                return null;
            }

            account.WCoinC = checked(account.WCoinC + change.WCoinC);
            account.WCoinP = checked(account.WCoinP + change.WCoinP);
            account.GoblinPoints = checked(account.GoblinPoints + change.GoblinPoints);
            await ctx.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return CoinBalances.Of(account);
        }

        public IContext CreateNewContext() => shared.CreateNewContext();

        public IContext CreateNewContext(GameConfiguration gameConfiguration) => shared.CreateNewContext(gameConfiguration);

        public IConfigurationContext CreateNewConfigurationContext() => shared.CreateNewConfigurationContext();

        public IContext CreateNewTradeContext() => shared.CreateNewTradeContext();

        public IPlayerContext CreateNewPlayerContext(GameConfiguration gameConfiguration) => shared.CreateNewPlayerContext(gameConfiguration);

        public IFriendServerContext CreateNewFriendServerContext() => shared.CreateNewFriendServerContext();

        public IGuildServerContext CreateNewGuildContext() => shared.CreateNewGuildContext();

        public IContext CreateNewTypedContext(Type editType, bool useCache, GameConfiguration? gameConfiguration = null)
            => shared.CreateNewTypedContext(editType, useCache, gameConfiguration);
    }
}
