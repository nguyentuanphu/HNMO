// <copyright file="MaintenanceToolsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Operations;

using System.IO;
using System.Threading;
using Moq;
using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlugIns;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.AdminAuth;
using HNMO.Persistence.InMemory;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.Tests.Mcp;
using Account = HNMO.DataModel.Entities.Account;
using Character = HNMO.DataModel.Entities.Character;
using ItemStorage = HNMO.DataModel.Entities.ItemStorage;
using StatAttribute = HNMO.AttributeSystem.StatAttribute;

/// <summary>
/// Unit tests for <see cref="MaintenanceToolsOperations"/> (ROADMAP 14.8).
/// </summary>
[TestFixture]
public sealed class MaintenanceToolsTests
{
    private InMemoryPersistenceContextProvider _provider = null!;
    private GameConfiguration _config = null!;
    private InMemoryAdminAuditRepository _audit = null!;
    private MaintenanceToolsOperations _ops = null!;
    private DateTimeOffset _now = new(2026, 11, 16, 12, 0, 0, TimeSpan.Zero);

    /// <summary>Sets up seeded accounts, duplicate items, experience anomalies, and audited operations.</summary>
    /// <returns>The task.</returns>
    [SetUp]
    public async Task SetUpAsync()
    {
        this._provider = new InMemoryPersistenceContextProvider();
        using var setup = this._provider.CreateNewContext();
        this._config = setup.CreateNew<GameConfiguration>();
        this._config.MaximumLevel = 400;
        var levelAttr = setup.CreateNew<AttributeDefinition>();
        levelAttr.Id = Stats.Level.Id;
        levelAttr.Designation = "Level";
        this._config.Attributes.Add(levelAttr);

        var swordDef = setup.CreateNew<ItemDefinition>();
        swordDef.Name = "Blade";
        swordDef.MaximumItemLevel = 15;
        this._config.Items.Add(swordDef);
        await setup.SaveChangesAsync().ConfigureAwait(false);

        using var playerCtx = this._provider.CreateNewPlayerContext(this._config);

        // 1. Old empty account -> candidate for purge
        var emptyOld = playerCtx.CreateNew<Account>();
        emptyOld.LoginName = "emptyold";
        emptyOld.RegistrationDate = this._now.UtcDateTime.AddDays(-120);
        emptyOld.State = AccountState.Normal;

        // 2. Old account with a character & items -> skipped by emptyOnly, checked for dupes & XP
        var activeOld = playerCtx.CreateNew<Account>();
        activeOld.LoginName = "alice";
        activeOld.RegistrationDate = this._now.UtcDateTime.AddDays(-150);
        activeOld.State = AccountState.Normal;
        activeOld.Vault = playerCtx.CreateNew<ItemStorage>();

        var dupGuid = Guid.NewGuid();
        var item1 = new HNMO.Persistence.BasicModel.Item { Id = dupGuid, Definition = swordDef, ItemSlot = 1, Level = 9, Durability = 1 };
        activeOld.Vault.Items.Add(item1);

        var aliceChar = playerCtx.CreateNew<Character>();
        aliceChar.Name = "AliceBM";
        aliceChar.Attributes.Add(playerCtx.CreateNew<StatAttribute>(levelAttr, 10f));
        aliceChar.Experience = 100; // below level 10 floor (10 * 18 * 9 * 9 = 14,580)
        aliceChar.Inventory = playerCtx.CreateNew<ItemStorage>();
        var item2 = new HNMO.Persistence.BasicModel.Item { Id = dupGuid, Definition = swordDef, ItemSlot = 12, Level = 9, Durability = 1 };
        aliceChar.Inventory.Items.Add(item2);
        activeOld.Characters.Add(aliceChar);

        // 3. Recent empty account -> not inactive yet
        var recent = playerCtx.CreateNew<Account>();
        recent.LoginName = "recentacc";
        recent.RegistrationDate = this._now.UtcDateTime.AddDays(-5);
        recent.State = AccountState.Normal;

        await playerCtx.SaveChangesAsync().ConfigureAwait(false);

        var source = new Mock<IDataSource<GameConfiguration>>();
        source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(this._config);
        this._audit = new InMemoryAdminAuditRepository();
        var executor = AdminOperationTestServices.CreateExecutor(audit: this._audit);
        this._ops = new MaintenanceToolsOperations(this._provider, source.Object, executor, new FixedTimeProvider(this._now)) { IsAvailable = true };
    }

    /// <summary>Verifies inactive empty account preview, audited purge, and retention of populated/recent accounts.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task InactiveAccountsPreviewAndPurgeWritesAuditAsync()
    {
        var preview = await this._ops.PreviewInactiveAccountsAsync(90, emptyOnly: true, default).ConfigureAwait(false);
        Assert.That(preview.Select(p => p.LoginName), Is.EqualTo(new[] { "emptyold" }));

        var deleted = await this._ops.PurgeInactiveAccountsAsync(90, emptyOnly: true, default).ConfigureAwait(false);
        Assert.That(deleted, Is.EqualTo(1));
        var (purgeAudit, _) = await this._audit.ReadAsync(0, 50).ConfigureAwait(false);
        Assert.That(purgeAudit.Any(e => e.Operation == "maintenance_purge_inactive_accounts"), Is.True);

        var remaining = await this._ops.PreviewInactiveAccountsAsync(90, emptyOnly: false, default).ConfigureAwait(false);
        Assert.That(remaining.Select(p => p.LoginName), Is.EqualTo(new[] { "alice" }));
    }

    /// <summary>Verifies duplicate GUID scan detects cross-storage copies and audited cleanup removes extras.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task DuplicateItemScanAndCleanupWritesAuditAsync()
    {
        var preview = await this._ops.PreviewDuplicateItemIdsAsync(default).ConfigureAwait(false);
        Assert.That(preview, Has.Count.EqualTo(2));

        var removed = await this._ops.RemoveDuplicateItemsAsync(default).ConfigureAwait(false);
        Assert.That(removed, Is.EqualTo(1));
        var (dupeAudit, _) = await this._audit.ReadAsync(0, 50).ConfigureAwait(false);
        Assert.That(dupeAudit.Any(e => e.Operation == "maintenance_remove_duplicate_items"), Is.True);

        var after = await this._ops.PreviewDuplicateItemIdsAsync(default).ConfigureAwait(false);
        Assert.That(after, Is.Empty);
    }

    /// <summary>Verifies character experience dry-run preview and audited clamp fix.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ExperienceFixerPreviewAndApplyWritesAuditAsync()
    {
        var preview = await this._ops.PreviewExperienceIssuesAsync(default).ConfigureAwait(false);
        Assert.That(preview, Has.Count.EqualTo(1));
        Assert.That(preview[0].CharacterName, Is.EqualTo("AliceBM"));
        Assert.That(preview[0].FixedExperience, Is.EqualTo(14580));

        var fixedCount = await this._ops.FixExperienceIssuesAsync(default).ConfigureAwait(false);
        Assert.That(fixedCount, Is.EqualTo(1));
        var (expAudit, _) = await this._audit.ReadAsync(0, 50).ConfigureAwait(false);
        Assert.That(expAudit.Any(e => e.Operation == "maintenance_fix_experience"), Is.True);

        var after = await this._ops.PreviewExperienceIssuesAsync(default).ConfigureAwait(false);
        Assert.That(after, Is.Empty);
    }

    /// <summary>The server refuses the tools too, not only the page, and changes nothing.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ServerRefusesTheSwitchedOffToolsAsync()
    {
        var source = new Mock<IDataSource<GameConfiguration>>();
        source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(this._config);
        var tools = new MaintenanceToolsOperations(this._provider, source.Object, AdminOperationTestServices.CreateExecutor(audit: this._audit), new FixedTimeProvider(this._now));

        Assert.That(async () => await tools.PreviewInactiveAccountsAsync(90, true, default).ConfigureAwait(false), Throws.TypeOf<AdminOperationException>());
        Assert.That(async () => await tools.PurgeInactiveAccountsAsync(90, true, default).ConfigureAwait(false), Throws.TypeOf<AdminOperationException>());
        Assert.That(async () => await tools.PreviewDuplicateItemIdsAsync(default).ConfigureAwait(false), Throws.TypeOf<AdminOperationException>());
        Assert.That(async () => await tools.RemoveDuplicateItemsAsync(default).ConfigureAwait(false), Throws.TypeOf<AdminOperationException>());
        Assert.That(async () => await tools.PreviewExperienceIssuesAsync(default).ConfigureAwait(false), Throws.TypeOf<AdminOperationException>());
        Assert.That(async () => await tools.FixExperienceIssuesAsync(default).ConfigureAwait(false), Throws.TypeOf<AdminOperationException>());

        // The working instance still finds everything.
        Assert.That(await this._ops.PreviewInactiveAccountsAsync(90, true, default).ConfigureAwait(false), Has.Count.EqualTo(1));
        Assert.That(await this._ops.PreviewDuplicateItemIdsAsync(default).ConfigureAwait(false), Has.Count.EqualTo(2));
        Assert.That(await this._ops.PreviewExperienceIssuesAsync(default).ConfigureAwait(false), Has.Count.EqualTo(1));
    }

    /// <summary>A note which the clean-up wrote earlier never deletes an account, also when it was banned later for another reason.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OldNoteOfTheCleanUpNeverDeletesAsync()
    {
        string[] logins = ["alice", "emptyold"];
        try
        {
            using (var context = this._provider.CreateNewPlayerContext(this._config))
            {
                foreach (var login in logins)
                {
                    (await context.GetAccountByLoginNameAsync(login).ConfigureAwait(false))!.State = AccountState.Banned;
                    AccountDeletionStore.Upsert(new AccountDeletionStore.DeletedAccountRecord
                    {
                        LoginName = login,
                        DeletedAtUtc = DateTime.UtcNow.AddDays(-31),
                        PurgeAfterUtc = DateTime.UtcNow.AddDays(-1),
                        DeletedBy = login == "alice" ? "maintenance" : "admin",
                        Reason = login == "alice" ? "Inactive account cleanup (>90 days)" : "Cheating",
                    });
                }

                await context.SaveChangesAsync().ConfigureAwait(false);
            }

            var source = new Mock<IDataSource<GameConfiguration>>();
            source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(this._config);
            var loginServer = new Mock<ILoginServer>();
            loginServer.Setup(l => l.GetSnapshotAsync()).ReturnsAsync(new Dictionary<string, byte>());
            var writer = new AccountWriteOperations(this._provider, source.Object, loginServer.Object, AdminOperationTestServices.CreateExecutor());

            Assert.That(async () => await writer.PermanentlyDeleteAccountAsync("alice", default).ConfigureAwait(false), Throws.TypeOf<AdminOperationException>());
            var result = await writer.PurgeExpiredDeletedAccountsAsync(default).ConfigureAwait(false);
            Assert.That(result["kept"]!.AsArray().Select(n => n!.ToString()), Is.EqualTo(new[] { "alice" }));

            using var check = this._provider.CreateNewPlayerContext(this._config);
            Assert.That(await check.GetAccountByLoginNameAsync("alice").ConfigureAwait(false), Is.Not.Null);
            Assert.That(await check.GetAccountByLoginNameAsync("emptyold").ConfigureAwait(false), Is.Null, "A deletion by the host still works.");

            await writer.SoftDeleteAccountsAsync(["alice"], "Cheating", "admin", default).ConfigureAwait(false);
            Assert.That(AccountDeletionStore.FindByLogin("alice")!.DeletedBy, Is.EqualTo("admin"), "The host's own deletion replaces the old note.");
        }
        finally
        {
            foreach (var login in logins)
            {
                AccountDeletionStore.Remove(login);
            }
        }
    }

    /// <summary>Also with one database for everything, open business stops the deletion, one by one and for all expired ones.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OpenBusinessStopsTheDeletionInOneDatabaseAsync()
    {
        const string login = "emptyold";
        var path = HnmoStateStore.ResolveRealmStateFilePath(HnmoStateStore.StateFileName, HnmoSeasonInstance.Classic)!;
        Assume.That(File.Exists(path), Is.False);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        try
        {
            using (var context = this._provider.CreateNewPlayerContext(this._config))
            {
                (await context.GetAccountByLoginNameAsync(login).ConfigureAwait(false))!.State = AccountState.Banned;
                await context.SaveChangesAsync().ConfigureAwait(false);
            }

            AccountDeletionStore.Upsert(new AccountDeletionStore.DeletedAccountRecord { LoginName = login, DeletedAtUtc = DateTime.UtcNow.AddDays(-31), PurgeAfterUtc = DateTime.UtcNow.AddDays(-1), DeletedBy = "admin", Reason = "Cheating" });
            await File.WriteAllTextAsync(path, """{"sections":{"escrow":{"TradeCreditAccounts":{"EmptyOld":{"GeneralUnits":5}}}}}""").ConfigureAwait(false);
            var source = new Mock<IDataSource<GameConfiguration>>();
            source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(this._config);
            var loginServer = new Mock<ILoginServer>();
            loginServer.Setup(l => l.GetSnapshotAsync()).ReturnsAsync(new Dictionary<string, byte>());
            var writer = new AccountWriteOperations(this._provider, source.Object, loginServer.Object, AdminOperationTestServices.CreateExecutor());

            Assert.That(async () => await writer.PermanentlyDeleteAccountAsync(login, default).ConfigureAwait(false), Throws.TypeOf<AdminOperationException>().With.Message.Contains("trade credit"));
            var result = await writer.PurgeExpiredDeletedAccountsAsync(default).ConfigureAwait(false);
            Assert.That(result["purged"]!.AsArray(), Is.Empty);
            Assert.That(result["postponed"]!.AsArray().Single()!.ToString(), Does.Contain("trade credit"));

            File.Delete(path);
            await writer.PermanentlyDeleteAccountAsync(login, default).ConfigureAwait(false);
            using var check = this._provider.CreateNewPlayerContext(this._config);
            Assert.That(await check.GetAccountByLoginNameAsync(login).ConfigureAwait(false), Is.Null);
        }
        finally
        {
            File.Delete(path);
            AccountDeletionStore.Remove(login);
        }
    }

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }
}
