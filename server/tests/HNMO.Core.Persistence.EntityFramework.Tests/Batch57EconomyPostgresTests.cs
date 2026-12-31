// <copyright file="Batch57EconomyPostgresTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework.Tests;

using HNMO.DataModel.Entities;
using HNMO.Persistence.EntityFramework.Originals;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Stored = HNMO.Persistence.EntityFramework.Model;

/// <summary>SQL contract and PostgreSQL integration tests for Batch #57 atomic saves (Item Market, Jewel Bank, VIP).</summary>
[TestFixture]
internal sealed class Batch57EconomyPostgresTests
{
    /// <summary>Offline check of the parameterized upsert and conditional grant-mark SQL used by Batch #57.</summary>
    [Test]
    public void Batch57_PostgresAtomicSqlContractsAreValid()
    {
        var upsert = PlayerContext.BuildFeatureStateUpsertSql(new FeatureStateWrite("jewelbank", "alice", "{}", DateTimeOffset.UtcNow));
        Assert.Multiple(() =>
        {
            Assert.That(upsert.Format, Does.Contain("hnmo.player_feature_state"));
            Assert.That(upsert.Format, Does.Contain("ON CONFLICT (feature, scope_id) DO UPDATE"));
            Assert.That(upsert.Format, Does.Contain("version = hnmo.player_feature_state.version + 1"));
            Assert.That(CashShopCoinGrantGuardHelper.ConditionalMarkAppliedSql, Does.Contain("AND \"AppliedAt\" IS NULL"));
        });
    }

    /// <summary>PG-gated: proves atomic Jewel Bank balance + bound separation + feature state + capacity refusal + partial delivery + durable replay across restarts.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task JewelBank_AtomicBalanceFeatureStateAndReplayOnPostgresAsync()
    {
        if (Environment.GetEnvironmentVariable("HNMO_TEST_POSTGRES") is not { Length: > 0 })
        {
            Assert.Ignore("HNMO_TEST_POSTGRES isn't set.");
        }

        await using var db = await TestDatabase.CreateAsync().ConfigureAwait(false);
        await EnsureFeatureStateTableAsync(db.ConnectionString).ConfigureAwait(false);
        var accountId = await SeedAccountAsync(db, "b57jb").ConfigureAwait(false);

        var opDeposit = GuidV7.NewGuid();
        var depositRequest = new AssetOperationRequest
        {
            OperationId = opDeposit,
            AccountId = accountId,
            Kind = "jewel_deposit",
            PayloadHash = "hash-deposit-1",
            Source = "game",
            JewelDeltas = [new JewelBankDelta("bless", 5, 10), new JewelBankDelta("bound:bless", 3, 10)],
            FeatureState = new FeatureStateWrite("jewelbank", "b57jb", "{\"ok\":true}", DateTimeOffset.UtcNow),
        };

        // 1. First atomic commit updates free balance, bound balance, AssetOperation receipt, and feature state together.
        Assert.That(await RunAssetOpOnFreshContextAsync(db, depositRequest).ConfigureAwait(false), Is.EqualTo(AssetCommitStatus.Committed));

        // 2. Replaying same OperationId + same PayloadHash from a fresh context (simulated restart / evicted memory cache) returns AlreadyCommitted.
        Assert.That(await RunAssetOpOnFreshContextAsync(db, depositRequest).ConfigureAwait(false), Is.EqualTo(AssetCommitStatus.AlreadyCommitted));

        // 3. Replaying same OperationId with a different PayloadHash returns Conflict.
        Assert.That(await RunAssetOpOnFreshContextAsync(db, depositRequest with { PayloadHash = "hash-other" }).ConfigureAwait(false), Is.EqualTo(AssetCommitStatus.Conflict));

        // 4. Exceeding capacity refuses atomically without mutating balances or feature state version.
        var overCap = new AssetOperationRequest
        {
            OperationId = GuidV7.NewGuid(),
            AccountId = accountId,
            Kind = "jewel_deposit",
            PayloadHash = "hash-overcap",
            Source = "game",
            JewelDeltas = [new JewelBankDelta("bless", 6, 10)],
            FeatureState = new FeatureStateWrite("jewelbank", "b57jb", "{\"bad\":true}", DateTimeOffset.UtcNow),
        };
        Assert.That(await RunAssetOpOnFreshContextAsync(db, overCap).ConfigureAwait(false), Is.EqualTo(AssetCommitStatus.Refused));

        // 5. Queued withdrawal partial delivery decrements PendingCount only by delivered amount and refuses over-delivery.
        var opQueued = GuidV7.NewGuid();
        var queuedReq = new AssetOperationRequest
        {
            OperationId = opQueued,
            AccountId = accountId,
            Kind = "jewel_withdraw_queued",
            PayloadHash = "hash-queued-1",
            Source = "website",
            PendingKey = "bless",
            PendingCount = 5,
            JewelDeltas = [new JewelBankDelta("bless", -5, 10)],
        };
        Assert.That(await RunAssetOpOnFreshContextAsync(db, queuedReq).ConfigureAwait(false), Is.EqualTo(AssetCommitStatus.Committed));

        var partialDeliver = new AssetOperationRequest
        {
            OperationId = GuidV7.NewGuid(),
            AccountId = accountId,
            Kind = "jewel_deliver",
            PayloadHash = "hash-deliver-2",
            Source = "game",
            DeliveredOperationId = opQueued,
            DeliveredCount = 2,
        };
        Assert.That(await RunAssetOpOnFreshContextAsync(db, partialDeliver).ConfigureAwait(false), Is.EqualTo(AssetCommitStatus.Committed));

        var overDeliver = partialDeliver with { OperationId = GuidV7.NewGuid(), PayloadHash = "hash-deliver-4", DeliveredCount = 4 };
        Assert.That(await RunAssetOpOnFreshContextAsync(db, overDeliver).ConfigureAwait(false), Is.EqualTo(AssetCommitStatus.Refused));

        // Verify persisted durable state on a brand-new context.
        using var verifyDb = new EntityDataContext(db.Options);
        var balances = await verifyDb.Set<Stored.JewelBankBalance>().AsNoTracking()
            .Where(x => x.AccountId == accountId).ToDictionaryAsync(x => x.JewelKey, x => x.Count).ConfigureAwait(false);
        var remainingPending = await verifyDb.Set<Stored.AssetOperation>().AsNoTracking()
            .Where(x => x.Id == opQueued).Select(x => x.PendingCount).SingleAsync().ConfigureAwait(false);
        await using var readConn = new NpgsqlConnection(db.ConnectionString);
        await readConn.OpenAsync().ConfigureAwait(false);
        var stateRow = await HnmoPlayerFeatureStateReader.ReadAsync(readConn, "jewelbank", "b57jb").ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(balances["bless"], Is.EqualTo(0));
            Assert.That(balances["bound:bless"], Is.EqualTo(3));
            Assert.That(remainingPending, Is.EqualTo(3));
            Assert.That(stateRow, Is.Not.Null);
            Assert.That(stateRow!.Version, Is.EqualTo(1));
        });
    }

    /// <summary>PG-gated: proves unique CashShopCoinGrant references, uncommitted invisibility on fresh reads, and race-safe conditional AppliedAt marking for Market and VIP.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MarketAndVip_UniqueCoinGrantAndUncommittedVisibilityOnPostgresAsync()
    {
        if (Environment.GetEnvironmentVariable("HNMO_TEST_POSTGRES") is not { Length: > 0 })
        {
            Assert.Ignore("HNMO_TEST_POSTGRES isn't set.");
        }

        await using var db = await TestDatabase.CreateAsync().ConfigureAwait(false);
        var accountId = await SeedAccountAsync(db, "b57mv").ConfigureAwait(false);
        var buyRef = "vip:buy:b57mv:op-1";

        // 1. An uncommitted grant is invisible to a fresh context (unknown save outcome is never mistaken for durable proof).
        await using (var openDb = new EntityDataContext(db.Options))
        await using (var tx = await openDb.Database.BeginTransactionAsync().ConfigureAwait(false))
        {
            openDb.Add(NewGrant(accountId, -100, buyRef, "vip_buy"));
            await openDb.SaveChangesAsync().ConfigureAwait(false);

            using var freshRead = new EntityDataContext(db.Options);
            Assert.That(await freshRead.Set<Stored.CashShopCoinGrant>().AsNoTracking().AnyAsync(x => x.Reference == buyRef).ConfigureAwait(false), Is.False);

            await tx.CommitAsync().ConfigureAwait(false);
        }

        // 2. After commit, fresh context sees the receipt via indexed HasCashShopCoinGrantAsync, and duplicate Reference fails with 23505.
        using (var freshRead = new EntityDataContext(db.Options))
        {
            Assert.That(await freshRead.Set<Stored.CashShopCoinGrant>().AsNoTracking().AnyAsync(x => x.Reference == buyRef).ConfigureAwait(false), Is.True);
            using var readerAccount = new AccountContext(db.Options);
            var readerProvider = new CacheAwareRepositoryProvider(() => readerAccount, () => new EntityDataContext(db.Options));
            using var readerCtx = new PlayerContext(readerAccount, readerProvider, NullLogger<PlayerContext>.Instance);
            var foundOwn = await readerCtx.HasCashShopCoinGrantAsync(accountId, buyRef).ConfigureAwait(false);
            var foundOtherAccount = await readerCtx.HasCashShopCoinGrantAsync(Guid.NewGuid(), buyRef).ConfigureAwait(false);
            var foundMissing = await readerCtx.HasCashShopCoinGrantAsync(accountId, "vip:buy:b57mv:missing").ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                Assert.That(foundOwn, Is.True);
                Assert.That(foundOtherAccount, Is.False);
                Assert.That(foundMissing, Is.False);
            });
            freshRead.Add(NewGrant(accountId, -100, buyRef, "vip_buy_replay"));
            var ex = Assert.ThrowsAsync<DbUpdateException>(async () => await freshRead.SaveChangesAsync().ConfigureAwait(false));
            Assert.That((ex?.InnerException as PostgresException)?.SqlState, Is.EqualTo("23505"));
        }

        // 3. Concurrent conditional AppliedAt IS NULL updates on a pending daily/payout grant succeed exactly once.
        var dailyGrant = NewGrant(accountId, 25, "vip:daily:b57mv:2027-01-01", "vip_daily");
        using (var seed = new EntityDataContext(db.Options))
        {
            seed.Add(dailyGrant);
            await seed.SaveChangesAsync().ConfigureAwait(false);
        }

        var mark1 = TryMarkGrantAppliedAsync(db.ConnectionString, dailyGrant.Id, DateTime.UtcNow);
        var mark2 = TryMarkGrantAppliedAsync(db.ConnectionString, dailyGrant.Id, DateTime.UtcNow);
        var affected = await Task.WhenAll(mark1, mark2).ConfigureAwait(false);
        Assert.That(affected.Sum(), Is.EqualTo(1));
    }

    private static Stored.CashShopCoinGrant NewGrant(Guid accountId, int amount, string reference, string reason) => new()
    {
        Id = GuidV7.NewGuid(),
        AccountId = accountId,
        Amount = amount,
        Reference = reference,
        Reason = reason,
        CreatedAt = DateTime.UtcNow,
        AppliedAt = null,
    };

    private static async Task EnsureFeatureStateTableAsync(string connectionString)
    {
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync().ConfigureAwait(false);
        await using var cmd = new NpgsqlCommand(
            """
            CREATE SCHEMA IF NOT EXISTS hnmo;
            CREATE TABLE IF NOT EXISTS hnmo.player_feature_state (
                feature text NOT NULL,
                scope_id text NOT NULL,
                payload_json jsonb NOT NULL,
                updated_at_utc timestamptz NOT NULL,
                expires_at_utc timestamptz NULL,
                version integer NOT NULL DEFAULT 1,
                PRIMARY KEY (feature, scope_id)
            );
            """,
            conn);
        await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
    }

    private static async Task<Guid> SeedAccountAsync(TestDatabase db, string login)
    {
        var provider = new NonCachingRepositoryProvider(() => new EntityDataContext(db.Options));
        using var seed = new EntityFrameworkContext(new EntityDataContext(db.Options), provider, NullLogger<EntityFrameworkContext>.Instance);
        var account = seed.CreateNew<Stored.Account>();
        account.LoginName = login;
        account.PasswordHash = "hash";
        account.SecurityCode = "sec";
        account.EMail = $"{login}@x.io";
        await seed.SaveChangesAsync().ConfigureAwait(false);
        return account.Id;
    }

    private static async Task<AssetCommitStatus> RunAssetOpOnFreshContextAsync(TestDatabase db, AssetOperationRequest request)
    {
        using var efDb = new AccountContext(db.Options);
        var provider = new CacheAwareRepositoryProvider(() => efDb, () => new EntityDataContext(db.Options));
        using var playerCtx = new PlayerContext(efDb, provider, NullLogger<PlayerContext>.Instance);
        return await playerCtx.SaveChangesWithAssetOperationAsync(request).ConfigureAwait(false);
    }

    private static async Task<int> TryMarkGrantAppliedAsync(string connectionString, Guid grantId, DateTime appliedAtUtc)
    {
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync().ConfigureAwait(false);
        await using var cmd = new NpgsqlCommand(CashShopCoinGrantGuardHelper.ConditionalMarkAppliedSql, conn);
        cmd.Parameters.AddWithValue("appliedAt", appliedAtUtc);
        cmd.Parameters.AddWithValue("id", grantId);
        return await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
    }
}
