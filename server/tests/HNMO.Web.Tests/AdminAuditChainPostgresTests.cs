// <copyright file="AdminAuditChainPostgresTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.IO;
using HNMO.Interfaces;
using HNMO.Persistence.AdminAuth;
using HNMO.Persistence.EntityFramework;
using HNMO.Persistence.EntityFramework.AdminAuth;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using NUnit.Framework;

/// <summary>
/// K3 on a real PostgreSQL server (<c>HNMO_TEST_POSTGRES</c> holds a connection string to a server where the test may
/// create and drop its own database): the admin audit hash chain, its append-only trigger, the daily-usage query and the
/// gift item tags.
/// </summary>
[TestFixture]
[NonParallelizable]
public class AdminAuditChainPostgresTests
{
    private const string TriggerName = "AdminAuditEntryAppendOnly";
    private const string NoTruncateTriggerName = "AdminAuditEntryNoTruncate";
    private const string Tampered = """{"itemCount":999}""";
    private const string Forged = """{"coinCount":999999}""";
    private const string EmptyJson = "{}";

    private string _maintenance = string.Empty;
    private string _dbName = string.Empty;
    private string _dbConn = string.Empty;
    private AdminAuditRepository _repo = null!;

    /// <summary>Creates one database for the fixture with the admin migrations applied.</summary>
    /// <returns>The task.</returns>
    [OneTimeSetUp]
    public async Task OneTimeSetUpAsync()
    {
        var baseConn = Environment.GetEnvironmentVariable("HNMO_TEST_POSTGRES");
        if (string.IsNullOrEmpty(baseConn) || baseConn == "1")
        {
            Assert.Ignore("Set HNMO_TEST_POSTGRES to a PostgreSQL connection string to run the K3 audit chain tests.");
        }

        this._dbName = $"hnmo_k3_{Guid.NewGuid():N}";
        var server = new NpgsqlConnectionStringBuilder(baseConn);
        this._dbConn = new NpgsqlConnectionStringBuilder(baseConn) { Database = this._dbName, CommandTimeout = 120 }.ConnectionString;
        this._maintenance = new NpgsqlConnectionStringBuilder(baseConn) { Database = string.IsNullOrEmpty(server.Database) ? "postgres" : server.Database }.ConnectionString;
        await this.ExecAsync(this._maintenance, $"CREATE DATABASE \"{this._dbName}\"").ConfigureAwait(false);

        // The connection configuration can be set once per process, so the fixture shares one database.
        ConnectionConfigurator.Initialize(new OneDatabaseSettingProvider(this._dbConn));
        await using (var context = new AdminPanelContext())
        {
            await context.Database.MigrateAsync().ConfigureAwait(false);
        }

        this._repo = new AdminAuditRepository(new StorageReadyUsers());
    }

    /// <summary>
    /// Empties the tables before each test. TRUNCATE doesn't fire the append-only row trigger, and the test switches the
    /// TRUNCATE-refusing statement trigger off just for its own clean-up (the production table always keeps it on).
    /// </summary>
    /// <returns>The task.</returns>
    [SetUp]
    public async Task SetUpAsync()
    {
        await this.ExecAsync(
            this._dbConn,
            $"""
            ALTER TABLE admin."AdminAuditEntry" DISABLE TRIGGER "{NoTruncateTriggerName}";
            TRUNCATE admin."AdminAuditEntry";
            ALTER TABLE admin."AdminAuditEntry" ENABLE TRIGGER "{NoTruncateTriggerName}";
            DO $$ BEGIN IF to_regclass('data."GiftItemTag"') IS NOT NULL THEN TRUNCATE data."GiftItemTag"; END IF; END $$;
            DO $$ BEGIN IF to_regclass('data."GmCommandLog"') IS NOT NULL THEN TRUNCATE data."GmCommandLog"; END IF; END $$;
            """).ConfigureAwait(false);
    }

    /// <summary>Drops the test database.</summary>
    /// <returns>The task.</returns>
    [OneTimeTearDown]
    public async Task OneTimeTearDownAsync()
    {
        if (string.IsNullOrEmpty(this._dbName))
        {
            return;
        }

        NpgsqlConnection.ClearAllPools();
        await this.ExecAsync(this._maintenance, $"DROP DATABASE IF EXISTS \"{this._dbName}\" WITH (FORCE)").ConfigureAwait(false);
        this._dbName = string.Empty;
    }
    /// <summary>
    /// Entries are numbered when they become final, not when they start: an entry that started first but completed
    /// last still gets the last place, and the chain stays valid.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task EntriesAreSealedInCompletionOrderAndVerifyAsync()
    {
        var slow = Entry("owner", "gift_box_send", """{"itemCount":1}""", outcome: "Pending", minutesAgo: 5);
        await this._repo.AddAsync(slow).ConfigureAwait(false);
        var fast = Entry("owner", "cashshop_grant", """{"coinCount":10}""", minutesAgo: 4);
        await this._repo.AddAsync(fast).ConfigureAwait(false);
        await this._repo.CompleteAsync(slow.Id, "Succeeded", """{"count":1}""").ConfigureAwait(false);

        var stored = await this.ReadAllAsync().ConfigureAwait(false);
        Assert.That(stored.Single(e => e.Id == fast.Id).ChainSequence, Is.EqualTo(1));
        Assert.That(stored.Single(e => e.Id == slow.Id).ChainSequence, Is.EqualTo(2));
        Assert.That(stored.Single(e => e.Id == slow.Id).PrevHash, Is.EqualTo(stored.Single(e => e.Id == fast.Id).EntryHash));

        var status = await this._repo.VerifyChainAsync().ConfigureAwait(false);
        Assert.That(status.IsValid, Is.True);
        Assert.That(status.CheckedCount, Is.EqualTo(2));
    }

    /// <summary>A pending entry is not in the chain yet and doesn't break it.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task APendingEntryIsNotChainedAsync()
    {
        await this._repo.AddAsync(Entry("owner", "gift_box_send", "{}", minutesAgo: 2)).ConfigureAwait(false);
        var pending = Entry("owner", "gift_box_send", "{}", outcome: "Pending", minutesAgo: 1);
        await this._repo.AddAsync(pending).ConfigureAwait(false);

        var stored = (await this.ReadAllAsync().ConfigureAwait(false)).Single(e => e.Id == pending.Id);
        Assert.That(stored.ChainSequence, Is.Zero);
        Assert.That(stored.EntryHash, Is.Empty);
        Assert.That((await this._repo.VerifyChainAsync().ConfigureAwait(false)).CheckedCount, Is.EqualTo(1));
    }

    /// <summary>Many writers at once still produce one gap-free chain (the advisory lock serializes sealing).</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ConcurrentWritersKeepOneContiguousChainAsync()
    {
        const int writers = 24;
        await Task.WhenAll(Enumerable.Range(0, writers).Select(i => Task.Run(async () =>
            await this._repo.AddAsync(Entry($"admin{i % 3}", "gift_box_send", $$"""{"itemCount":{{i}}}""", minutesAgo: 1)).ConfigureAwait(false)))).ConfigureAwait(false);

        var stored = await this.ReadAllAsync().ConfigureAwait(false);
        Assert.That(stored.Select(e => e.ChainSequence).OrderBy(s => s), Is.EqualTo(Enumerable.Range(1, writers).Select(i => (long)i)));
        var status = await this._repo.VerifyChainAsync().ConfigureAwait(false);
        Assert.That(status.IsValid, Is.True);
        Assert.That(status.CheckedCount, Is.EqualTo(writers));
    }

    /// <summary>The database itself refuses to change or delete a sealed entry, while unsealed rows stay usable.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TheTriggerRefusesToChangeOrDeleteASealedEntryAsync()
    {
        var sealedEntry = Entry("owner", "gift_box_send", """{"itemCount":1}""", minutesAgo: 2);
        await this._repo.AddAsync(sealedEntry).ConfigureAwait(false);
        var pending = Entry("owner", "gift_box_send", "{}", outcome: "Pending", minutesAgo: 1);
        await this._repo.AddAsync(pending).ConfigureAwait(false);

        var update = Assert.ThrowsAsync<PostgresException>(() => this.ExecAsync(
            this._dbConn,
            $"""UPDATE admin."AdminAuditEntry" SET "ArgumentsJson" = '{Tampered}' WHERE "Id" = '{sealedEntry.Id}'"""));
        Assert.That(update!.SqlState, Is.EqualTo(PostgresErrorCodes.InsufficientPrivilege));

        var delete = Assert.ThrowsAsync<PostgresException>(() => this.ExecAsync(
            this._dbConn,
            $"""DELETE FROM admin."AdminAuditEntry" WHERE "Id" = '{sealedEntry.Id}'"""));
        Assert.That(delete!.SqlState, Is.EqualTo(PostgresErrorCodes.InsufficientPrivilege));

        // The repository's own completion of a pending entry still works (it seals it).
        await this._repo.CompleteAsync(pending.Id, "Succeeded", "{}").ConfigureAwait(false);
        Assert.That((await this._repo.VerifyChainAsync().ConfigureAwait(false)).IsValid, Is.True);
    }

    /// <summary>
    /// Negative control: with the trigger switched off (as a database superuser could), an edited row is caught by the
    /// verifier, which names that row.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AnEditedRowFailsVerificationAsync()
    {
        var first = Entry("owner", "gift_box_send", """{"itemCount":1}""", minutesAgo: 3);
        var second = Entry("owner", "cashshop_grant", """{"coinCount":5}""", minutesAgo: 2);
        await this._repo.AddAsync(first).ConfigureAwait(false);
        await this._repo.AddAsync(second).ConfigureAwait(false);
        Assert.That((await this._repo.VerifyChainAsync().ConfigureAwait(false)).IsValid, Is.True);

        await this.WithTriggerOffAsync($"""UPDATE admin."AdminAuditEntry" SET "ArgumentsJson" = '{Tampered}' WHERE "Id" = '{first.Id}'""").ConfigureAwait(false);

        var status = await this._repo.VerifyChainAsync().ConfigureAwait(false);
        Assert.That(status.IsValid, Is.False);
        Assert.That(status.FirstBrokenEntryId, Is.EqualTo(first.Id));
    }

    /// <summary>Negative control: a deleted row in the middle leaves a gap the verifier finds.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ADeletedRowFailsVerificationAsync()
    {
        var entries = Enumerable.Range(0, 3).Select(i => Entry("owner", "gift_box_send", $$"""{"itemCount":{{i}}}""", minutesAgo: 5 - i)).ToList();
        foreach (var entry in entries)
        {
            await this._repo.AddAsync(entry).ConfigureAwait(false);
        }

        await this.WithTriggerOffAsync($"""DELETE FROM admin."AdminAuditEntry" WHERE "Id" = '{entries[1].Id}'""").ConfigureAwait(false);

        var status = await this._repo.VerifyChainAsync().ConfigureAwait(false);
        Assert.That(status.IsValid, Is.False);
        Assert.That(status.FirstBrokenEntryId, Is.EqualTo(entries[2].Id));
    }

    /// <summary>A forged row (right shape, made-up hash) appended behind the repository's back is caught.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AForgedRowFailsVerificationAsync()
    {
        var first = Entry("owner", "gift_box_send", """{"itemCount":1}""", minutesAgo: 2);
        await this._repo.AddAsync(first).ConfigureAwait(false);
        var head = (await this.ReadAllAsync().ConfigureAwait(false)).Single();
        var forgedId = Guid.NewGuid();
        await this.ExecAsync(
            this._dbConn,
            $"""
            INSERT INTO admin."AdminAuditEntry" ("Id", "StartedAt", "CompletedAt", "PrincipalId", "PrincipalName", "Frontend", "Operation", "ArgumentsJson", "ResultJson", "Outcome", "PrevHash", "EntryHash", "ChainSequence")
            VALUES ('{forgedId}', now(), now(), 'gm9', 'gm9', 'AdminPanel', 'cashshop_grant', '{Forged}', '{EmptyJson}', 'Succeeded', '{head.EntryHash}', '{new string('a', 64)}', 2)
            """).ConfigureAwait(false);

        var status = await this._repo.VerifyChainAsync().ConfigureAwait(false);
        Assert.That(status.IsValid, Is.False);
        Assert.That(status.FirstBrokenEntryId, Is.EqualTo(forgedId));
    }

    /// <summary>
    /// A plain TRUNCATE of the audit table is refused by the statement trigger (the chain alone could not see an emptied
    /// table), and the rows are still there. Negative control: with that trigger off, the same TRUNCATE empties the table.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task APlainTruncateIsRefusedAsync()
    {
        await this._repo.AddAsync(Entry("owner", "gift_box_send", """{"itemCount":1}""", minutesAgo: 2)).ConfigureAwait(false);
        await this._repo.AddAsync(Entry("owner", "gift_box_send", "{}", outcome: "Pending", minutesAgo: 1)).ConfigureAwait(false);

        var truncate = Assert.ThrowsAsync<PostgresException>(() => this.ExecAsync(this._dbConn, """TRUNCATE admin."AdminAuditEntry" """));
        Assert.That(truncate!.SqlState, Is.EqualTo(PostgresErrorCodes.InsufficientPrivilege));
        Assert.That(await this.ReadAllAsync().ConfigureAwait(false), Has.Count.EqualTo(2));

        await this.ExecAsync(
            this._dbConn,
            $"""
            ALTER TABLE admin."AdminAuditEntry" DISABLE TRIGGER "{NoTruncateTriggerName}";
            TRUNCATE admin."AdminAuditEntry";
            ALTER TABLE admin."AdminAuditEntry" ENABLE TRIGGER "{NoTruncateTriggerName}";
            """).ConfigureAwait(false);
        Assert.That(await this.ReadAllAsync().ConfigureAwait(false), Is.Empty);
    }

    /// <summary>
    /// Two sealed rows can't share a place in the chain (unique index on ChainSequence among sealed rows), while any
    /// number of unsealed rows keep sequence 0.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ASecondRowWithTheSameChainSequenceIsRefusedAsync()
    {
        await this._repo.AddAsync(Entry("owner", "gift_box_send", """{"itemCount":1}""", minutesAgo: 3)).ConfigureAwait(false);
        await this._repo.AddAsync(Entry("owner", "gift_box_send", "{}", outcome: "Pending", minutesAgo: 2)).ConfigureAwait(false);
        await this._repo.AddAsync(Entry("owner", "gift_box_send", "{}", outcome: "Pending", minutesAgo: 1)).ConfigureAwait(false);

        var duplicate = Assert.ThrowsAsync<PostgresException>(() => this.ExecAsync(
            this._dbConn,
            $"""
            INSERT INTO admin."AdminAuditEntry" ("Id", "StartedAt", "CompletedAt", "PrincipalId", "PrincipalName", "Frontend", "Operation", "ArgumentsJson", "ResultJson", "Outcome", "PrevHash", "EntryHash", "ChainSequence")
            VALUES ('{Guid.NewGuid()}', now(), now(), 'gm9', 'gm9', 'AdminPanel', 'cashshop_grant', '{Forged}', '{EmptyJson}', 'Succeeded', '', '{new string('a', 64)}', 1)
            """));
        Assert.That(duplicate!.SqlState, Is.EqualTo(PostgresErrorCodes.UniqueViolation));

        var stored = await this.ReadAllAsync().ConfigureAwait(false);
        Assert.That(stored.Count(e => e.ChainSequence == 0), Is.EqualTo(2));
    }

    /// <summary>The daily-usage query returns only that admin's succeeded gift entries since the start time.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task DailyUsageQueryReturnsOnlyTheAdminsSucceededGiftsSinceAsync()
    {
        var since = DateTime.UtcNow.AddHours(-1);
        await this._repo.AddAsync(Entry("gm1", "gift_box_send", """{"itemCount":2}""", minutesAgo: 10)).ConfigureAwait(false);
        await this._repo.AddAsync(Entry("gm1", "cashshop_grant", """{"coinCount":50}""", minutesAgo: 9)).ConfigureAwait(false);
        await this._repo.AddAsync(Entry("gm1", "gift_box_send", """{"itemCount":7}""", outcome: "Failed", minutesAgo: 8)).ConfigureAwait(false);
        await this._repo.AddAsync(Entry("gm1", "gift_box_send", """{"itemCount":9}""", minutesAgo: 120)).ConfigureAwait(false);
        await this._repo.AddAsync(Entry("gm2", "gift_box_send", """{"itemCount":3}""", minutesAgo: 7)).ConfigureAwait(false);
        await this._repo.AddAsync(Entry("gm1", "characters_get", "{}", minutesAgo: 6)).ConfigureAwait(false);

        var used = await this._repo.ReadSucceededSinceAsync("gm1", "gm1", since, ["gift_box_send", "cashshop_grant"]).ConfigureAwait(false);
        Assert.That(used.Select(e => e.ArgumentsJson), Is.EquivalentTo(new[] { """{"itemCount":2}""", """{"coinCount":50}""" }));
    }

    /// <summary>Gift item tags survive a restart (a new store), and an unbind is kept.</summary>
    [Test]
    public void GiftItemTagsArePersistedAndSurviveARestart()
    {
        var serial = Guid.NewGuid();
        var created = DateTimeOffset.UtcNow;
        var store = new PostgresGiftItemStore(this._dbConn);
        Assert.That(store.TryGet(serial), Is.Null);
        store.Upsert(new GiftItemTag(serial, IsGift: true, IsBound: true, GiftId: Guid.NewGuid(), Source: "GiftBox", GrantedBy: "owner", Reason: "Launch event winner", CreatedAtUtc: created));

        var restarted = new PostgresGiftItemStore(this._dbConn);
        var loaded = restarted.TryGet(serial);
        Assert.That(loaded, Is.Not.Null);
        Assert.That(loaded!.IsBound, Is.True);
        Assert.That(loaded.GrantedBy, Is.EqualTo("owner"));
        Assert.That(loaded.Reason, Is.EqualTo("Launch event winner"));

        restarted.Upsert(loaded with { IsBound = false, UnboundBy = "owner", UnboundReason = "Support ticket 42", UnboundAtUtc = DateTimeOffset.UtcNow });
        var again = new PostgresGiftItemStore(this._dbConn).TryGet(serial);
        Assert.That(again!.IsBound, Is.False);
        Assert.That(again.IsGift, Is.True);
        Assert.That(again.UnboundReason, Is.EqualTo("Support ticket 42"));
    }

    /// <summary>
    /// K3 review #5: an upsert of an existing tag writes its new gift time (ON CONFLICT updates CreatedAtUtc), so a
    /// re-bound item counts its auto-unbind days from the newer gift.
    /// </summary>
    [Test]
    public void AnUpsertUpdatesTheGiftTime()
    {
        var serial = Guid.NewGuid();
        var old = DateTimeOffset.UtcNow.AddDays(-40);
        var recent = DateTimeOffset.UtcNow.AddDays(-1);
        var store = new PostgresGiftItemStore(this._dbConn);
        var tag = new GiftItemTag(serial, IsGift: true, IsBound: true, GiftId: Guid.NewGuid(), Source: "GiftBox", GrantedBy: "owner", Reason: "Launch event winner", CreatedAtUtc: old);
        store.Upsert(tag);
        store.Upsert(tag with { CreatedAtUtc = recent });

        var loaded = new PostgresGiftItemStore(this._dbConn).TryGet(serial);
        Assert.That(loaded!.CreatedAtUtc, Is.EqualTo(recent).Within(TimeSpan.FromMilliseconds(1)));
    }

    /// <summary>
    /// K3 review #4(c): parallel delegate gifts on PostgreSQL are reserved one after another under the advisory lock,
    /// so exactly the daily limit passes.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ParallelReservationsStayInsideTheLimitAsync()
    {
        const int limit = 5;
        var since = DateTime.UtcNow.AddHours(-1);
        var attempts = Enumerable.Range(0, 20).Select(_ => Task.Run(async () =>
        {
            var repo = new AdminAuditRepository(new StorageReadyUsers());
            var reservation = Entry("gm1", "gift_reservation", """{"itemCount":1}""", minutesAgo: 0);
            var refusal = await repo.ReserveAsync(
                "gm1",
                "gm1",
                since,
                ["gift_reservation"],
                entries => entries.Count >= limit ? "limit" : null,
                reservation).ConfigureAwait(false);
            return refusal is null;
        })).ToArray();

        var allowed = (await Task.WhenAll(attempts).ConfigureAwait(false)).Count(a => a);

        Assert.That(allowed, Is.EqualTo(limit));
        var used = await this._repo.ReadSucceededSinceAsync("gm1", "gm1", since, ["gift_reservation"]).ConfigureAwait(false);
        Assert.That(used, Has.Count.EqualTo(limit));
    }

    /// <summary>
    /// The GM command log keeps every row across a restart (a new store) and pages newest first, with refused rows
    /// and their refusal reason.
    /// </summary>
    [Test]
    public void GmCommandLogIsPersistedAndPagedNewestFirst()
    {
        var store = new PostgresGmCommandLogStore(this._dbConn);
        Assert.That(store.ReadPage(0, 10).Total, Is.Zero);
        var older = new GmCommandLogEntry(Guid.NewGuid(), DateTimeOffset.UtcNow.AddMinutes(-2), "owner", "HostGm", "/setmoney", "Hero", "money=5000000", string.Empty, "Allowed", null);
        var newer = new GmCommandLogEntry(Guid.NewGuid(), DateTimeOffset.UtcNow.AddMinutes(-1), "plaingm", "Gm2", "/item", "Gm2", "0:1+0", "Event prize for the winner", "Refused", "Only the host or a delegated admin may give items or coins.");
        store.Append(older);
        store.Append(newer);

        var (items, total) = new PostgresGmCommandLogStore(this._dbConn).ReadPage(0, 10);
        Assert.That(total, Is.EqualTo(2));
        Assert.That(items.Select(i => i.Id), Is.EqualTo(new[] { newer.Id, older.Id }));
        Assert.That(items[0].Outcome, Is.EqualTo("Refused"));
        Assert.That(items[0].RefusalReason, Does.Contain("host"));
        Assert.That(items[0].Reason, Is.EqualTo("Event prize for the winner"));
        Assert.That(items[1].Values, Is.EqualTo("money=5000000"));
        Assert.That(items[1].RefusalReason, Is.Null);
        Assert.That(new PostgresGmCommandLogStore(this._dbConn).ReadPage(1, 10).Items.Single().Id, Is.EqualTo(older.Id));
    }
    /// <summary>
    /// Log retention runs its real SQL against the admin audit table: it archives and deletes only old unsealed rows,
    /// keeps every sealed row (forever), and the chain still verifies afterwards.
    /// </summary>
    [Test]
    public async Task RetentionArchivesOnlyOldUnsealedAuditRowsAsync()
    {
        var sealedOld = Entry("owner", "gift_box_send", """{"itemCount":1}""", minutesAgo: 600);
        await this._repo.AddAsync(sealedOld).ConfigureAwait(false);
        var pendingOld = Entry("gm1", "cashshop_grant", """{"coinCount":5}""", outcome: "Pending", minutesAgo: 600);
        await this._repo.AddAsync(pendingOld).ConfigureAwait(false);
        var pendingNew = Entry("gm1", "cashshop_grant", EmptyJson, outcome: "Pending", minutesAgo: 1);
        await this._repo.AddAsync(pendingNew).ConfigureAwait(false);

        var archiveDir = Path.Combine(Path.GetTempPath(), "hnmo-k3-retention-" + Guid.NewGuid().ToString("N"));
        try
        {
            var result = PostgresDbLogRetentionStore.ExportAndPurgePostgres(this._dbConn, DateTime.UtcNow.AddMinutes(-60), archiveDir);

            Assert.That(result.DeletedAuditRows, Is.EqualTo(1));
            Assert.That(result.ExportArchivePath, Is.Not.Null.And.Not.Empty);
            var ids = (await this.ReadAllAsync().ConfigureAwait(false)).Select(e => e.Id).ToList();
            Assert.That(ids, Is.EquivalentTo(new[] { sealedOld.Id, pendingNew.Id }));

            await using var file = File.OpenRead(result.ExportArchivePath!);
            await using var gzip = new System.IO.Compression.GZipStream(file, System.IO.Compression.CompressionMode.Decompress);
            using var json = await System.Text.Json.JsonDocument.ParseAsync(gzip).ConfigureAwait(false);
            var archived = json.RootElement.GetProperty("auditEntries").EnumerateArray().Single();
            Assert.That(archived.GetProperty("id").GetGuid(), Is.EqualTo(pendingOld.Id));
            Assert.That(archived.GetProperty("principalName").GetString(), Is.EqualTo("gm1"));
            Assert.That(archived.GetProperty("operation").GetString(), Is.EqualTo("cashshop_grant"));
            Assert.That(archived.GetProperty("argumentsJson").GetString(), Is.EqualTo("""{"coinCount":5}"""));

            Assert.That((await this._repo.VerifyChainAsync().ConfigureAwait(false)).IsValid, Is.True);
        }
        finally
        {
            if (Directory.Exists(archiveDir))
            {
                Directory.Delete(archiveDir, recursive: true);
            }
        }
    }

    private static AdminAuditEntry Entry(string who, string operation, string arguments, string outcome = "Succeeded", int minutesAgo = 1) => new()
    {
        Id = Guid.NewGuid(),
        StartedAt = DateTime.UtcNow.AddMinutes(-minutesAgo),
        CompletedAt = outcome == "Pending" ? null : DateTime.UtcNow.AddMinutes(-minutesAgo),
        PrincipalId = who,
        PrincipalName = who,
        Frontend = "AdminPanel",
        Operation = operation,
        ArgumentsJson = arguments,
        ResultJson = "{}",
        Outcome = outcome,
    };

    private async Task<List<AdminAuditEntry>> ReadAllAsync()
    {
        await using var context = new AdminPanelContext();
        return await context.AdminAuditEntries.AsNoTracking().ToListAsync().ConfigureAwait(false);
    }

    private async Task WithTriggerOffAsync(string sql)
    {
        await this.ExecAsync(
            this._dbConn,
            $"""
            ALTER TABLE admin."AdminAuditEntry" DISABLE TRIGGER "{TriggerName}";
            {sql};
            ALTER TABLE admin."AdminAuditEntry" ENABLE TRIGGER "{TriggerName}";
            """).ConfigureAwait(false);
    }

    private async Task ExecAsync(string connectionString, string sql)
    {
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync().ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
    }

    private sealed class StorageReadyUsers : IAdminUserRepository
    {
        public ValueTask<bool> EnsureStorageAsync(System.Threading.CancellationToken cancellationToken = default) => ValueTask.FromResult(true);

        public ValueTask<int> GetCountAsync(System.Threading.CancellationToken cancellationToken = default) => ValueTask.FromResult(0);

        public ValueTask<IList<AdminUser>> GetAllAsync(System.Threading.CancellationToken cancellationToken = default) => ValueTask.FromResult<IList<AdminUser>>([]);

        public ValueTask<AdminUser?> GetByIdAsync(Guid id, System.Threading.CancellationToken cancellationToken = default) => ValueTask.FromResult<AdminUser?>(null);

        public ValueTask<AdminUser?> GetByNormalizedLoginNameAsync(string normalizedLoginName, System.Threading.CancellationToken cancellationToken = default) => ValueTask.FromResult<AdminUser?>(null);

        public ValueTask AddAsync(AdminUser user, System.Threading.CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        public ValueTask UpdateAsync(AdminUser user, System.Threading.CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        public ValueTask<bool> TryAdvanceTotpStepAsync(Guid userId, long step, System.Threading.CancellationToken cancellationToken = default) => ValueTask.FromResult(false);

        public ValueTask DeleteAsync(AdminUser user, System.Threading.CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
    }

    private sealed class OneDatabaseSettingProvider(string connectionString) : IDatabaseConnectionSettingProvider
    {
        public Task Initialization { get; } = Task.CompletedTask;

        public ConnectionSetting GetConnectionSetting<TContextType>()
            where TContextType : DbContext
            => new() { ContextTypeName = typeof(TContextType).FullName, ConnectionString = connectionString, DatabaseEngine = DatabaseEngine.Npgsql };

        public ConnectionSetting GetConnectionSetting(Type contextType)
            => new() { ContextTypeName = contextType.FullName, ConnectionString = connectionString, DatabaseEngine = DatabaseEngine.Npgsql };

        public Task InitializeAsync(System.Threading.CancellationToken cancellationToken) => Task.CompletedTask;

        public bool IsConfigurationChanged(Type contextType, ConnectionSetting currentSetting) => false;
    }
}
