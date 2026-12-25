// <copyright file="AdminAuditChainGuardsK3Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.Threading;
using Bunit;
using HNMO.DataModel.Configuration;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.AdminAuth;
using HNMO.Persistence.EntityFramework.AdminAuth;
using HNMO.Persistence.EntityFramework.Migrations.AdminPanel;
using HNMO.Persistence.Initialization.Updates;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Services;
using HNMO.Web.Tests.Dashboard;
using HNMO.Web.Tests.Mcp;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using NUnit.Framework;

/// <summary>
/// K3 review fixes for the admin audit hash chain: the unique chain sequence and the TRUNCATE guard (migration and
/// model), the unambiguous versioned hash payload, "unknown" instead of "valid" for stores without a chain, and the
/// cached dashboard check that logs a broken chain.
/// </summary>
[TestFixture]
public class AdminAuditChainGuardsK3Tests
{
    private const string IndexName = "IX_AdminAuditEntry_ChainSequence";

    /// <summary>The migration makes ChainSequence unique among sealed rows and refuses TRUNCATE with a statement trigger.</summary>
    [Test]
    public void TheGuardsMigrationAddsAUniqueSealedSequenceIndexAndATruncateTrigger()
    {
        var migration = new AddAdminAuditChainGuards();
        var create = migration.UpOperations.OfType<CreateIndexOperation>().Single();
        Assert.That(create.Name, Is.EqualTo(IndexName));
        Assert.That(create.Columns, Is.EqualTo(new[] { "ChainSequence" }));
        Assert.That(create.IsUnique, Is.True);
        Assert.That(create.Filter, Is.EqualTo("\"ChainSequence\" > 0"));
        Assert.That(migration.UpOperations.OfType<DropIndexOperation>().Single().Name, Is.EqualTo(IndexName));

        var sql = string.Join("\n", migration.UpOperations.OfType<SqlOperation>().Select(o => o.Sql));
        Assert.That(sql, Does.Contain("BEFORE TRUNCATE ON admin.\"AdminAuditEntry\""));
        Assert.That(sql, Does.Contain("FOR EACH STATEMENT"));
        Assert.That(sql, Does.Contain("RAISE EXCEPTION"));

        // Down restores the old, non-unique index and removes the trigger.
        var down = migration.DownOperations.OfType<CreateIndexOperation>().Single();
        Assert.That(down.IsUnique, Is.False);
        Assert.That(string.Join("\n", migration.DownOperations.OfType<SqlOperation>().Select(o => o.Sql)), Does.Contain("DROP TRIGGER IF EXISTS \"AdminAuditEntryNoTruncate\""));
    }

    /// <summary>
    /// The model snapshot and the migration's target model both have the unique filtered index; the previous
    /// migration's model (negative control) still has the plain one.
    /// </summary>
    [Test]
    public void TheModelSnapshotHasTheUniqueFilteredIndex()
    {
        var snapshotType = typeof(AdminPanelContext).Assembly.GetType("HNMO.Persistence.EntityFramework.Migrations.AdminPanel.AdminPanelContextModelSnapshot", throwOnError: true)!;
        var snapshot = (ModelSnapshot)Activator.CreateInstance(snapshotType, nonPublic: true)!;
        AssertSequenceIndex(snapshot.Model, unique: true);
        AssertSequenceIndex(new AddAdminAuditChainGuards().TargetModel!, unique: true);
        AssertSequenceIndex(new AddAdminAuditHashChain().TargetModel!, unique: false);
    }

    /// <summary>
    /// Two different entries whose fields contain "|" had the same version 1 payload (negative control: the old
    /// scheme is ambiguous); the version 2 payload and hash tell them apart.
    /// </summary>
    [Test]
    public void FieldsWithPipesNoLongerProduceTheSamePayload()
    {
        var id = Guid.NewGuid();
        var started = new DateTime(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc);
        var first = Entry(id, started, principalId: "gm|x", principalName: "y");
        var second = Entry(id, started, principalId: "gm", principalName: "x|y");

        Assert.That(AdminAuditHashChain.BuildLegacyPayload(first, "AB"), Is.EqualTo(AdminAuditHashChain.BuildLegacyPayload(second, "AB")), "the old payload was ambiguous");
        Assert.That(AdminAuditHashChain.ComputeLegacyHash(first, "AB"), Is.EqualTo(AdminAuditHashChain.ComputeLegacyHash(second, "AB")));

        Assert.That(AdminAuditHashChain.BuildPayload(first, "AB"), Is.Not.EqualTo(AdminAuditHashChain.BuildPayload(second, "AB")));
        Assert.That(AdminAuditHashChain.ComputeHash(first, "AB"), Is.Not.EqualTo(AdminAuditHashChain.ComputeHash(second, "AB")));
        Assert.That(AdminAuditHashChain.BuildPayload(first, "AB"), Does.StartWith(AdminAuditHashChain.PayloadV2Marker));

        // Moving a pipe between the JSON fields doesn't collide either.
        var third = Entry(id, started, arguments: "{}|{}", result: "{}");
        var fourth = Entry(id, started, arguments: "{}", result: "{}|{}");
        Assert.That(AdminAuditHashChain.ComputeHash(third, string.Empty), Is.Not.EqualTo(AdminAuditHashChain.ComputeHash(fourth, string.Empty)));
    }

    /// <summary>A new seal uses version 2, and a sealed entry edited by moving a "|" between fields fails verification.</summary>
    [Test]
    public void AV2EntryEditedByShiftingAPipeFailsVerification()
    {
        var entry = Entry(Guid.NewGuid(), DateTime.UtcNow, principalId: "gm|x", principalName: "y");
        AdminAuditHashChain.Seal(entry, 0, string.Empty);
        Assert.That(entry.EntryHash, Is.EqualTo(AdminAuditHashChain.ComputeHash(entry, string.Empty)));
        Assert.That(AdminAuditHashChain.Verify([entry]).IsValid, Is.True);

        entry.PrincipalId = "gm";
        entry.PrincipalName = "x|y";
        var status = AdminAuditHashChain.Verify([entry]);
        Assert.That(status.IsBroken, Is.True);
        Assert.That(status.FirstBrokenEntryId, Is.EqualTo(entry.Id));
    }

    /// <summary>Rows sealed with the version 1 payload still verify, and the chain can continue with version 2 rows.</summary>
    [Test]
    public void OldV1RowsStillVerifyAndNewV2RowsFollowThem()
    {
        var old1 = Entry(Guid.NewGuid(), DateTime.UtcNow.AddMinutes(-3));
        var old2 = Entry(Guid.NewGuid(), DateTime.UtcNow.AddMinutes(-2));
        SealLegacy(old1, 0, string.Empty);
        SealLegacy(old2, old1.ChainSequence, old1.EntryHash);
        Assert.That(AdminAuditHashChain.Verify([old1, old2]), Is.EqualTo(new AdminAuditChainStatus(true, 2, null)));

        var fresh = Entry(Guid.NewGuid(), DateTime.UtcNow);
        AdminAuditHashChain.Seal(fresh, old2.ChainSequence, old2.EntryHash);
        Assert.That(fresh.EntryHash, Is.Not.EqualTo(AdminAuditHashChain.ComputeLegacyHash(fresh, old2.EntryHash)));
        Assert.That(AdminAuditHashChain.Verify([fresh, old1, old2]), Is.EqualTo(new AdminAuditChainStatus(true, 3, null)));

        // An edited old row is still caught.
        old1.ArgumentsJson = """{"itemCount":999}""";
        Assert.That(AdminAuditHashChain.Verify([fresh, old1, old2]).FirstBrokenEntryId, Is.EqualTo(old1.Id));
    }

    /// <summary>Once a version 2 row is in the chain, a later row can't fall back to the ambiguous version 1 payload.</summary>
    [Test]
    public void AV1RowAfterAV2RowFailsVerification()
    {
        var first = Entry(Guid.NewGuid(), DateTime.UtcNow.AddMinutes(-1));
        AdminAuditHashChain.Seal(first, 0, string.Empty);
        var downgraded = Entry(Guid.NewGuid(), DateTime.UtcNow);
        SealLegacy(downgraded, first.ChainSequence, first.EntryHash);

        var status = AdminAuditHashChain.Verify([first, downgraded]);
        Assert.That(status.IsBroken, Is.True);
        Assert.That(status.FirstBrokenEntryId, Is.EqualTo(downgraded.Id));
        Assert.That(status.CheckedCount, Is.EqualTo(1));
    }

    /// <summary>
    /// A store without a hash chain (the interface default, used by the in-memory store) says "unknown", not valid.
    /// Negative control: a store that really verifies an empty chain says verified and valid.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TheDefaultVerificationIsUnknownNotValidAsync()
    {
        IAdminAuditRepository memory = new InMemoryAdminAuditRepository();
        await memory.AddAsync(Entry(Guid.NewGuid(), DateTime.UtcNow)).ConfigureAwait(false);

        var status = await memory.VerifyChainAsync().ConfigureAwait(false);
        Assert.That(status.IsVerified, Is.False);
        Assert.That(status.IsValid, Is.False);
        Assert.That(status.IsBroken, Is.False);
        Assert.That(status, Is.EqualTo(AdminAuditChainStatus.Unknown));

        var verified = AdminAuditHashChain.Verify([]);
        Assert.That(verified.IsVerified, Is.True);
        Assert.That(verified.IsValid, Is.True);
        Assert.That(verified, Is.Not.EqualTo(AdminAuditChainStatus.Unknown));
    }

    /// <summary>The monitor verifies once per max age and shares the result; after it expires it verifies again.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TheMonitorCachesTheResultUntilItExpiresAsync()
    {
        var store = new CountingAudit { Status = new AdminAuditChainStatus(true, 3, null) };
        var clock = new ManualClock();
        var monitor = new AdminAuditChainMonitor(store, NullLogger<AdminAuditChainMonitor>.Instance, clock);

        await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => monitor.GetStatusAsync().AsTask())).ConfigureAwait(false);
        Assert.That((await monitor.GetStatusAsync().ConfigureAwait(false)).CheckedCount, Is.EqualTo(3));
        Assert.That(store.Calls, Is.EqualTo(1));

        clock.Advance(AdminAuditChainMonitor.DefaultMaxAge - TimeSpan.FromSeconds(1));
        await monitor.GetStatusAsync().ConfigureAwait(false);
        Assert.That(store.Calls, Is.EqualTo(1));

        // Negative control: after the max age (or an explicit invalidation) the chain is verified again.
        clock.Advance(TimeSpan.FromSeconds(2));
        await monitor.GetStatusAsync().ConfigureAwait(false);
        Assert.That(store.Calls, Is.EqualTo(2));
        monitor.Invalidate();
        await monitor.GetStatusAsync().ConfigureAwait(false);
        Assert.That(store.Calls, Is.EqualTo(3));
    }

    /// <summary>
    /// A broken chain is logged at Error, a failed verification is logged at Warning and reported as unknown; a valid
    /// chain (negative control) logs nothing at Warning or above.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TheMonitorLogsABrokenChainAtErrorAsync()
    {
        var brokenId = Guid.NewGuid();
        var logger = new ListLogger();
        var store = new CountingAudit { Status = new AdminAuditChainStatus(true, 2, null) };
        var monitor = new AdminAuditChainMonitor(store, logger, new ManualClock()) { MaxAge = TimeSpan.Zero };

        await monitor.GetStatusAsync().ConfigureAwait(false);
        Assert.That(logger.Entries.Where(e => e.Level >= LogLevel.Warning), Is.Empty);

        store.Status = new AdminAuditChainStatus(false, 4, brokenId);
        var broken = await monitor.GetStatusAsync().ConfigureAwait(false);
        Assert.That(broken.IsBroken, Is.True);
        var error = logger.Entries.Single(e => e.Level >= LogLevel.Warning);
        Assert.That(error.Level, Is.EqualTo(LogLevel.Error));
        Assert.That(error.Message, Does.Contain(brokenId.ToString()));

        logger.Entries.Clear();
        store.Failure = new InvalidOperationException("database down");
        var unknown = await monitor.GetStatusAsync().ConfigureAwait(false);
        Assert.That(unknown, Is.EqualTo(AdminAuditChainStatus.Unknown));
        Assert.That(logger.Entries.Single().Level, Is.EqualTo(LogLevel.Warning));
    }

    /// <summary>
    /// The dashboard shows a broken chain as a red warning, an unverifiable one as "not verified" (not as valid, and
    /// not as broken), and nothing for a valid chain.
    /// </summary>
    /// <param name="state">The chain state the store reports.</param>
    [TestCase("valid")]
    [TestCase("broken")]
    [TestCase("unknown")]
    public void TheDashboardShowsBrokenAndUnknownDistinctly(string state)
    {
        var brokenId = Guid.NewGuid();
        var store = new CountingAudit
        {
            Status = state switch
            {
                "valid" => new AdminAuditChainStatus(true, 5, null),
                "broken" => new AdminAuditChainStatus(false, 1, brokenId),
                _ => AdminAuditChainStatus.Unknown,
            },
        };
        using var context = CreateDashboardContext(store);

        var page = context.Render<Index>();

        // LoadStatisticsAsync and CheckAuditChainAsync run concurrently via Task.WhenAll on the dashboard, so
        // statistics can finish before VerifyChainAsync's delay. Wait for the expected notice when one is shown.
        // WaitForState, not WaitForAssertion: NUnit records a failed Assert.That even when bUnit catches it to retry.
        page.WaitForState(
            () => state switch
            {
                "broken" => page.FindAll("#dashboard-audit-chain-broken-notice").Count == 1,
                "unknown" => page.FindAll("#dashboard-audit-chain-unknown-notice").Count == 1,
                _ => store.Calls > 0
                    && page.FindAll(".statistic-value").Select(v => v.TextContent.Trim()).ToList() is { Count: > 0 } values
                    && !values.Contains("…"),
            },
            TimeSpan.FromSeconds(10));
        Assert.That(page.FindAll("#dashboard-audit-chain-broken-notice"), Has.Count.EqualTo(state == "broken" ? 1 : 0));
        Assert.That(page.FindAll("#dashboard-audit-chain-unknown-notice"), Has.Count.EqualTo(state == "unknown" ? 1 : 0));
        if (state == "broken")
        {
            Assert.That(page.Find("#dashboard-audit-chain-broken-notice").TextContent, Does.Contain(brokenId.ToString()));
        }
    }

    /// <summary>Rendering the dashboard again reuses the cached result instead of verifying the whole chain again.</summary>
    [Test]
    public void RenderingTheDashboardAgainDoesNotVerifyAgain()
    {
        var store = new CountingAudit { Status = new AdminAuditChainStatus(true, 5, null) };
        using var context = CreateDashboardContext(store);

        context.Render<Index>();
        context.Render<Index>();
        context.Render<Index>();

        Assert.That(store.Calls, Is.EqualTo(1));
    }

    private static void AssertSequenceIndex(Microsoft.EntityFrameworkCore.Metadata.IReadOnlyModel model, bool unique)
    {
        var entity = model.FindEntityType("HNMO.Persistence.AdminAuth.AdminAuditEntry")!;
        var index = entity.GetIndexes().Single(i => i.Properties.Select(p => p.Name).SequenceEqual(new[] { "ChainSequence" }));
        Assert.That(index.IsUnique, Is.EqualTo(unique));
        Assert.That(index.FindAnnotation("Relational:Filter")?.Value, Is.EqualTo(unique ? "\"ChainSequence\" > 0" : null));
    }

    private static void SealLegacy(AdminAuditEntry entry, long headSequence, string headHash)
    {
        entry.ChainSequence = headSequence + 1;
        entry.PrevHash = headHash;
        entry.EntryHash = AdminAuditHashChain.ComputeLegacyHash(entry, headHash);
    }

    private static AdminAuditEntry Entry(Guid id, DateTime started, string principalId = "owner", string principalName = "owner", string arguments = "{}", string result = "{}") => new()
    {
        Id = id,
        StartedAt = started,
        CompletedAt = started,
        PrincipalId = principalId,
        PrincipalName = principalName,
        Frontend = "panel",
        Operation = "gift_box_send",
        ArgumentsJson = arguments,
        ResultJson = result,
        Outcome = "Succeeded",
    };

    private static BunitContext CreateDashboardContext(IAdminAuditRepository audit)
    {
        var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.AddAuthorization().SetAuthorized("user");
        context.ComponentFactories.AddStub<HNMO.Web.AdminPanel.Components.Dashboard.HostOverviewPanel>();

        var serverProvider = TestServers.CreateProvider(TestServers.Create(ServerType.GameServer, ServerState.Started, 10));
        var playerContext = new Mock<IPlayerContext>();
        playerContext.Setup(c => c.GetAccountStatisticsAsync(It.IsAny<DateTime>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AccountStatistics(1, 1, 1, 1));
        var guildContext = new Mock<IGuildServerContext>();
        guildContext.Setup(c => c.GetGuildStatisticsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new GuildStatistics(1, 1));
        var configurations = new Mock<IDataSource<GameConfiguration>>();
        configurations.Setup(c => c.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(new GameConfiguration());
        var contextProvider = new Mock<IMigratableDatabaseContextProvider>();
        contextProvider.Setup(p => p.CreateNewGuildContext()).Returns(guildContext.Object);
        contextProvider.Setup(p => p.CreateNewPlayerContext(It.IsAny<GameConfiguration>())).Returns(playerContext.Object);
        contextProvider.Setup(p => p.CanConnectToDatabaseAsync(It.IsAny<CancellationToken>())).ReturnsAsync(true);

        context.Services.AddSingleton(audit);
        context.Services.AddSingleton(serverProvider);
        context.Services.AddSingleton(new OnlinePlayerHistory(serverProvider, NullLogger<OnlinePlayerHistory>.Instance));
        context.Services.AddSingleton(configurations.Object);
        context.Services.AddSingleton(Mock.Of<ILoginServer>());
        context.Services.AddSingleton<IAdminReadModel, TestReadModel>();
        context.Services.AddAdminReadOperations();
        context.Services.AddSingleton(contextProvider.Object);
        context.Services.AddSingleton<IPersistenceContextProvider>(contextProvider.Object);
        context.Services.AddSingleton(new DataUpdateService(contextProvider.Object, new PlugInManager(null, NullLoggerFactory.Instance, null, null)));
        context.Services.AddSingleton(new CastleSiegeManagementService(serverProvider));
        context.Services.AddSingleton<NavigationHistory>();
        context.Services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
        return context;
    }

    private sealed class CountingAudit : IAdminAuditRepository
    {
        private int _calls;

        public AdminAuditChainStatus Status { get; set; } = AdminAuditChainStatus.Unknown;

        public Exception? Failure { get; set; }

        public int Calls => Volatile.Read(ref this._calls);

        public ValueTask AddAsync(AdminAuditEntry entry, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        public ValueTask CompleteAsync(Guid id, string outcome, string resultJson, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        public ValueTask<AdminAuditEntry?> GetAsync(Guid id, CancellationToken cancellationToken = default) => ValueTask.FromResult<AdminAuditEntry?>(null);

        public ValueTask<(IReadOnlyList<AdminAuditEntry> Items, int Total)> ReadAsync(int offset, int limit, CancellationToken cancellationToken = default)
            => ValueTask.FromResult<(IReadOnlyList<AdminAuditEntry>, int)>(([], 0));

        public async ValueTask<AdminAuditChainStatus> VerifyChainAsync(CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref this._calls);
            await Task.Delay(20, cancellationToken).ConfigureAwait(false);
            return this.Failure is { } failure ? throw failure : this.Status;
        }
    }

    private sealed class ManualClock : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 12, 12, 0, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => this._now;

        public void Advance(TimeSpan by) => this._now += by;
    }

    private sealed class ListLogger : ILogger<AdminAuditChainMonitor>
    {
        public List<(LogLevel Level, string Message)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            lock (this.Entries)
            {
                this.Entries.Add((logLevel, formatter(state, exception)));
            }
        }
    }
}
