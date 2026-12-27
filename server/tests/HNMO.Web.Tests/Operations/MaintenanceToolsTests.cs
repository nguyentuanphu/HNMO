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
using HNMO.GameLogic.PlugIns.DuplicateItems;
using HNMO.GameLogic.PlugIns.Moderation;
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
    private static readonly Guid Serial = new("5e000000-0000-7000-8000-000000000001");
    private static readonly Guid VaultCopy = new("01000000-0000-7000-8000-000000000001");
    private static readonly Guid BagCopy = new("02000000-0000-7000-8000-000000000001");
    private static readonly Guid BobsCopy = new("00000000-0000-7000-8000-000000000001");
    private readonly List<Guid> _held = [];
    private string _stateFile = string.Empty;
    private DateTimeOffset _now = new(2026, 11, 16, 12, 0, 0, TimeSpan.Zero);

    /// <summary>Sets up seeded accounts, duplicate items, experience anomalies, and audited operations.</summary>
    /// <returns>The task.</returns>
    [SetUp]
    public async Task SetUpAsync()
    {
        this._held.Clear();
        this._stateFile = Path.Combine(TestContext.CurrentContext.WorkDirectory, $"duplicates-{Guid.NewGuid():N}.json");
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

        var item1 = new HNMO.Persistence.BasicModel.Item { Id = VaultCopy, Serial = Serial, Definition = swordDef, ItemSlot = 1, Level = 9, Durability = 1 };
        activeOld.Vault.Items.Add(item1);

        var aliceChar = playerCtx.CreateNew<Character>();
        aliceChar.Name = "AliceBM";
        aliceChar.Attributes.Add(playerCtx.CreateNew<StatAttribute>(levelAttr, 10f));
        aliceChar.Experience = 100; // below level 10 floor (10 * 18 * 9 * 9 = 14,580)
        aliceChar.Inventory = playerCtx.CreateNew<ItemStorage>();
        var item2 = new HNMO.Persistence.BasicModel.Item { Id = BagCopy, Serial = Serial, Definition = swordDef, ItemSlot = 12, Level = 9, Durability = 1 };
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
        this._ops = new MaintenanceToolsOperations(this._provider, source.Object, executor, new FixedTimeProvider(this._now), itemSerials: new Serials(this._provider, this._config, this._held));
    }

    /// <summary>Verifies inactive empty account preview, audited purge, and retention of populated/recent accounts.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task InactiveAccountsPreviewAndPurgeWritesAuditAsync()
    {
        var preview = await this._ops.PreviewInactiveAccountsAsync(90, emptyOnly: true, default).ConfigureAwait(false);
        Assert.That(preview.Select(p => p.LoginName), Is.EqualTo(new[] { "emptyold" }));

        var deleted = await this._ops.PurgeInactiveAccountsAsync(90, emptyOnly: true, preview.Select(p => p.LoginName).ToList(), default).ConfigureAwait(false);
        Assert.That(deleted, Is.EqualTo(1));
        var (purgeAudit, _) = await this._audit.ReadAsync(0, 50).ConfigureAwait(false);
        Assert.That(purgeAudit.Any(e => e.Operation == "maintenance_purge_inactive_accounts"), Is.True);

        var remaining = await this._ops.PreviewInactiveAccountsAsync(90, emptyOnly: false, default).ConfigureAwait(false);
        Assert.That(remaining, Is.Empty, "An account with a character is never listed.");
    }

    /// <summary>All marked copies are removed; the oldest stays and isn't frozen any more. A new copy is a new case.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AllMarkedCopiesAreRemovedAsync()
    {
        this.Scan();
        var preview = await this._ops.PreviewDuplicateItemsAsync(this._stateFile, default).ConfigureAwait(false);
        Assert.That(preview.Select(i => (i.ItemId, i.IsSuspicious, i.IsRemovable)), Is.EqualTo(new[] { (VaultCopy, false, true), (BagCopy, true, true) }));

        Assert.That((await this._ops.RemoveDuplicateItemsAsync([BagCopy], this._stateFile, default).ConfigureAwait(false)).Removed, Is.EqualTo(1));
        Assert.That(await this._ops.PreviewDuplicateItemsAsync(this._stateFile, default).ConfigureAwait(false), Is.Empty);
        var (audit, _) = await this._audit.ReadAsync(0, 50).ConfigureAwait(false);
        Assert.That(audit.Any(e => e.Operation == "maintenance_remove_duplicate_items"), Is.True);
        Assert.That(this.ReadCases(DuplicateItemsEngine.FrozenSerials), Is.Empty);
        Assert.That(this.ReadCases(DuplicateItemsEngine.AllowedSerials), Is.Empty);

        this._held.Add(Guid.NewGuid());
        this._held.Add(Guid.NewGuid());
        this.Scan();
        Assert.That(this.ReadCases(DuplicateItemsEngine.FrozenSerials), Is.EqualTo(new[] { Serial }));
    }

    /// <summary>The host may remove the older copy instead, but never the last one.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task HostChoosesButOneCopyStaysAsync()
    {
        Assert.That((await this._ops.RemoveDuplicateItemsAsync([VaultCopy, BagCopy], this._stateFile, default).ConfigureAwait(false)).Removed, Is.Zero);
        Assert.That(await this._ops.PreviewDuplicateItemsAsync(this._stateFile, default).ConfigureAwait(false), Has.Count.EqualTo(2));
        Assert.That((await this._ops.RemoveDuplicateItemsAsync([Guid.NewGuid()], this._stateFile, default).ConfigureAwait(false)).Removed, Is.Zero);

        Assert.That((await this._ops.RemoveDuplicateItemsAsync([VaultCopy], this._stateFile, default).ConfigureAwait(false)).Removed, Is.EqualTo(1));
        using var context = this._provider.CreateNewPlayerContext(this._config);
        var account = (await context.GetAccountByLoginNameAsync("alice").ConfigureAwait(false))!;
        Assert.That(account.Vault!.Items, Is.Empty);
        Assert.That(account.Characters.Single().Inventory!.Items, Has.Count.EqualTo(1));
    }

    /// <summary>
    /// An item in the market, on a vault page or on the ground may belong to nobody, so it isn't a copy which stays.
    /// </summary>
    /// <param name="loose">Whether the third copy is in no storage.</param>
    /// <returns>The task.</returns>
    [Test]
    public async Task OnlyTheCopyOfAPlayerCanStayAsync([Values] bool loose)
    {
        this._held.Add(Guid.NewGuid());
        var ops = this.CreateOperations(null, new Serials(this._provider, this._config, this._held, loose));
        var preview = await ops.PreviewDuplicateItemsAsync(this._stateFile, default).ConfigureAwait(false);
        Assert.That(preview.Select(i => (i.IsSuspicious, i.IsRemovable, i.CanStay)), Is.EqualTo(new[] { (false, true, true), (true, true, true), (false, false, false) }));
        Assert.That(preview[2].Place, Is.EqualTo(loose ? "loose" : "held"));
        Assert.That((await ops.RemoveDuplicateItemsAsync([VaultCopy, BagCopy], this._stateFile, default).ConfigureAwait(false)).Removed, Is.Zero);
    }

    /// <summary>The copy of a banned player goes, even if it is the oldest.</summary>
    /// <param name="whileOnline">Whether the player was banned while playing; then only the list of bans has it.</param>
    /// <returns>The task.</returns>
    [Test]
    public async Task CopyOfABannedPlayerIsNotTheOneWhichStaysAsync([Values] bool whileOnline)
    {
        await this.GiveBobACopyAsync(whileOnline ? AccountState.Normal : AccountState.Banned).ConfigureAwait(false);
        var ban = whileOnline
            ? BanManagerService.SharedDefault.Issue(BanTargetKind.AccountBan, "bob", "Duping", "Nhân bản đồ", "host", DateTime.UtcNow, null)
            : null;
        using var lift = new Undo(() => _ = ban is null ? null : BanManagerService.SharedDefault.Lift(ban.Id, "host", "Test ends", DateTime.UtcNow));
        var preview = await this._ops.PreviewDuplicateItemsAsync(this._stateFile, default).ConfigureAwait(false);
        Assert.That(preview.Select(i => (i.AccountLogin, i.IsSuspicious, i.IsRemovable)), Is.EqualTo(new[] { ("alice", false, false), ("bob", true, true) }));
        Assert.That((await this._ops.RemoveDuplicateItemsAsync([BagCopy], this._stateFile, default).ConfigureAwait(false)).Removed, Is.Zero);
        Assert.That((await this._ops.RemoveDuplicateItemsAsync([BobsCopy], this._stateFile, default).ConfigureAwait(false)).Removed, Is.EqualTo(1));
    }

    /// <summary>An error with one account is reported; the rest is still done and every other account released.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ErrorAfterARemovalIsReportedAsync()
    {
        this.Scan();
        await this.GiveBobACopyAsync(AccountState.Normal).ConfigureAwait(false);
        var released = new List<string>();
        var login = OnlineAs("carol");
        login.Setup(l => l.TryReserveAccountAsync(It.IsAny<string>(), It.IsAny<int>())).ReturnsAsync(true);
        login.Setup(l => l.ReleaseAccountReservationAsync(It.IsAny<string>(), It.IsAny<int>())).Returns((string name, int _) =>
        {
            released.Add(name);
            return name == "alice" ? throw new TimeoutException() : ValueTask.CompletedTask;
        });
        var ops = this.CreateOperations(login.Object, new Serials(this._provider, this._config, this._held));
        var result = await ops.RemoveDuplicateItemsAsync([BagCopy], this._stateFile, default).ConfigureAwait(false);
        Assert.That(result.Removed, Is.EqualTo(1));
        Assert.That(result.Errors.Single(), Is.TypeOf<TimeoutException>());
        Assert.That(released, Is.EquivalentTo(new[] { "alice", "bob" }));
        Assert.That(this.ReadCases(DuplicateItemsEngine.FrozenSerials), Is.Empty);
    }

    /// <summary>Two hosts who remove one copy each at the same time leave one.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TwoRemovalsAtOnceLeaveOneCopyAsync()
    {
        var results = await Task.WhenAll(new[] { VaultCopy, BagCopy }.Select(id => Task.Run(() => this._ops.RemoveDuplicateItemsAsync([id], this._stateFile, default).AsTask()))).ConfigureAwait(false);
        Assert.That(results.Sum(r => r.Removed), Is.EqualTo(1));
    }

    /// <summary>A long list doesn't exceed what the audit log takes.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task LongListIsAcceptedAsync()
    {
        var ids = Enumerable.Range(0, 5000).Select(_ => Guid.NewGuid()).Append(BagCopy).ToList();
        Assert.That((await this._ops.RemoveDuplicateItemsAsync(ids, this._stateFile, default).ConfigureAwait(false)).Removed, Is.EqualTo(1));
    }

    /// <summary>The items of a bot stay, and don't count as the copy which stays.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ItemsOfABotStayAsync()
    {
        using (var context = this._provider.CreateNewPlayerContext(this._config))
        {
            (await context.GetAccountByLoginNameAsync("alice").ConfigureAwait(false))!.IsBot = true;
            await context.SaveChangesAsync().ConfigureAwait(false);
        }

        var preview = await this._ops.PreviewDuplicateItemsAsync(this._stateFile, default).ConfigureAwait(false);
        Assert.That(preview.Select(i => i.IsSuspicious || i.IsRemovable || i.CanStay), Is.EqualTo(new[] { false, false }));
        Assert.That((await this._ops.RemoveDuplicateItemsAsync([BagCopy], this._stateFile, default).ConfigureAwait(false)).Removed, Is.Zero);
    }

    /// <summary>When the player with the copy which stays is online, that copy may be gone already, so nothing is removed.</summary>
    /// <param name="online">The player who is online.</param>
    /// <param name="expected">The number of removed copies.</param>
    /// <returns>The task.</returns>
    [TestCase("bob", 0)]
    [TestCase("carol", 1)]
    public async Task NothingIsRemovedWhileTheOwnerOfTheOtherCopyPlaysAsync(string online, int expected)
    {
        await this.GiveBobACopyAsync(AccountState.Normal).ConfigureAwait(false);
        var released = new List<string>();
        var login = OnlineAs(online);
        login.Setup(l => l.TryReserveAccountAsync(It.IsAny<string>(), It.IsAny<int>())).ReturnsAsync(true);
        login.Setup(l => l.ReleaseAccountReservationAsync(It.IsAny<string>(), It.IsAny<int>())).Callback((string name, int _) => released.Add(name));
        var ops = this.CreateOperations(login.Object, new Serials(this._provider, this._config, this._held));
        Assert.That((await ops.RemoveDuplicateItemsAsync([BagCopy], this._stateFile, default).ConfigureAwait(false)).Removed, Is.EqualTo(expected));
        Assert.That(released, Is.EquivalentTo(expected == 0 ? new[] { "alice" } : ["alice", "bob"]));
    }

    /// <summary>A copy which the host allowed after the preview stays.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task CopyAllowedAfterThePreviewStaysAsync()
    {
        this.Scan();
        DuplicateItemsStore.Open(this._stateFile).Mutate(data => (true, DuplicateItemsEngine.Resolve(data, Serial, "host", "fine", DateTime.UtcNow)));
        Assert.That((await this._ops.RemoveDuplicateItemsAsync([BagCopy], this._stateFile, default).ConfigureAwait(false)).Removed, Is.Zero);
    }

    /// <summary>Copies which the host allowed aren't listed.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AllowedCopiesAreNotListedAsync()
    {
        this.Scan();
        DuplicateItemsStore.Open(this._stateFile).Mutate(data => (true, DuplicateItemsEngine.Resolve(data, Serial, "host", "fine", DateTime.UtcNow)));
        Assert.That(await this._ops.PreviewDuplicateItemsAsync(this._stateFile, default).ConfigureAwait(false), Is.Empty);
    }

    /// <summary>The items of a player who is online stay.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ItemsOfAnOnlinePlayerStayAsync()
    {
        var ops = this.CreateOperations(OnlineAs("alice").Object, new Serials(this._provider, this._config, this._held));
        Assert.That((await ops.RemoveDuplicateItemsAsync([BagCopy], this._stateFile, default).ConfigureAwait(false)).Removed, Is.Zero);
        Assert.That(await ops.PreviewDuplicateItemsAsync(this._stateFile, default).ConfigureAwait(false), Has.Count.EqualTo(2));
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

        Assert.That(await this._ops.FixExperienceIssuesAsync([Guid.NewGuid()], default).ConfigureAwait(false), Is.Zero, "a character which wasn't previewed");
        var fixedCount = await this._ops.FixExperienceIssuesAsync([preview[0].CharacterId], default).ConfigureAwait(false);
        Assert.That(fixedCount, Is.EqualTo(1));
        var (expAudit, _) = await this._audit.ReadAsync(0, 50).ConfigureAwait(false);
        Assert.That(expAudit.Any(e => e.Operation == "maintenance_fix_experience"), Is.True);

        var after = await this._ops.PreviewExperienceIssuesAsync(default).ConfigureAwait(false);
        Assert.That(after, Is.Empty);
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

    private static Mock<ILoginServer> OnlineAs(string name)
    {
        var login = new Mock<ILoginServer>();
        login.Setup(l => l.GetSnapshotAsync()).ReturnsAsync(new Dictionary<string, byte> { [name] = 0 });
        return login;
    }

    private MaintenanceToolsOperations CreateOperations(ILoginServer? loginServer, IItemSerialDatabase serials)
    {
        var source = new Mock<IDataSource<GameConfiguration>>();
        source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(this._config);
        return new MaintenanceToolsOperations(this._provider, source.Object, AdminOperationTestServices.CreateExecutor(), TimeProvider.System, null, loginServer, serials);
    }

    /// <summary>Moves the copy from Alice's vault to another player.</summary>
    private async Task GiveBobACopyAsync(AccountState state)
    {
        using var context = this._provider.CreateNewPlayerContext(this._config);
        (await context.GetAccountByLoginNameAsync("alice").ConfigureAwait(false))!.Vault!.Items.Clear();
        var bob = context.CreateNew<Account>();
        bob.LoginName = "bob";
        bob.State = state;
        bob.Vault = context.CreateNew<ItemStorage>();
        bob.Vault.Items.Add(new HNMO.Persistence.BasicModel.Item { Id = BobsCopy, Serial = Serial, ItemSlot = 1 });
        await context.SaveChangesAsync().ConfigureAwait(false);
    }

    private void Scan() => DuplicateItemsStore.Open(this._stateFile).Mutate(data =>
        (true, DuplicateItemsEngine.Record(data, new Serials(this._provider, this._config, this._held).FindDuplicates(), DateTime.UtcNow)));

    private TResult ReadCases<TResult>(Func<DuplicateItemsData, TResult> read) => DuplicateItemsStore.Open(this._stateFile).Read(read);

    /// <summary>Searches the accounts in memory as the database does.</summary>
    private sealed class Serials(InMemoryPersistenceContextProvider provider, GameConfiguration configuration, List<Guid> held, bool looseItems = false) : IItemSerialDatabase
    {
        public int AssignMissing() => 0;

        public IReadOnlyList<DuplicateItemRow> FindDuplicates()
        {
            using var context = provider.CreateNewPlayerContext(configuration);
            var rows = new[] { "alice", "bob" }
                .Select(name => context.GetAccountByLoginNameAsync(name).AsTask().GetAwaiter().GetResult())
                .OfType<Account>()
                .SelectMany(account => account.Vault!.Items.Select(i => Row(i, "vault", account, null))
                    .Concat(account.Characters.SelectMany(c => c.Inventory!.Items.Select(i => Row(i, "inventory", account, c.Name)))))
                .Concat(held.Select(id => new DuplicateItemRow(Serial, id, looseItems ? null : Guid.NewGuid(), "held", null, null, "Blade", 9)))
                .OrderBy(row => row.ItemId)
                .ToList();
            return rows.Count > 1 ? rows : [];

            static DuplicateItemRow Row(Item item, string place, Account account, string? character)
                => new(item.Serial!.Value, ((HNMO.Persistence.IIdentifiable)item).Id, null, place, character, account.LoginName, "Blade", item.Level);
        }
    }

    private sealed class Undo(Action action) : IDisposable
    {
        public void Dispose() => action();
    }

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }
}
