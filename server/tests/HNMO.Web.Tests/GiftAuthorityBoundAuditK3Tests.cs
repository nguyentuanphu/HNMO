// <copyright file="GiftAuthorityBoundAuditK3Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.IO;
using System.Text.Json;
using HNMO.Interfaces;
using HNMO.Persistence.AdminAuth;
using HNMO.Persistence.EntityFramework;
using HNMO.Persistence.EntityFramework.AdminAuth;
using HNMO.Web.AdminPanel.Operations;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using NUnit.Framework;

/// <summary>
/// K3 tests: host/delegated gift authority, daily limits, mandatory 10-char reasons, bound gift items,
/// unbinding, and append-only hash-chained <see cref="AdminAuditEntry"/> verification.
/// </summary>
[TestFixture]
[NonParallelizable]
public class GiftAuthorityBoundAuditK3Tests
{
    private DirectoryInfo _dir = null!;

    /// <summary>Isolates HostSettings and GiftItemRegistry per test.</summary>
    [SetUp]
    public void SetUp()
    {
        this._dir = Directory.CreateTempSubdirectory("hnmo-k3-");
        AdminGiftAuthorityService.HostSettingsPathOverride = Path.Combine(this._dir.FullName, "hnmo-settings.json");
        GiftItemRegistry.ResetForTests();
    }

    /// <summary>Cleans up temporary test directory and static overrides.</summary>
    [TearDown]
    public void TearDown()
    {
        AdminGiftAuthorityService.HostSettingsPathOverride = null;
        GiftItemRegistry.ResetForTests();
        if (this._dir.Exists)
        {
            this._dir.Delete(recursive: true);
        }
    }

    /// <summary>Verifies host-only, delegation, 10-char reason, daily limits, and revocation.</summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task AuthorizeGift_EnforcesHostDelegationReasonAndDailyLimitsAsync()
    {
        var settings = new HostSettings
        {
            HostLoginName = "owner",
            GiftBoundByDefault = true,
            GmItemChatCommandEnabled = false,
            GiftDelegates =
            [
                new GiftDelegateRule
                {
                    LoginName = "gm1",
                    DailyItemLimit = 2,
                    DailyCoinLimit = 500,
                    GrantedBy = "owner",
                    GrantedAtUtc = DateTimeOffset.UtcNow,
                },
            ],
        };
        AdminGiftAuthorityService.SaveHostSettings(settings);

        var host = new AdminActor("owner", "owner", "AdminPanel", [AdminRoles.Administrator]);
        var gm1 = new AdminActor("gm1", "gm1", "AdminPanel", [AdminRoles.Administrator]);
        var other = new AdminActor("otheradmin", "otheradmin", "AdminPanel", [AdminRoles.Administrator]);

        // Host is always allowed.
        await AdminGiftAuthorityService.AuthorizeGiftAsync(host, "ok", 10, 10000).ConfigureAwait(false);

        // Non-delegated admin is rejected.
        var exOther = Assert.ThrowsAsync<AdminOperationException>(async () =>
            await AdminGiftAuthorityService.AuthorizeGiftAsync(other, "valid long reason", 1, 0).ConfigureAwait(false));
        Assert.That(exOther!.Kind, Is.EqualTo(AdminOperationErrorKind.Forbidden));

        // Delegated admin with short reason (<10 chars) is rejected.
        var exShort = Assert.ThrowsAsync<AdminOperationException>(async () =>
            await AdminGiftAuthorityService.AuthorizeGiftAsync(gm1, "too short", 1, 0).ConfigureAwait(false));
        Assert.That(exShort!.Kind, Is.EqualTo(AdminOperationErrorKind.InvalidInput));

        // Delegated admin with >= 10 char reason and existing audit usage hitting daily limit.
        var audit = new FakeAuditRepo();
        await audit.AddAsync(new AdminAuditEntry
        {
            Id = Guid.NewGuid(),
            StartedAt = DateTime.UtcNow,
            CompletedAt = DateTime.UtcNow,
            PrincipalId = "gm1",
            PrincipalName = "gm1",
            Frontend = "AdminPanel",
            Operation = "gift_box_send",
            ArgumentsJson = JsonSerializer.Serialize(new { itemCount = 2, coinCount = 400 }),
            ResultJson = "{}",
            Outcome = "Succeeded",
        }).ConfigureAwait(false);

        // Exceeds DailyItemLimit (2 + 1 > 2).
        var exItems = Assert.ThrowsAsync<AdminOperationException>(async () =>
            await AdminGiftAuthorityService.AuthorizeGiftAsync(gm1, "Compensation for downtime", 1, 0, audit).ConfigureAwait(false));
        Assert.That(exItems!.Kind, Is.EqualTo(AdminOperationErrorKind.Forbidden));

        // Exceeds DailyCoinLimit (400 + 200 > 500).
        var exCoins = Assert.ThrowsAsync<AdminOperationException>(async () =>
            await AdminGiftAuthorityService.AuthorizeGiftAsync(gm1, "Compensation for downtime", 0, 200, audit).ConfigureAwait(false));
        Assert.That(exCoins!.Kind, Is.EqualTo(AdminOperationErrorKind.Forbidden));

        // Within remaining coin limit (400 + 100 <= 500) succeeds.
        await AdminGiftAuthorityService.AuthorizeGiftAsync(gm1, "Compensation for downtime", 0, 100, audit).ConfigureAwait(false);

        // Revoking removes right immediately.
        settings.GiftDelegates.Clear();
        AdminGiftAuthorityService.SaveHostSettings(settings);
        Assert.ThrowsAsync<AdminOperationException>(async () =>
            await AdminGiftAuthorityService.AuthorizeGiftAsync(gm1, "Compensation for downtime", 0, 10, audit).ConfigureAwait(false));
    }

    /// <summary>Verifies GiftItemRegistry bound flag, unbinding with reason, and default bound setting.</summary>
    [Test]
    public void GiftItemRegistry_TracksBoundStateAndUnbindsWithReason()
    {
        var serial = Guid.NewGuid();
        var giftId = Guid.NewGuid();
        GiftItemRegistry.Register(new GiftItemTag(
            serial,
            IsGift: true,
            IsBound: AdminGiftAuthorityService.ResolveBound(null),
            GiftId: giftId,
            Source: "GiftBox",
            GrantedBy: "owner",
            Reason: "Launch event winner",
            CreatedAtUtc: DateTimeOffset.UtcNow));

        Assert.That(GiftItemRegistry.IsGift(serial), Is.True);
        Assert.That(GiftItemRegistry.IsBound(serial), Is.True);

        var unbound = GiftItemRegistry.Unbind(serial, "owner", "Player won tradable upgrade");
        Assert.That(unbound, Is.Not.Null);
        Assert.That(GiftItemRegistry.IsGift(serial), Is.True);
        Assert.That(GiftItemRegistry.IsBound(serial), Is.False);
        Assert.That(unbound!.UnboundBy, Is.EqualTo("owner"));
        Assert.That(unbound.UnboundReason, Is.EqualTo("Player won tradable upgrade"));
    }

    /// <summary>Verifies SHA-256 hash chain detects direct DB tampering.</summary>
    [Test]
    public void AdminAuditHashChain_DetectsTampering()
    {
        var e1 = new AdminAuditEntry
        {
            Id = Guid.NewGuid(),
            StartedAt = new DateTime(2026, 12, 11, 1, 0, 0, DateTimeKind.Utc),
            PrincipalId = "owner",
            PrincipalName = "owner",
            Frontend = "AdminPanel",
            Operation = "gift_box_send",
            ArgumentsJson = """{"itemCount":1}""",
            ResultJson = """{"count":1}""",
            Outcome = "Succeeded",
        };
        e1.PrevHash = string.Empty;
        e1.EntryHash = AdminAuditHashChain.ComputeHash(e1, e1.PrevHash);

        var e2 = new AdminAuditEntry
        {
            Id = Guid.NewGuid(),
            StartedAt = new DateTime(2026, 12, 11, 1, 1, 0, DateTimeKind.Utc),
            PrincipalId = "gm1",
            PrincipalName = "gm1",
            Frontend = "AdminPanel",
            Operation = "gift_item_unbind",
            ArgumentsJson = """{"reason":"Verified"}""",
            ResultJson = """{"unbound":true}""",
            Outcome = "Succeeded",
        };
        e2.PrevHash = e1.EntryHash;
        e2.EntryHash = AdminAuditHashChain.ComputeHash(e2, e2.PrevHash);

        Assert.That(AdminAuditHashChain.Verify([e1, e2]).IsValid, Is.True);

        // Simulate a direct DB edit on e1.
        e1.ArgumentsJson = """{"itemCount":999}""";
        var tampered = AdminAuditHashChain.Verify([e1, e2]);
        Assert.That(tampered.IsValid, Is.False);
        Assert.That(tampered.FirstBrokenEntryId, Is.EqualTo(e1.Id));
    }

    /// <summary>
    /// Verifies hash-chained <see cref="AdminAuditRepository"/> against real PostgreSQL (<c>HNMO_TEST_POSTGRES</c>)
    /// including detection of a direct SQL <c>UPDATE</c>.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task Postgres_AdminAuditChain_VerifiesAndDetectsDirectSqlTamperAsync()
    {
        var baseConn = Environment.GetEnvironmentVariable("HNMO_TEST_POSTGRES");
        if (string.IsNullOrEmpty(baseConn))
        {
            Assert.Ignore("Set HNMO_TEST_POSTGRES to run the PostgreSQL K3 audit chain test.");
        }

        var dbName = $"hnmo_k3_{Guid.NewGuid():N}";
        var server = new NpgsqlConnectionStringBuilder(baseConn);
        var dbConn = $"Server={server.Host};Port={server.Port};User Id={server.Username};Password={server.Password};Database={dbName};Command Timeout=120;";
        var maintenance = new NpgsqlConnectionStringBuilder(baseConn) { Database = "postgres" };

        await using (var conn = new NpgsqlConnection(maintenance.ConnectionString))
        {
            await conn.OpenAsync().ConfigureAwait(false);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = $"CREATE DATABASE \"{dbName}\"";
            await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
        }

        ConnectionConfigurator.Initialize(new OneDatabaseSettingProvider(dbConn));
        try
        {
            await using (var adminInit = new AdminPanelContext())
            {
                await adminInit.Database.MigrateAsync().ConfigureAwait(false);
            }

            var repo = new AdminAuditRepository(new DummyAdminUserRepo());
            var e1 = new AdminAuditEntry
            {
                Id = Guid.NewGuid(),
                StartedAt = DateTime.UtcNow.AddMinutes(-2),
                CompletedAt = DateTime.UtcNow.AddMinutes(-2),
                PrincipalId = "owner",
                PrincipalName = "owner",
                Frontend = "AdminPanel",
                Operation = "gift_box_send",
                ArgumentsJson = """{"itemCount":1}""",
                ResultJson = """{"count":1}""",
                Outcome = "Succeeded",
            };
            var e2 = new AdminAuditEntry
            {
                Id = Guid.NewGuid(),
                StartedAt = DateTime.UtcNow.AddMinutes(-1),
                CompletedAt = DateTime.UtcNow.AddMinutes(-1),
                PrincipalId = "owner",
                PrincipalName = "owner",
                Frontend = "AdminPanel",
                Operation = "gift_item_unbind",
                ArgumentsJson = """{"reason":"Support ticket"}""",
                ResultJson = """{"unbound":true}""",
                Outcome = "Succeeded",
            };
            await repo.AddAsync(e1).ConfigureAwait(false);
            await repo.AddAsync(e2).ConfigureAwait(false);

            var cleanStatus = await repo.VerifyChainAsync().ConfigureAwait(false);
            Assert.That(cleanStatus.IsValid, Is.True);
            Assert.That(cleanStatus.CheckedCount, Is.EqualTo(2));

            // Simulate direct database edit bypassing AdminAuditRepository.
            await using (var tamperConn = new NpgsqlConnection(dbConn))
            {
                await tamperConn.OpenAsync().ConfigureAwait(false);
                await using var tamperCmd = tamperConn.CreateCommand();
                tamperCmd.CommandText = """UPDATE admin."AdminAuditEntry" SET "ArgumentsJson" = '{"itemCount":999}' WHERE "Id" = @id""";
                tamperCmd.Parameters.AddWithValue("id", e1.Id);
                await tamperCmd.ExecuteNonQueryAsync().ConfigureAwait(false);
            }

            var brokenStatus = await repo.VerifyChainAsync().ConfigureAwait(false);
            Assert.That(brokenStatus.IsValid, Is.False);
            Assert.That(brokenStatus.FirstBrokenEntryId, Is.EqualTo(e1.Id));
        }
        finally
        {
            NpgsqlConnection.ClearAllPools();
            await using var conn = new NpgsqlConnection(maintenance.ConnectionString);
            await conn.OpenAsync().ConfigureAwait(false);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = $"DROP DATABASE IF EXISTS \"{dbName}\" WITH (FORCE)";
            await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
        }
    }

    private sealed class FakeAuditRepo : IAdminAuditRepository
    {
        private readonly List<AdminAuditEntry> _entries = [];

        public ValueTask AddAsync(AdminAuditEntry entry, System.Threading.CancellationToken cancellationToken = default)
        {
            this._entries.Add(entry);
            return ValueTask.CompletedTask;
        }

        public ValueTask CompleteAsync(Guid id, string outcome, string resultJson, System.Threading.CancellationToken cancellationToken = default)
            => ValueTask.CompletedTask;

        public ValueTask<AdminAuditEntry?> GetAsync(Guid id, System.Threading.CancellationToken cancellationToken = default)
            => ValueTask.FromResult(this._entries.FirstOrDefault(e => e.Id == id));

        public ValueTask<(IReadOnlyList<AdminAuditEntry> Items, int Total)> ReadAsync(int offset, int limit, System.Threading.CancellationToken cancellationToken = default)
            => ValueTask.FromResult<(IReadOnlyList<AdminAuditEntry>, int)>((this._entries.Skip(offset).Take(limit).ToList(), this._entries.Count));
    }

    private sealed class DummyAdminUserRepo : IAdminUserRepository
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
