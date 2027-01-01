// <copyright file="MaintenanceToolsOtherSeasonTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Operations;

using System.Globalization;
using System.Threading;
using Moq;
using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlugIns.Moderation;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.Tests.Mcp;
using Account = HNMO.DataModel.Entities.Account;
using Character = HNMO.DataModel.Entities.Character;
using ItemStorage = HNMO.DataModel.Entities.ItemStorage;
using StatAttribute = HNMO.AttributeSystem.StatAttribute;

/// <summary>
/// The maintenance tools in the panel of a season with its own database: the accounts are shared with Season 6.3, the
/// characters and items are not.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class MaintenanceToolsOtherSeasonTests
{
    private const long ExperienceAboveSeasonLimit = 1_000_000_000;

    private static readonly DateTimeOffset Now = new(2026, 12, 23, 0, 0, 0, TimeSpan.Zero);

    private static readonly string[] Logins = ["empty", "HasChar", "haschar", "hasitem", "sixchar", "byhand", "alice", "oldnote", "bought", "topup", "welcome", "zen", "vip", "stored", "banned", "second", "bigvault", "card"];

    private ISeasonAccountContents? _previousContents;
    private InMemoryPersistenceContextProvider _shared = null!;
    private InMemoryPersistenceContextProvider _season = null!;
    private GameConfiguration _sharedConfiguration = null!;
    private GameConfiguration _seasonConfiguration = null!;
    private MaintenanceToolsOperations _operations = null!;

    /// <summary>Creates the two databases: Season 6.3 with level 400, the other season with level 350.</summary>
    /// <returns>The task.</returns>
    [SetUp]
    public async Task SetUpAsync()
    {
        this._previousContents = SeasonAccountContents.Current;
        SeasonAccountContents.Current = null;
        this._shared = new InMemoryPersistenceContextProvider();
        this._season = new InMemoryPersistenceContextProvider();
        this._sharedConfiguration = await CreateConfigurationAsync(this._shared, 400).ConfigureAwait(false);
        this._seasonConfiguration = await CreateConfigurationAsync(this._season, 350).ConfigureAwait(false);
        this._operations = this.CreateOperations(this._season, this._seasonConfiguration);
    }

    /// <summary>Restores the shared state.</summary>
    [TearDown]
    public void TearDown()
    {
        SeasonAccountContents.Current = this._previousContents;
        foreach (var login in Logins)
        {
            AccountDeletionStore.Remove(login);
            AccountLastLogin.Record(login, DateTime.UnixEpoch);
        }
    }

    /// <summary>The level limit of one season must never cut the experience of another season's characters.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ExperienceFixLeavesSeasonSixAloneAsync()
    {
        await AddAccountAsync(this._shared, this._sharedConfiguration, "alice", "AliceSix", 390, ExperienceAboveSeasonLimit).ConfigureAwait(false);
        await AddAccountAsync(this._season, this._seasonConfiguration, "alice", "AliceOther", 10, 100).ConfigureAwait(false);

        var preview = await this._operations.PreviewExperienceIssuesAsync(default).ConfigureAwait(false);
        Assert.That(preview.Select(p => p.CharacterName), Is.EqualTo(new[] { "AliceOther" }));
        Assert.That(await this._operations.FixExperienceIssuesAsync(await IdsAsync(this._operations).ConfigureAwait(false), default).ConfigureAwait(false), Is.EqualTo(1));

        Assert.Multiple(async () =>
        {
            Assert.That(await ReadExperienceAsync(this._shared, this._sharedConfiguration, "alice").ConfigureAwait(false), Is.EqualTo(ExperienceAboveSeasonLimit));
            Assert.That(await ReadExperienceAsync(this._season, this._seasonConfiguration, "alice").ConfigureAwait(false), Is.EqualTo(preview[0].FixedExperience));
        });
    }

    /// <summary>
    /// A player with characters or items in another season only is not an empty account, whichever panel is open.
    /// </summary>
    /// <param name="fromSeasonSix">Whether the clean-up runs in the panel of Season 6.3.</param>
    /// <returns>The task.</returns>
    [Test]
    public async Task AccountWithContentsInAnotherSeasonIsNotEmptyAsync([Values] bool fromSeasonSix)
    {
        foreach (var login in new[] { "empty", "HasChar", "hasitem" })
        {
            await AddAccountAsync(this._shared, this._sharedConfiguration, login).ConfigureAwait(false);
        }

        SeasonAccountContents.Current = new Contents(new(StringComparer.OrdinalIgnoreCase)
        {
            ["haschar"] = new SeasonAccountContent(2, 0),
            ["hasitem"] = new SeasonAccountContent(0, 3),
        });
        var operations = fromSeasonSix ? this.CreateOperations(this._shared, this._sharedConfiguration) : this._operations;

        var empty = await operations.PreviewInactiveAccountsAsync(90, emptyOnly: true, default).ConfigureAwait(false);
        Assert.That(empty.Select(a => a.LoginName), Is.EqualTo(new[] { "empty" }));
        var all = await operations.PreviewInactiveAccountsAsync(90, emptyOnly: false, default).ConfigureAwait(false);
        Assert.That(all.Select(a => (a.LoginName, a.VaultItemCount)), Is.EquivalentTo(new[] { ("empty", 0), ("hasitem", 3) }));

        Assert.That(await operations.PurgeInactiveAccountsAsync(90, emptyOnly: true, Logins, default).ConfigureAwait(false), Is.EqualTo(1));
        Assert.That(await this.ReadStateAsync("HasChar").ConfigureAwait(false), Is.EqualTo(AccountState.Normal));
        Assert.That(await this.ReadStateAsync("hasitem").ConfigureAwait(false), Is.EqualTo(AccountState.Normal));
        Assert.That(await this.ReadStateAsync("empty").ConfigureAwait(false), Is.EqualTo(AccountState.Banned));
    }

    /// <summary>When a season's database can't be read, nobody can tell which accounts are empty: nothing changes.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task UnreadableSeasonStopsTheCleanUpAsync()
    {
        await AddAccountAsync(this._shared, this._sharedConfiguration, "empty").ConfigureAwait(false);
        SeasonAccountContents.Current = new Contents(null);

        Assert.That(async () => await this._operations.PreviewInactiveAccountsAsync(90, emptyOnly: true, default).ConfigureAwait(false), Throws.TypeOf<AdminOperationException>());
        Assert.That(async () => await this._operations.PurgeInactiveAccountsAsync(90, emptyOnly: true, Logins, default).ConfigureAwait(false), Throws.TypeOf<AdminOperationException>());
        Assert.That(await this.ReadStateAsync("empty").ConfigureAwait(false), Is.EqualTo(AccountState.Normal));
    }

    /// <summary>The clean-up gives the hint to move Season 6.3's data only when a database refused the access in the old mode.</summary>
    /// <param name="isRefused">Whether the access was refused.</param>
    /// <param name="isSplit">Whether Season 6.3 has its own database.</param>
    [Test]
    public void RefusedAccessInTheOldModeTellsToMoveTheData([Values] bool isRefused, [Values] bool isSplit)
    {
        var culture = CultureInfo.CurrentUICulture;
        var mode = Environment.GetEnvironmentVariable(HnmoHostModeParser.EnvironmentVariableName);
        SeasonAccountContents.Current = new Contents(null, isRefused ? new RefusedException() : null);
        try
        {
            Environment.SetEnvironmentVariable(HnmoHostModeParser.EnvironmentVariableName, isSplit ? "shared" : null);
            foreach (var (language, hint, unchanged) in new[]
                     {
                         ("en", "move the data of Season 6.3 into its own database", "Nothing was changed"),
                         ("vi", "chuyển dữ liệu Season 6.3 sang cơ sở dữ liệu riêng", "Chưa thay đổi gì"),
                     })
            {
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
                var error = Assert.ThrowsAsync<AdminOperationException>(async () => await this._operations.PreviewInactiveAccountsAsync(90, emptyOnly: true, default).ConfigureAwait(false));
                Assert.That(error!.Message.Contains(hint, StringComparison.Ordinal), Is.EqualTo(isRefused && !isSplit), error.Message);
                Assert.That(error.Message, Does.Contain(unchanged));
            }
        }
        finally
        {
            CultureInfo.CurrentUICulture = culture;
            Environment.SetEnvironmentVariable(HnmoHostModeParser.EnvironmentVariableName, mode);
        }
    }

    /// <summary>A sign-in in any season counts: somebody who signed in lately is not inactive.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task LatestSignInCountsAsync()
    {
        await AddAccountAsync(this._shared, this._sharedConfiguration, "empty").ConfigureAwait(false);
        AccountLastLogin.Record("Empty", Now.UtcDateTime.AddDays(-89));
        Assert.That(await this._operations.PreviewInactiveAccountsAsync(90, emptyOnly: true, default).ConfigureAwait(false), Is.Empty);

        AccountLastLogin.Record("empty", Now.UtcDateTime.AddDays(-91));
        Assert.That(await this._operations.PreviewInactiveAccountsAsync(90, emptyOnly: true, default).ConfigureAwait(false), Has.Count.EqualTo(1));
    }

    /// <summary>Coins may have been bought, also those which wait for the next sign-in; the gift for new accounts doesn't count.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AccountWithCoinsIsNeverListedAsync()
    {
        foreach (var login in new[] { "bought", "topup", "welcome" })
        {
            await AddAccountAsync(this._shared, this._sharedConfiguration, login).ConfigureAwait(false);
        }

        using (var context = this._shared.CreateNewPlayerContext(this._sharedConfiguration))
        {
            (await context.GetAccountByLoginNameAsync("bought").ConfigureAwait(false))!.WCoinP = 1;
            foreach (var (login, reference) in new[] { ("topup", "topup-1"), ("welcome", "welcome-welcome") })
            {
                var grant = context.CreateNew<CashShopCoinGrant>();
                grant.AccountId = (await context.GetAccountByLoginNameAsync(login).ConfigureAwait(false))!.GetId();
                grant.Amount = 100;
                grant.Reference = reference;
                grant.CreatedAt = DateTime.UtcNow;
            }

            await context.SaveChangesAsync().ConfigureAwait(false);
        }

        var listed = await this._operations.PreviewInactiveAccountsAsync(90, emptyOnly: false, default).ConfigureAwait(false);
        Assert.That(listed.Select(a => a.LoginName), Is.EqualTo(new[] { "welcome" }));
    }

    /// <summary>Zen, VIP time and what a season's database names as valuable protect an account; so does a ban by the host.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AccountWithValuablesIsNeverListedAsync()
    {
        foreach (var login in new[] { "empty", "zen", "vip", "stored", "banned", "bigvault", "card" })
        {
            await AddAccountAsync(this._shared, this._sharedConfiguration, login).ConfigureAwait(false);
        }

        using (var context = this._shared.CreateNewPlayerContext(this._sharedConfiguration))
        {
            (await context.GetAccountByLoginNameAsync("zen").ConfigureAwait(false))!.Vault!.Money = 1;
            (await context.GetAccountByLoginNameAsync("banned").ConfigureAwait(false))!.State = AccountState.Banned;
            (await context.GetAccountByLoginNameAsync("bigvault").ConfigureAwait(false))!.IsVaultExtended = true;
            (await context.GetAccountByLoginNameAsync("card").ConfigureAwait(false))!.UnlockedCharacterClasses.Add(context.CreateNew<CharacterClass>());
            var grant = context.CreateNew<AccountAttributeGrant>();
            grant.ValidUntil = DateTime.UtcNow.AddDays(1);
            (await context.GetAccountByLoginNameAsync("vip").ConfigureAwait(false))!.AttributeGrants.Add(grant);
            await context.SaveChangesAsync().ConfigureAwait(false);
        }

        SeasonAccountContents.Current = new Contents(new(StringComparer.OrdinalIgnoreCase) { ["stored"] = new SeasonAccountContent(0, 0, true) });
        var listed = await this._operations.PreviewInactiveAccountsAsync(90, emptyOnly: false, default).ConfigureAwait(false);
        Assert.That(listed.Select(a => a.LoginName), Is.EqualTo(new[] { "empty" }));
    }

    /// <summary>Only accounts from the preview are marked, and nobody who is online or comes back meanwhile stays banned.</summary>
    /// <param name="cameBack">Whether the player signs in during the clean-up; otherwise he is online before.</param>
    /// <returns>The task.</returns>
    [Test]
    public async Task ReturningPlayerIsNotBannedAsync([Values] bool cameBack)
    {
        foreach (var login in new[] { "empty", "second", "alice" })
        {
            await AddAccountAsync(this._shared, this._sharedConfiguration, login).ConfigureAwait(false);
        }

        var asked = 0;
        var loginServer = new Mock<ILoginServer>();
        loginServer.Setup(l => l.GetSnapshotAsync()).ReturnsAsync(() =>
            !cameBack || ++asked > 2 ? new Dictionary<string, byte> { ["ALICE"] = 0 } : new Dictionary<string, byte>());
        loginServer.Setup(l => l.TryReserveAccountAsync(It.IsAny<string>(), It.IsAny<int>())).ReturnsAsync(true);
        var operations = this.CreateOperations(this._season, this._seasonConfiguration, loginServer.Object);

        Assert.That(await operations.PurgeInactiveAccountsAsync(90, emptyOnly: true, ["empty", "alice"], default).ConfigureAwait(false), Is.EqualTo(1));

        Assert.That(await this.ReadStateAsync("empty").ConfigureAwait(false), Is.EqualTo(AccountState.Banned));
        Assert.That(await this.ReadStateAsync("alice").ConfigureAwait(false), Is.EqualTo(AccountState.Normal));
        Assert.That(await this.ReadStateAsync("second").ConfigureAwait(false), Is.EqualTo(AccountState.Normal), "It wasn't in the preview.");
        Assert.That(AccountDeletionStore.FindByLogin("alice"), Is.Null);
        Assert.That(AccountDeletionStore.FindByLogin("empty"), Is.Not.Null);
    }

    /// <summary>When the clean-up fails half-way, the accounts which it banned already are free again.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task FailureHalfWayTakesEverythingBackAsync()
    {
        foreach (var login in new[] { "empty", "second" })
        {
            await AddAccountAsync(this._shared, this._sharedConfiguration, login).ConfigureAwait(false);
        }

        var asked = 0;
        var loginServer = new Mock<ILoginServer>();
        loginServer.Setup(l => l.GetSnapshotAsync()).ReturnsAsync(() =>
            ++asked > 1 ? throw new InvalidOperationException("The login server is away.") : new Dictionary<string, byte>());
        loginServer.Setup(l => l.TryReserveAccountAsync(It.IsAny<string>(), It.IsAny<int>())).ReturnsAsync(true);
        var operations = this.CreateOperations(this._season, this._seasonConfiguration, loginServer.Object);

        Assert.That(async () => await operations.PurgeInactiveAccountsAsync(90, emptyOnly: true, ["empty", "second"], default).ConfigureAwait(false), Throws.InvalidOperationException);

        foreach (var login in new[] { "empty", "second" })
        {
            Assert.That(await this.ReadStateAsync(login).ConfigureAwait(false), Is.EqualTo(AccountState.Normal));
            Assert.That(AccountDeletionStore.FindByLogin(login), Is.Null);
        }
    }

    /// <summary>No tool writes to an account which can't be held: its player is signing in, or another action uses it.</summary>
    /// <param name="reserved">Whether the account can be held.</param>
    /// <returns>The task.</returns>
    [Test]
    public async Task OnlyHeldAccountsAreChangedAsync([Values] bool reserved)
    {
        await AddAccountAsync(this._shared, this._sharedConfiguration, "empty").ConfigureAwait(false);
        await AddAccountAsync(this._season, this._seasonConfiguration, "alice", "Alice", 10, ExperienceAboveSeasonLimit).ConfigureAwait(false);
        var held = new HashSet<(string, int)>();
        var loginServer = new Mock<ILoginServer>();
        loginServer.Setup(l => l.GetSnapshotAsync()).ReturnsAsync(new Dictionary<string, byte>());
        loginServer.Setup(l => l.TryReserveAccountAsync(It.IsAny<string>(), It.IsAny<int>())).ReturnsAsync((string login, int id) => reserved && held.Add((login, id)));
        loginServer.Setup(l => l.ReleaseAccountReservationAsync(It.IsAny<string>(), It.IsAny<int>())).Callback((string login, int id) => held.Remove((login, id)));
        var operations = this.CreateOperations(this._season, this._seasonConfiguration, loginServer.Object);

        Assert.That(await operations.PurgeInactiveAccountsAsync(90, emptyOnly: true, ["empty"], default).ConfigureAwait(false), Is.EqualTo(reserved ? 1 : 0));
        Assert.That(await operations.FixExperienceIssuesAsync(await IdsAsync(operations).ConfigureAwait(false), default).ConfigureAwait(false), Is.EqualTo(reserved ? 1 : 0));

        Assert.That(await this.ReadStateAsync("empty").ConfigureAwait(false), Is.EqualTo(reserved ? AccountState.Banned : AccountState.Normal));
        var experience = await ReadExperienceAsync(this._season, this._seasonConfiguration, "alice").ConfigureAwait(false);
        Assert.That(experience == ExperienceAboveSeasonLimit, Is.EqualTo(!reserved));
        Assert.That(held, Is.Empty, "Every account is free again.");
    }

    /// <summary>A ban by the host after the clean-up stays when the account is restored, and "Unban" still ends it.</summary>
    /// <param name="liftedFirst">Whether the host lifts the ban before restoring the account.</param>
    /// <param name="locked">Whether the clean-up could still lock the account after it had noted it.</param>
    /// <returns>The task.</returns>
    [Test]
    public async Task RestoreKeepsALaterBanAsync([Values] bool liftedFirst, [Values] bool locked)
    {
        await AddAccountAsync(this._shared, this._sharedConfiguration, "empty").ConfigureAwait(false);
        Assert.That(await this._operations.PurgeInactiveAccountsAsync(90, emptyOnly: true, ["empty"], default).ConfigureAwait(false), Is.EqualTo(1));
        if (!locked)
        {
            using var context = this._shared.CreateNewPlayerContext(this._sharedConfiguration);
            (await context.GetAccountByLoginNameAsync("empty").ConfigureAwait(false))!.State = AccountState.Normal;
            await context.SaveChangesAsync().ConfigureAwait(false);
        }

        var source = new Mock<IDataSource<GameConfiguration>>();
        source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(this._sharedConfiguration);
        var loginServer = new Mock<ILoginServer>();
        loginServer.Setup(l => l.GetSnapshotAsync()).ReturnsAsync(new Dictionary<string, byte>());
        loginServer.Setup(l => l.TryReserveAccountAsync(It.IsAny<string>(), It.IsAny<int>())).ReturnsAsync(true);
        var bans = new BanAdminOperations(this._shared, source.Object, loginServer.Object, AdminOperationTestServices.CreateExecutor(), TimeProvider.System, new InMemoryHnmoPlayerStateRowBackend());
        var ban = await bans.IssueAsync(BanTargetKind.AccountBan, "empty", "Cheating", "Gian lận", null, "Cheating", default).ConfigureAwait(false);
        Assert.That(await this.ReadStateAsync("empty").ConfigureAwait(false), Is.EqualTo(AccountState.Banned));

        if (liftedFirst)
        {
            await bans.LiftAsync(ban.Id, "Mistake", default).ConfigureAwait(false);
            Assert.That(AccountDeletionStore.FindByLogin("empty"), Is.Not.Null, "It is still deleted.");
            Assert.That(await this.ReadStateAsync("empty").ConfigureAwait(false), Is.EqualTo(locked ? AccountState.Banned : AccountState.Normal), "Only the ban's own lock ends.");
        }

        await this.CreateAccountOperations().RestoreDeletedAccountAsync("empty", default).ConfigureAwait(false);
        Assert.That(await this.ReadStateAsync("empty").ConfigureAwait(false), Is.EqualTo(liftedFirst ? AccountState.Normal : AccountState.Banned));

        if (!liftedFirst)
        {
            await bans.LiftAsync(ban.Id, "Mistake", default).ConfigureAwait(false);
            Assert.That(await this.ReadStateAsync("empty").ConfigureAwait(false), Is.EqualTo(AccountState.Normal));
        }
    }

    /// <summary>
    /// When a permanent ban is lifted while a timed one still runs, only the timed one is left, so that the player gets in
    /// after it. The other way round the permanent ban stays.
    /// </summary>
    /// <param name="permanentFirst">Whether the permanent ban is lifted first.</param>
    /// <returns>The task.</returns>
    [Test]
    public async Task LiftingOneOfTwoBansLeavesTheOtherAsync([Values] bool permanentFirst)
    {
        await AddAccountAsync(this._shared, this._sharedConfiguration, "twice").ConfigureAwait(false);
        var source = new Mock<IDataSource<GameConfiguration>>();
        source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(this._sharedConfiguration);
        var loginServer = new Mock<ILoginServer>();
        loginServer.Setup(l => l.GetSnapshotAsync()).ReturnsAsync(new Dictionary<string, byte>());
        loginServer.Setup(l => l.TryReserveAccountAsync(It.IsAny<string>(), It.IsAny<int>())).ReturnsAsync(true);
        var bans = new BanAdminOperations(this._shared, source.Object, loginServer.Object, AdminOperationTestServices.CreateExecutor(), TimeProvider.System, new InMemoryHnmoPlayerStateRowBackend());
        var timed = await bans.IssueAsync(BanTargetKind.AccountBan, "twice", "Cheating", "Gian lận", DateTime.UtcNow.AddDays(1), "Cheating", default).ConfigureAwait(false);
        var permanent = await bans.IssueAsync(BanTargetKind.AccountBan, "twice", "Cheating", "Gian lận", null, "Cheating", default).ConfigureAwait(false);

        await bans.LiftAsync(permanentFirst ? permanent.Id : timed.Id, "Mistake", default).ConfigureAwait(false);
        Assert.That(await this.ReadStateAsync("twice").ConfigureAwait(false), Is.EqualTo(permanentFirst ? AccountState.TemporarilyBanned : AccountState.Banned));
        await bans.LiftAsync(permanentFirst ? timed.Id : permanent.Id, "Mistake", default).ConfigureAwait(false);
        Assert.That(await this.ReadStateAsync("twice").ConfigureAwait(false), Is.EqualTo(AccountState.Normal));
    }

    /// <summary>A character above a level limit which the host lowered later keeps the experience it earned.</summary>
    /// <param name="level">The level; 350 is exactly the limit.</param>
    /// <returns>The task.</returns>
    [Test]
    public async Task CharacterAboveALoweredLimitKeepsItsExperienceAsync([Values(350, 390)] int level)
    {
        // More than level 350 needs, so only the limit is checked here.
        const long experience = ExperienceAboveSeasonLimit * 2;
        await AddAccountAsync(this._season, this._seasonConfiguration, "alice", "Alice", level, experience).ConfigureAwait(false);
        Assert.That(await this._operations.PreviewExperienceIssuesAsync(default).ConfigureAwait(false), Is.Empty);
        Assert.That(await this._operations.FixExperienceIssuesAsync(await IdsAsync(this._operations).ConfigureAwait(false), default).ConfigureAwait(false), Is.Zero);
        Assert.That(await ReadExperienceAsync(this._season, this._seasonConfiguration, "alice").ConfigureAwait(false), Is.EqualTo(experience));
    }

    /// <summary>
    /// Accounts which the clean-up banned by mistake earlier are kept when their 30 days are over; accounts which the
    /// host deleted by hand, and really empty ones, are deleted.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task FinalDeletionChecksAllSeasonsAgainAsync()
    {
        await AddAccountAsync(this._shared, this._sharedConfiguration, "sixchar", "InSix").ConfigureAwait(false);
        foreach (var login in new[] { "empty", "haschar", "byhand", "oldnote" })
        {
            await AddAccountAsync(this._shared, this._sharedConfiguration, login).ConfigureAwait(false);
        }

        using (var context = this._shared.CreateNewPlayerContext(this._sharedConfiguration))
        {
            foreach (var login in new[] { "empty", "haschar", "byhand", "sixchar", "oldnote" })
            {
                if (await context.GetAccountByLoginNameAsync(login).ConfigureAwait(false) is { } account)
                {
                    account.State = AccountState.Banned;
                    AccountDeletionStore.Upsert(new AccountDeletionStore.DeletedAccountRecord
                    {
                        LoginName = login,
                        DeletedAtUtc = DateTime.UtcNow.AddDays(-31),
                        PurgeAfterUtc = DateTime.UtcNow.AddDays(-1),
                        DeletedBy = login == "byhand" ? "admin" : AccountDeletionStore.MaintenanceActor,
                        AllSeasonsChecked = login != "oldnote",
                    });
                }
            }

            await context.SaveChangesAsync().ConfigureAwait(false);
        }

        var writer = this.CreateAccountOperations();
        SeasonAccountContents.Current = new Contents(null);
        Assert.That(async () => await writer.PurgeExpiredDeletedAccountsAsync(default).ConfigureAwait(false), Throws.TypeOf<AdminOperationException>());

        SeasonAccountContents.Current = new Contents(new(StringComparer.OrdinalIgnoreCase)
        {
            ["HasChar"] = new SeasonAccountContent(1, 0),
            ["byhand"] = new SeasonAccountContent(1, 0),
        });
        foreach (var login in new[] { "haschar", "sixchar", "oldnote" })
        {
            Assert.That(async () => await writer.PermanentlyDeleteAccountAsync(login, default).ConfigureAwait(false), Throws.TypeOf<AdminOperationException>());
        }

        await writer.PurgeExpiredDeletedAccountsAsync(default).ConfigureAwait(false);

        using var check = this._shared.CreateNewPlayerContext(this._sharedConfiguration);
        var left = (await check.GetAccountsOrderedByLoginNameAsync(0, 10).ConfigureAwait(false)).Select(a => a.LoginName);
        Assert.That(left, Is.EquivalentTo(new[] { "haschar", "sixchar", "oldnote" }));
        await writer.SoftDeleteAccountsAsync(["oldnote"], "Cheating", "admin", default).ConfigureAwait(false);
        Assert.That(AccountDeletionStore.FindByLogin("oldnote")!.DeletedBy, Is.EqualTo("admin"), "The host's own deletion replaces an old note.");
        await writer.RestoreDeletedAccountAsync("haschar", default).ConfigureAwait(false);
        Assert.That(await this.ReadStateAsync("haschar").ConfigureAwait(false), Is.EqualTo(AccountState.Normal));
    }

    private static async ValueTask<GameConfiguration> CreateConfigurationAsync(InMemoryPersistenceContextProvider provider, short maximumLevel)
    {
        using var context = provider.CreateNewContext();
        var configuration = context.CreateNew<GameConfiguration>();
        configuration.MaximumLevel = maximumLevel;
        var level = context.CreateNew<AttributeDefinition>();
        level.Id = Stats.Level.Id;
        level.Designation = "Level";
        configuration.Attributes.Add(level);
        var item = context.CreateNew<ItemDefinition>();
        item.Name = "Blade";
        item.MaximumItemLevel = 15;
        configuration.Items.Add(item);
        await context.SaveChangesAsync().ConfigureAwait(false);
        return configuration;
    }

    private static async ValueTask<List<Guid>> IdsAsync(MaintenanceToolsOperations operations)
        => (await operations.PreviewExperienceIssuesAsync(default).ConfigureAwait(false)).Select(i => i.CharacterId).ToList();

    private static async ValueTask AddAccountAsync(
        InMemoryPersistenceContextProvider provider,
        GameConfiguration configuration,
        string login,
        string? characterName = null,
        int level = 1,
        long experience = 0)
    {
        using var context = provider.CreateNewPlayerContext(configuration);
        var account = context.CreateNew<Account>();
        account.LoginName = login;
        account.State = AccountState.Normal;
        account.RegistrationDate = Now.UtcDateTime.AddDays(-200);
        account.Vault = context.CreateNew<ItemStorage>();
        if (characterName is not null)
        {
            var character = context.CreateNew<Character>();
            character.Name = characterName;
            character.Attributes.Add(context.CreateNew<StatAttribute>(configuration.Attributes.Single(), (float)level));
            character.Experience = experience;
            character.Inventory = context.CreateNew<ItemStorage>();
            account.Characters.Add(character);
        }

        await context.SaveChangesAsync().ConfigureAwait(false);
    }

    private static async ValueTask<long> ReadExperienceAsync(InMemoryPersistenceContextProvider provider, GameConfiguration configuration, string login)
    {
        using var context = provider.CreateNewPlayerContext(configuration);
        return (await context.GetAccountByLoginNameAsync(login).ConfigureAwait(false))!.Characters.Single().Experience;
    }

    private async ValueTask<AccountState> ReadStateAsync(string login)
    {
        using var context = this._shared.CreateNewPlayerContext(this._sharedConfiguration);
        return (await context.GetAccountByLoginNameAsync(login).ConfigureAwait(false))!.State;
    }

    private MaintenanceToolsOperations CreateOperations(InMemoryPersistenceContextProvider persistence, GameConfiguration configuration, ILoginServer? loginServer = null)
    {
        var source = new Mock<IDataSource<GameConfiguration>>();
        source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(configuration);
        return new MaintenanceToolsOperations(
            persistence,
            source.Object,
            AdminOperationTestServices.CreateExecutor(),
            new FixedTimeProvider(),
            new SharedAccounts(this._shared),
            loginServer);
    }

    private AccountWriteOperations CreateAccountOperations()
    {
        var source = new Mock<IDataSource<GameConfiguration>>();
        source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(this._sharedConfiguration);
        var loginServer = new Mock<ILoginServer>();
        loginServer.Setup(l => l.GetSnapshotAsync()).ReturnsAsync(new Dictionary<string, byte>());
        return new AccountWriteOperations(this._shared, source.Object, loginServer.Object, AdminOperationTestServices.CreateExecutor(), new SharedAccounts(this._shared));
    }

    private sealed class SharedAccounts(InMemoryPersistenceContextProvider provider) : ISharedPersistenceContextProvider
    {
        public IPlayerContext CreateNewPlayerContext(GameConfiguration gameConfiguration) => provider.CreateNewPlayerContext(gameConfiguration);
    }

    private sealed class Contents(Dictionary<string, SeasonAccountContent>? contents, Exception? reason = null) : ISeasonAccountContents
    {
        public ValueTask<IReadOnlyDictionary<string, SeasonAccountContent>> ReadOtherSeasonsAsync(CancellationToken cancellationToken = default)
            => contents is null
                ? throw reason ?? new InvalidOperationException("The database of a season can't be read.")
                : ValueTask.FromResult<IReadOnlyDictionary<string, SeasonAccountContent>>(contents);
    }

    private sealed class RefusedException : System.Data.Common.DbException
    {
        public override string SqlState => "42501";
    }

    private sealed class FixedTimeProvider : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => Now;
    }
}
