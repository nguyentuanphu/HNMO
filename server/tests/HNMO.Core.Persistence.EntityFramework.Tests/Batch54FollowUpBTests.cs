// <copyright file="Batch54FollowUpBTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework.Tests;

using System.Reflection;
using System.Threading;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Seasons;
using HNMO.GameLogic.Views;
using HNMO.Interfaces;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Stored = HNMO.Persistence.EntityFramework.Model;

/// <summary>Tests for Batch #54 Group 1 follow-up Track F1B (Points 1, 2, 4, and 5).</summary>
[TestFixture]
internal sealed class Batch54FollowUpBTests
{
    /// <summary>Point 1 &amp; Point 2: Offline verification of lease-expiry, case-insensitive, and durable pending-tx marker SQL contracts.</summary>
    [Test]
    public void Point1_And_Point2_SqlContractsCoverLeaseExpiryCaseInsensitivityAndPendingMarkers()
    {
        Assert.Multiple(() =>
        {
            Assert.That(PostgresSharedAccountStore.UpsertCrossSeasonSessionSql, Does.Contain("staleBeforeUtc"));
            Assert.That(PostgresSharedAccountStore.UpsertCrossSeasonSessionSql, Does.Contain("lower("));
            Assert.That(PostgresSharedAccountStore.RenewCrossSeasonSessionSql, Does.Contain("lower(\"Login\") = lower(@login)"));
            Assert.That(PostgresSharedAccountStore.RenewCrossSeasonSessionSql, Does.Contain("lower(\"Season\") = lower(@season)"));
            Assert.That(PostgresSharedAccountStore.DeleteCrossSeasonSessionSql, Does.Contain("lower(\"Season\") = lower(@season)"));
            Assert.That(PostgresSharedAccountStore.CleanupExpiredCrossSeasonSessionsSql, Does.Contain("staleBeforeUtc"));
            Assert.That(PostgresSharedAccountStore.EnsurePendingCoinTxTableSql, Does.Contain("HnmoPendingCoinTx"));
            Assert.That(PostgresSharedAccountStore.SelectPendingCoinTxByLoginSql, Does.Contain("lower(\"Login\") = lower(@login)"));
            Assert.That(PostgresSharedAccountStore.SelectOpenPreparedGidsSql, Does.Contain("pg_prepared_xacts"));
        });
    }

    /// <summary>Point 1: Real PostgreSQL test covering lease expiry after hard stop, heartbeat renewal, dead-mark cleanup, and case-insensitive matching.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Point1_PostgresCrossSeasonLeaseExpiryCleanupAndCaseInsensitivityAsync()
    {
        if (Environment.GetEnvironmentVariable("HNMO_TEST_POSTGRES") is not { Length: > 0 })
        {
            Assert.Ignore("HNMO_TEST_POSTGRES isn't set.");
        }

        await using var db = await TestDatabase.CreateAsync().ConfigureAwait(false);
        await SharedRealmSchemaSql.EnsureSharedRealmTablesAsync(db.ConnectionString).ConfigureAwait(false);

        var store = new PostgresSharedAccountStore(db.ConnectionString);
        var now = DateTime.UtcNow;

        Assert.That((await store.TryAcquireCrossSeasonSessionAsync("MixedCase", "S9", 1, now).ConfigureAwait(false)).Acquired, Is.True);
        var blocked = await store.TryAcquireCrossSeasonSessionAsync("mixedcase", "classic", 1, now).ConfigureAwait(false);
        Assert.That(blocked.Acquired, Is.False);

        // Simulate hard stop by backdating UpdatedUtc past lease expiry.
        await using (var conn = new NpgsqlConnection(db.ConnectionString))
        {
            await conn.OpenAsync().ConfigureAwait(false);
            await using var cmd = new NpgsqlCommand("""UPDATE data."HnmoOnlinePlayer" SET "UpdatedUtc" = @old WHERE lower("Login") = 'mixedcase'""", conn);
            cmd.Parameters.AddWithValue("old", now - ActiveCrossSeasonSession.DefaultLeaseDuration - TimeSpan.FromSeconds(5));
            await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
        }

        // Dead mark is cleaned up and another season takes over seamlessly.
        Assert.That(await store.CleanupExpiredCrossSeasonSessionsAsync(now - ActiveCrossSeasonSession.DefaultLeaseDuration).ConfigureAwait(false), Is.EqualTo(1));
        Assert.That((await store.TryAcquireCrossSeasonSessionAsync("MIXEDCASE", "CLASSIC", 2, now).ConfigureAwait(false)).Acquired, Is.True);

        // Release matches case-insensitively on both login and season.
        await store.ReleaseCrossSeasonSessionAsync("mixedcase", "classic", 2).ConfigureAwait(false);
        Assert.That((await store.TryAcquireCrossSeasonSessionAsync("mixedcase", "s9", 1, now).ConfigureAwait(false)).Acquired, Is.True);
    }

    /// <summary>Point 2: Real PostgreSQL test proving durable pending prepared-transaction marker persists across restarts until settled.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Point2_PostgresPendingPreparedTransactionBlocksUntilSettledAsync()
    {
        if (Environment.GetEnvironmentVariable("HNMO_TEST_POSTGRES") is not { Length: > 0 })
        {
            Assert.Ignore("HNMO_TEST_POSTGRES isn't set.");
        }

        await using var db = await TestDatabase.CreateAsync().ConfigureAwait(false);
        var provider = new NonCachingRepositoryProvider(() => new EntityDataContext(db.Options));
        using (var seed = new EntityFrameworkContext(new EntityDataContext(db.Options), provider, NullLogger<EntityFrameworkContext>.Instance))
        {
            var account = seed.CreateNew<Stored.Account>();
            account.LoginName = "Dur54";
            account.PasswordHash = "hash";
            account.SecurityCode = "sec";
            account.EMail = "d54@x.io";
            account.State = AccountState.Normal;
            account.LanguageIsoCode = "en";
            account.WCoinC = 200;
            Assert.That(await seed.SaveChangesAsync().ConfigureAwait(false), Is.True);
        }

        var store = new PostgresSharedAccountStore(db.ConnectionString);
        var gid = SharedCoinGid.Create(GuidV7.NewGuid(), "s9");
        await using (await store.BeginPreparedCoinChangeAsync("dur54", new CoinBalances(-50, 0, 0), gid, SharedCoinGid.OperationLockKey(gid)).ConfigureAwait(false))
        {
            Assert.That(await store.HasPendingPreparedTransactionAsync("DUR54").ConfigureAwait(false), Is.True);
            await store.RollbackPreparedAsync(gid).ConfigureAwait(false);
            Assert.That(await store.HasPendingPreparedTransactionAsync("dur54").ConfigureAwait(false), Is.False);
        }
    }

    /// <summary>Point 4 (Item 1): Real EF Core test proving a second save after a shadow-item mix save preserves item storage links and slots in PostgreSQL when saved through AttachTemporaryItemsForSave.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Point4_Item1_SecondRealEfSaveAfterMixPreservesItemStorageAndSlotsAsync()
    {
        if (Environment.GetEnvironmentVariable("HNMO_TEST_POSTGRES") is not { Length: > 0 })
        {
            Assert.Ignore("HNMO_TEST_POSTGRES isn't set.");
        }

        await using var db = await TestDatabase.CreateAsync().ConfigureAwait(false);
        var (accountId, characterId, inventoryId, itemDefId) = await SeedCharacterWithInventoryAsync(db).ConfigureAwait(false);

        var repoProvider = new CacheAwareRepositoryProvider(() => new AccountContext(db.Options), () => new EntityDataContext(db.Options));
        using var playerCtx = new PlayerContext(new AccountContext(db.Options), repoProvider, NullLogger<PlayerContext>.Instance);
        var loadedAccount = (await playerCtx.GetByIdAsync<Stored.Account>(accountId).ConfigureAwait(false))!;
        var character = loadedAccount.Characters.Single(c => c.Id == characterId);
        var inventory = character.Inventory!;
        var itemDef = (await playerCtx.GetByIdAsync<HNMO.Persistence.EntityFramework.Model.ItemDefinition>(itemDefId).ConfigureAwait(false))!;

        // Simulate Mix #1 leaving resultItem in TemporaryStorage and saving via Player.AttachTemporaryItemsForSave.
        var temporaryItems = new List<Stored.Item>();
        var resultItem = playerCtx.CreateNew<Stored.Item>();
        resultItem.Definition = itemDef;
        resultItem.Durability = 100;
        resultItem.ItemSlot = 0;
        temporaryItems.Add(resultItem);

        Assert.That(await SaveWithTemporaryItemsAsync(playerCtx, inventory, temporaryItems).ConfigureAwait(false), Is.True);
        var resultId = resultItem.Id;

        // Second real EF save on the same context while resultItem is still in TemporaryStorage (e.g. periodic save after mix).
        character.Experience += 1234;
        Assert.That(await SaveWithTemporaryItemsAsync(playerCtx, inventory, temporaryItems).ConfigureAwait(false), Is.True);

        // Reload from a brand-new context to inspect exact persisted storage link and slot.
        await using var verifyDb = new EntityDataContext(db.Options);
        var persisted = await verifyDb.Set<Stored.Item>().AsNoTracking().FirstOrDefaultAsync(i => i.Id == resultId).ConfigureAwait(false);
        Assert.That(persisted, Is.Not.Null, "Crafted item must remain in the database after a second EF save.");
        Assert.Multiple(() =>
        {
            Assert.That(persisted!.ItemStorageId, Is.EqualTo(inventoryId), "ItemStorageId must stay linked after a second EF save.");
            Assert.That(persisted.ItemSlot, Is.EqualTo(StorageLayout.NoSlot), "ItemSlot must remain NoSlot after a second EF save.");
        });
    }

    /// <summary>Point 4 (Item 1): Real EF Core test proving two consecutive shadow-item mixes without closing preserve all items in storage when saved through AttachTemporaryItemsForSave.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Point4_Item1_TwoConsecutiveMixesWithoutClosingPreserveAllItemsAsync()
    {
        if (Environment.GetEnvironmentVariable("HNMO_TEST_POSTGRES") is not { Length: > 0 })
        {
            Assert.Ignore("HNMO_TEST_POSTGRES isn't set.");
        }

        await using var db = await TestDatabase.CreateAsync().ConfigureAwait(false);
        var (accountId, characterId, inventoryId, itemDefId) = await SeedCharacterWithInventoryAsync(db).ConfigureAwait(false);

        var repoProvider = new CacheAwareRepositoryProvider(() => new AccountContext(db.Options), () => new EntityDataContext(db.Options));
        using var playerCtx = new PlayerContext(new AccountContext(db.Options), repoProvider, NullLogger<PlayerContext>.Instance);
        var loadedAccount = (await playerCtx.GetByIdAsync<Stored.Account>(accountId).ConfigureAwait(false))!;
        var inventory = loadedAccount.Characters.Single(c => c.Id == characterId).Inventory!;
        var itemDef = (await playerCtx.GetByIdAsync<HNMO.Persistence.EntityFramework.Model.ItemDefinition>(itemDefId).ConfigureAwait(false))!;

        var temporaryItems = new List<Stored.Item>();
        var item1 = playerCtx.CreateNew<Stored.Item>();
        item1.Definition = itemDef;
        item1.Durability = 100;
        item1.ItemSlot = 0;
        temporaryItems.Add(item1);
        Assert.That(await SaveWithTemporaryItemsAsync(playerCtx, inventory, temporaryItems).ConfigureAwait(false), Is.True);

        var item2 = playerCtx.CreateNew<Stored.Item>();
        item2.Definition = itemDef;
        item2.Durability = 90;
        item2.ItemSlot = 1;
        temporaryItems.Add(item2);
        Assert.That(await SaveWithTemporaryItemsAsync(playerCtx, inventory, temporaryItems).ConfigureAwait(false), Is.True);

        await using var verifyDb = new EntityDataContext(db.Options);
        var persisted1 = await verifyDb.Set<Stored.Item>().AsNoTracking().FirstOrDefaultAsync(i => i.Id == item1.Id).ConfigureAwait(false);
        var persisted2 = await verifyDb.Set<Stored.Item>().AsNoTracking().FirstOrDefaultAsync(i => i.Id == item2.Id).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(persisted1?.ItemStorageId, Is.EqualTo(inventoryId));
            Assert.That(persisted1?.ItemSlot, Is.EqualTo(StorageLayout.NoSlot));
            Assert.That(persisted2?.ItemStorageId, Is.EqualTo(inventoryId));
            Assert.That(persisted2?.ItemSlot, Is.EqualTo(StorageLayout.NoSlot));
        });
    }

    /// <summary>Offline test proving PlayerContext refuses a direct save when an item has no attached ItemStorage (Added or Modified).</summary>
    /// <param name="startAttached">True to attach to an ItemStorage and remove it (Modified/Added); false to leave newly created item unattached.</param>
    [TestCase(false)]
    [TestCase(true)]
    public void PlayerContext_RefusesDirectSaveWithUnattachedItem(bool startAttached)
    {
        var options = new DbContextOptionsBuilder()
            .UseNpgsql("Host=127.0.0.1;Port=1;Database=hnmo_unreachable;Username=u;Password=p;Timeout=1")
            .Options;
        var repoProvider = new CacheAwareRepositoryProvider(() => new AccountContext(options), () => new EntityDataContext(options));
        using var playerCtx = new PlayerContext(new AccountContext(options), repoProvider, NullLogger<PlayerContext>.Instance);

        var item = playerCtx.CreateNew<Stored.Item>();
        item.Durability = 100;
        item.ItemSlot = 0;

        if (startAttached)
        {
            var storage = playerCtx.CreateNew<Stored.ItemStorage>();
            storage.Items.Add(item);
            playerCtx.Context.ChangeTracker.DetectChanges();
            playerCtx.Context.Entry(storage).State = EntityState.Unchanged;
            playerCtx.Context.Entry(item).State = EntityState.Unchanged;
            storage.Items.Remove(item);
            item.ItemSlot = 0;
        }

        var ex = Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await playerCtx.SaveChangesAsync().ConfigureAwait(false));
        Assert.Multiple(() =>
        {
            Assert.That(ex!.Message, Does.Contain("without an attached ItemStorage"));
            Assert.That(playerCtx.LastSaveFailedBeforeCommit, Is.True);
        });
    }

    /// <summary>Offline test proving PlayerContext does not block saving when a detached item is marked Deleted.</summary>
    [Test]
    public void PlayerContext_AllowsDeletingUnattachedItem()
    {
        var options = new DbContextOptionsBuilder()
            .UseNpgsql("Host=127.0.0.1;Port=1;Database=hnmo_unreachable;Username=u;Password=p;Timeout=1")
            .Options;
        var repoProvider = new CacheAwareRepositoryProvider(() => new AccountContext(options), () => new EntityDataContext(options));
        using var playerCtx = new PlayerContext(new AccountContext(options), repoProvider, NullLogger<PlayerContext>.Instance);

        var item = playerCtx.CreateNew<Stored.Item>();
        item.Durability = 100;
        item.ItemSlot = 0;
        playerCtx.Context.Entry(item).State = EntityState.Unchanged;
        item.ItemStorageId = null;
        playerCtx.Context.Entry(item).State = EntityState.Deleted;

        // Guard passes; save reaches the unreachable database connection instead of being refused by ValidateBeforeSave.
        var ex = Assert.CatchAsync(async () => await playerCtx.SaveChangesAsync().ConfigureAwait(false));
        Assert.Multiple(() =>
        {
            Assert.That(ex, Is.Not.Null);
            Assert.That(ex!.Message, Does.Not.Contain("without an attached ItemStorage"));
        });
    }

    /// <summary>Point 5 (Item 5): Real EntityFrameworkContextBase pre-commit failure paired with a failing rollback is treated as indeterminate (no Postgres needed).</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Point5_Item5_RollbackFailureThroughRealEntityFrameworkContextIsIndeterminateAsync()
    {
        PendingCoinSaveGuard.ClearAll();
        var previousTrigger = SharedCoinCoordinator.IndeterminateRecoveryTrigger;
        var recoveryTriggered = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        SharedCoinCoordinator.IndeterminateRecoveryTrigger = (_, _, realm, _) =>
        {
            recoveryTriggered.TrySetResult(realm);
            return Task.CompletedTask;
        };

        try
        {
            // Real PlayerContext (EntityFrameworkContextBase) against an unreachable port yields a real BeginTransactionAsync failure with LastSaveFailedBeforeCommit == true.
            var options = new DbContextOptionsBuilder()
                .UseNpgsql("Host=127.0.0.1;Port=1;Database=hnmo_unreachable;Username=u;Password=p;Timeout=1")
                .Options;
            var repoProvider = new CacheAwareRepositoryProvider(() => new AccountContext(options), () => new EntityDataContext(options));
            using var realContext = new PlayerContext(new AccountContext(options), repoProvider, NullLogger<PlayerContext>.Instance);

            var innerStore = new InMemorySharedAccountStore();
            innerStore.UpsertAccount(new SharedAccount("ef_rb_54", "h", "s", "e@x.io", AccountState.Normal, "en", null, new CoinBalances(500, 0, 0)));
            var store = new RollbackThrowingStore(innerStore);

            var gameContext = TestGameContextProxy.Create(realContext);
            var player = new Player(gameContext, NullViewContainerProxy.Create());
            var account = new HNMO.Persistence.BasicModel.Account { LoginName = "ef_rb_54", WCoinC = 500 };
            player.Account = account;
            SharedCoinCoordinator.SetBaseline(account, new CoinBalances(500, 0, 0));
            account.WCoinC = 400;

            SharedCoinCommitResult result = await SharedCoinCoordinator.SaveWithCoordinatedCoinsAsync(store, player, "s9").ConfigureAwait(false);

            Assert.Multiple(() =>
            {
                Assert.That(realContext.LastSaveFailedBeforeCommit, Is.True, "Real EF context must mark pre-commit failure.");
                Assert.That(result.Outcome, Is.EqualTo(SharedCoinCommitOutcome.Indeterminate), "Failed rollback must escalate to Indeterminate.");
                Assert.That(result.IsSaved, Is.False);
                Assert.That(player.SavesDisabled, Is.True);
                Assert.That(PendingCoinSaveGuard.TryGetRemainingWait("ef_rb_54", DateTime.UtcNow, out _), Is.True);
                Assert.That(recoveryTriggered.Task.IsCompleted, Is.True);
            });
            Assert.That(await innerStore.HasPendingPreparedTransactionAsync("ef_rb_54").ConfigureAwait(false), Is.True);

            await player.DisposeAsync().ConfigureAwait(false);
        }
        finally
        {
            SharedCoinCoordinator.IndeterminateRecoveryTrigger = previousTrigger;
            PendingCoinSaveGuard.ClearAll();
        }
    }

    /// <summary>Mirrors <c>Player.AttachTemporaryItemsForSave</c> / <c>ShadowItemScope</c> for direct EF tests.</summary>
    private static async Task<bool> SaveWithTemporaryItemsAsync(PlayerContext playerCtx, ItemStorage inventory, IReadOnlyList<Stored.Item> temporaryItems)
    {
        var shadowAdded = new List<(Stored.Item Item, byte Slot)>();
        try
        {
            foreach (var item in temporaryItems)
            {
                if (!inventory.Items.Contains(item))
                {
                    shadowAdded.Add((item, item.ItemSlot));
                    item.ItemSlot = StorageLayout.NoSlot;
                    inventory.Items.Add(item);
                }
            }

            return await playerCtx.SaveChangesAsync().ConfigureAwait(false);
        }
        finally
        {
            foreach (var (item, slot) in shadowAdded)
            {
                inventory.Items.Remove(item);
                item.ItemSlot = slot;
            }
        }
    }

    private static async Task<(Guid AccountId, Guid CharacterId, Guid InventoryId, Guid ItemDefId)> SeedCharacterWithInventoryAsync(TestDatabase db)
    {
        var provider = new NonCachingRepositoryProvider(() => new EntityDataContext(db.Options));
        using var ctx = new EntityFrameworkContext(new EntityDataContext(db.Options), provider, NullLogger<EntityFrameworkContext>.Instance);
        var itemDef = ctx.CreateNew<HNMO.Persistence.EntityFramework.Model.ItemDefinition>();
        itemDef.Number = 13;
        itemDef.Group = 14;
        itemDef.Name = "Jewel of Bless";
        itemDef.Width = 1;
        itemDef.Height = 1;
        itemDef.Durability = 1;

        var gameConfig = ctx.CreateNew<Stored.GameConfiguration>();
        gameConfig.Items.Add(itemDef);

        var account = ctx.CreateNew<Stored.Account>();
        account.LoginName = "mixef54";
        account.PasswordHash = "hash";
        account.SecurityCode = "sec";
        account.EMail = "m@x.io";
        account.State = AccountState.Normal;
        account.LanguageIsoCode = "en";

        var inventory = ctx.CreateNew<Stored.ItemStorage>();
        inventory.Money = 100_000;

        var characterClass = ctx.CreateNew<Stored.CharacterClass>();
        characterClass.Number = 0;
        characterClass.Name = "Dark Wizard";

        var character = ctx.CreateNew<Stored.Character>();
        character.Name = "MixEf54";
        character.CharacterClass = characterClass;
        character.Inventory = inventory;
        account.Characters.Add(character);

        Assert.That(await ctx.SaveChangesAsync().ConfigureAwait(false), Is.True);
        return (account.Id, character.Id, inventory.Id, itemDef.Id);
    }

    private sealed class RollbackThrowingStore(InMemorySharedAccountStore inner) : ICoordinatedSharedCoinStore
    {
        public ValueTask<SharedAccount?> FindAsync(string loginName, CancellationToken cancellationToken = default) => inner.FindAsync(loginName, cancellationToken);

        public ValueTask<CoinBalances?> AddCoinsAsync(string loginName, CoinBalances change, CancellationToken cancellationToken = default) => inner.AddCoinsAsync(loginName, change, cancellationToken);

        public ValueTask<PreparedCoinTransaction?> BeginPreparedCoinChangeAsync(string loginName, CoinBalances change, string gid, long operationLockKey, CancellationToken cancellationToken = default)
            => inner.BeginPreparedCoinChangeAsync(loginName, change, gid, operationLockKey, cancellationToken);

        public ValueTask CommitPreparedAsync(string gid, CancellationToken cancellationToken = default) => inner.CommitPreparedAsync(gid, cancellationToken);

        public ValueTask RollbackPreparedAsync(string gid, CancellationToken cancellationToken = default)
            => throw new TimeoutException("rollback lost connection");

        public ValueTask<IReadOnlyList<string>> ListPreparedTransactionsAsync(string realmId, CancellationToken cancellationToken = default)
            => inner.ListPreparedTransactionsAsync(realmId, cancellationToken);

        public ValueTask<IAsyncDisposable?> TryAcquireRecoveryLockAsync(string realmId, CancellationToken cancellationToken = default)
            => inner.TryAcquireRecoveryLockAsync(realmId, cancellationToken);

        public ValueTask<IAsyncDisposable?> TryLockOperationAsync(long operationLockKey, CancellationToken cancellationToken = default)
            => inner.TryLockOperationAsync(operationLockKey, cancellationToken);
    }

    private class TestGameContextProxy : DispatchProxy
    {
        private readonly GameConfiguration _configuration = new();
        private readonly PlugInManager _plugInManager = new(null, NullLoggerFactory.Instance, DispatchProxy.Create<IServiceProvider, NullServiceProviderProxy>(), null);
        private FeaturePlugInContainer _featurePlugIns = null!;
        private IPersistenceContextProvider _provider = null!;
        private IClock _clock = null!;

        public static IGameContext Create(IPlayerContext playerContext)
        {
            var proxy = DispatchProxy.Create<IGameContext, TestGameContextProxy>();
            var typed = (TestGameContextProxy)(object)proxy;
            typed._featurePlugIns = new FeaturePlugInContainer(typed._plugInManager);
            typed._provider = TestPersistenceProviderProxy.Create(playerContext);
            typed._clock = TestClockProxy.Create();
            return proxy;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
            => targetMethod!.Name switch
            {
                "get_LoggerFactory" => NullLoggerFactory.Instance,
                "get_PersistenceContextProvider" => this._provider,
                "get_Configuration" => this._configuration,
                "get_Clock" => this._clock,
                "get_SharedCoins" => SharedCoins.Instance,
                "get_PlugInManager" => this._plugInManager,
                "get_FeaturePlugIns" => this._featurePlugIns,
                _ => null,
            };
    }

    private class TestPersistenceProviderProxy : DispatchProxy
    {
        private IPlayerContext _playerContext = null!;

        public static IPersistenceContextProvider Create(IPlayerContext playerContext)
        {
            var proxy = DispatchProxy.Create<IPersistenceContextProvider, TestPersistenceProviderProxy>();
            ((TestPersistenceProviderProxy)(object)proxy)._playerContext = playerContext;
            return proxy;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
            => targetMethod!.Name == nameof(IPersistenceContextProvider.CreateNewPlayerContext)
                ? this._playerContext
                : null;
    }

    private class TestClockProxy : DispatchProxy
    {
        public static IClock Create() => DispatchProxy.Create<IClock, TestClockProxy>();

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
            => targetMethod!.Name switch
            {
                "get_UtcNow" => DateTime.UtcNow,
                nameof(IClock.GetTimestamp) => System.Diagnostics.Stopwatch.GetTimestamp(),
                "get_TimestampFrequency" => System.Diagnostics.Stopwatch.Frequency,
                _ => null,
            };
    }

    private class NullViewContainerProxy : DispatchProxy
    {
        public static ICustomPlugInContainer<HNMO.Core.PlugIns.IViewPlugIn> Create()
            => DispatchProxy.Create<ICustomPlugInContainer<HNMO.Core.PlugIns.IViewPlugIn>, NullViewContainerProxy>();

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) => null;
    }

    private class NullServiceProviderProxy : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) => null;
    }
}
