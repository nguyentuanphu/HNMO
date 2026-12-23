// <copyright file="MaintenanceToolsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Operations;

using System.Threading;
using Moq;
using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlugIns.DuplicateItems;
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

        Assert.That(await this._ops.RemoveDuplicateItemsAsync([BagCopy], this._stateFile, default).ConfigureAwait(false), Is.EqualTo(1));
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
        Assert.That(() => this._ops.RemoveDuplicateItemsAsync([VaultCopy, BagCopy], this._stateFile, default).AsTask(), Throws.TypeOf<AdminOperationException>());
        Assert.That(await this._ops.PreviewDuplicateItemsAsync(this._stateFile, default).ConfigureAwait(false), Has.Count.EqualTo(2));
        Assert.That(await this._ops.RemoveDuplicateItemsAsync([Guid.NewGuid()], this._stateFile, default).ConfigureAwait(false), Is.Zero);

        Assert.That(await this._ops.RemoveDuplicateItemsAsync([VaultCopy], this._stateFile, default).ConfigureAwait(false), Is.EqualTo(1));
        using var context = this._provider.CreateNewPlayerContext(this._config);
        var account = (await context.GetAccountByLoginNameAsync("alice").ConfigureAwait(false))!;
        Assert.That(account.Vault!.Items, Is.Empty);
        Assert.That(account.Characters.Single().Inventory!.Items, Has.Count.EqualTo(1));
    }

    /// <summary>A copy in the market or the escrow stays, so both other ones are marked.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task HeldCopyStaysAsync()
    {
        this._held.Add(Guid.NewGuid());
        var preview = await this._ops.PreviewDuplicateItemsAsync(this._stateFile, default).ConfigureAwait(false);
        Assert.That(preview.Where(i => i.IsSuspicious).Select(i => i.ItemId), Is.EquivalentTo(new[] { VaultCopy, BagCopy }));
        Assert.That(preview.Single(i => !i.IsSuspicious).IsRemovable, Is.False);
        Assert.That(await this._ops.RemoveDuplicateItemsAsync([VaultCopy, BagCopy], this._stateFile, default).ConfigureAwait(false), Is.EqualTo(2));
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
        var source = new Mock<IDataSource<GameConfiguration>>();
        source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(this._config);
        var login = new Mock<HNMO.Interfaces.ILoginServer>();
        login.Setup(l => l.GetSnapshotAsync()).ReturnsAsync(new Dictionary<string, byte> { ["alice"] = 0 });
        var ops = new MaintenanceToolsOperations(this._provider, source.Object, AdminOperationTestServices.CreateExecutor(), TimeProvider.System, null, login.Object, new Serials(this._provider, this._config, this._held));
        Assert.That(await ops.RemoveDuplicateItemsAsync([BagCopy], this._stateFile, default).ConfigureAwait(false), Is.Zero);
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

        var fixedCount = await this._ops.FixExperienceIssuesAsync(default).ConfigureAwait(false);
        Assert.That(fixedCount, Is.EqualTo(1));
        var (expAudit, _) = await this._audit.ReadAsync(0, 50).ConfigureAwait(false);
        Assert.That(expAudit.Any(e => e.Operation == "maintenance_fix_experience"), Is.True);

        var after = await this._ops.PreviewExperienceIssuesAsync(default).ConfigureAwait(false);
        Assert.That(after, Is.Empty);
    }

    private void Scan() => DuplicateItemsStore.Open(this._stateFile).Mutate(data =>
        (true, DuplicateItemsEngine.Record(data, new Serials(this._provider, this._config, this._held).FindDuplicates(), DateTime.UtcNow)));

    private TResult ReadCases<TResult>(Func<DuplicateItemsData, TResult> read) => DuplicateItemsStore.Open(this._stateFile).Read(read);

    /// <summary>Searches the accounts in memory as the database does.</summary>
    private sealed class Serials(InMemoryPersistenceContextProvider provider, GameConfiguration configuration, List<Guid> held) : IItemSerialDatabase
    {
        public int AssignMissing() => 0;

        public IReadOnlyList<DuplicateItemRow> FindDuplicates()
        {
            using var context = provider.CreateNewPlayerContext(configuration);
            var account = context.GetAccountByLoginNameAsync("alice").AsTask().GetAwaiter().GetResult()!;
            var rows = account.Vault!.Items.Select(i => Row(i, "vault", null))
                .Concat(account.Characters.SelectMany(c => c.Inventory!.Items.Select(i => Row(i, "inventory", c.Name))))
                .Concat(held.Select(id => new DuplicateItemRow(Serial, id, null, "held", null, null, "Blade", 9)))
                .OrderBy(row => row.ItemId)
                .ToList();
            return rows.Count > 1 ? rows : [];

            static DuplicateItemRow Row(Item item, string place, string? character)
                => new(item.Serial!.Value, ((HNMO.Persistence.IIdentifiable)item).Id, null, place, character, "alice", "Blade", item.Level);
        }
    }

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }
}
