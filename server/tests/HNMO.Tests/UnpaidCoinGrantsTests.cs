// <copyright file="UnpaidCoinGrantsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using System.Text.Json;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.Escrow;
using HNMO.GameLogic.PlugIns.Missions;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.EntityFramework;
using HNMO.PlugIns;
using Moq;

/// <summary>Coins which couldn't be saved are written down and given later, once.</summary>
[TestFixture]
[NonParallelizable]
public sealed class UnpaidCoinGrantsTests
{
    private static readonly CoinGrant Grant = new("winner", CashShopCoinType.WCoinC, 120, "Test prize", "test:prize:1");

    private string _dir = null!;
    private string _file = null!;
    private ISharedAccountStore? _previousStore;
    private Failure _failure;
    private int _writtenBeforeTheGrant;

    /// <summary>How the database fails.</summary>
    public enum Failure
    {
        /// <summary>It works.</summary>
        None,

        /// <summary>It can't be reached.</summary>
        NoConnection,

        /// <summary>It refuses the save with an error.</summary>
        SaveThrows,

        /// <summary>It doesn't save.</summary>
        SaveReturnsFalse,
    }

    /// <summary>Uses a list of its own.</summary>
    [SetUp]
    public void SetUp()
    {
        this._dir = Directory.CreateTempSubdirectory("hnmo-unpaid-").FullName;
        this._file = Path.Combine(this._dir, HnmoStateStore.StateFileName);
        this._previousStore = SharedAccountStore.Current;
        this._failure = Failure.None;
        this._writtenBeforeTheGrant = 0;
        UnpaidCoinGrantStore.CurrentForTests = new UnpaidCoinGrantStore(this._file);
    }

    /// <summary>Brings back what was there.</summary>
    [TearDown]
    public void TearDown()
    {
        UnpaidCoinGrantStore.CurrentForTests = null;
        SharedAccountStore.Current = this._previousStore;
        Directory.Delete(this._dir, true);
    }

    /// <summary>
    /// The list belongs to the season: open entries go with Season 6.3 into its own files, and what it paid or owes since
    /// then counts on the way back.
    /// </summary>
    [Test]
    public void TheListGoesWithTheSeasonAndBack()
    {
        var save = Path.Combine(this._dir, "split");
        Directory.CreateDirectory(save);
        var shared = Path.Combine(save, "hnmo-state.json");
        new UnpaidCoinGrantStore(shared).Add(Grant, "test", DateTime.UtcNow);

        Assert.That(SplitSeasonSixMigrator.SplitStateFile(save), Is.True);
        SplitStateFiles.RememberMovedFiles(save);
        var season = new UnpaidCoinGrantStore(Path.Combine(save, HnmoSeasonInstance.SeasonSix, "hnmo-state.json"));
        Assert.That(season.All().Select(e => e.Reference), Is.EqualTo(new[] { Grant.Reference }));

        season.Remove(Grant.Reference);
        season.Add(Grant with { Reference = "test:prize:2" }, "test", DateTime.UtcNow);
        SplitStateFiles.PrepareReturn(save);
        File.Move(shared + ".returning", shared, overwrite: true);
        var returned = Path.Combine(this._dir, "returned.json");
        File.Copy(shared, returned);
        Assert.That(new UnpaidCoinGrantStore(returned).All().Select(e => e.Reference), Is.EqualTo(new[] { "test:prize:2" }));
    }

    /// <summary>A grant which fails is written to the disk and given once when the database is back.</summary>
    /// <param name="failure">How it fails.</param>
    /// <returns>The task.</returns>
    [TestCase(Failure.NoConnection)]
    [TestCase(Failure.SaveThrows)]
    [TestCase(Failure.SaveReturnsFalse)]
    public async Task AFailedGrantIsGivenLaterOnceAsync(Failure failure)
    {
        var context = await this.CreateContextAsync("winner").ConfigureAwait(false);
        this._failure = failure;
        Assert.That(await MissionCoinGranter.GrantAsync(context, Grant, "HNMO test").ConfigureAwait(false), Is.False);
        Assert.That(new UnpaidCoinGrantStore(this._file).All().Select(e => (e.ToGrant(), e.GrantedBy)), Is.EqualTo(new[] { (Grant, "HNMO test") }), "written to the disk");

        var now = DateTime.UtcNow;
        Assert.That(await MissionCoinGranter.RetryUnpaidAsync(context, now).ConfigureAwait(false), Is.Zero, "not due yet");
        Assert.That(await MissionCoinGranter.RetryUnpaidAsync(context, now.AddMinutes(2)).ConfigureAwait(false), Is.Zero, "still away");
        Assert.That(UnpaidCoinGrantStore.Current.All().Single().Attempts, Is.EqualTo(1));

        this._failure = Failure.None;
        Assert.That(await MissionCoinGranter.RetryUnpaidAsync(context, now.AddMinutes(3)).ConfigureAwait(false), Is.Zero, "the next attempt comes later");
        Assert.That(await MissionCoinGranter.RetryUnpaidAsync(context, now.AddMinutes(5)).ConfigureAwait(false), Is.EqualTo(1));
        Assert.That(await MissionCoinGranter.RetryUnpaidAsync(context, now.AddHours(5)).ConfigureAwait(false), Is.Zero);
        Assert.That(await MissionCoinGranter.GrantAsync(context, Grant).ConfigureAwait(false), Is.False);
        Assert.That(new UnpaidCoinGrantStore(this._file).All(), Is.Empty);
        Assert.That(await AmountsAsync(context, "winner").ConfigureAwait(false), Is.EqualTo(new[] { 120 }));
    }

    /// <summary>A game context which another test left running doesn't reach the list of this test.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OtherGameContextsDontTryTheListOfATestAsync()
    {
        UnpaidCoinGrantStore? seen = null;
        Task other;
        using (ExecutionContext.SuppressFlow())
        {
            other = Task.Run(() => seen = UnpaidCoinGrantStore.CurrentForTests);
        }

        await other.ConfigureAwait(false);
        Assert.That(seen, Is.Null);
        Assert.That(UnpaidCoinGrantStore.CurrentForTests, Is.Not.Null);
    }

    /// <summary>A grant whose answer got lost is there: the retry gives nothing more.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AGrantWhichIsThereIsNotGivenAgainAsync()
    {
        var context = await this.CreateContextAsync("winner").ConfigureAwait(false);
        await MissionCoinGranter.GrantAsync(context, Grant).ConfigureAwait(false);
        MissionCoinGranter.Owe(Grant, "HNMO test");
        await MissionCoinGranter.RetryUnpaidAsync(context, DateTime.UtcNow.AddMinutes(2)).ConfigureAwait(false);
        Assert.That(UnpaidCoinGrantStore.Current.All(), Is.Empty);
        Assert.That(await AmountsAsync(context, "winner").ConfigureAwait(false), Is.EqualTo(new[] { 120 }));
    }

    /// <summary>The way without a game context (lucky number, website) writes a failed grant down as well.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AFailedGrantWithoutAGameContextIsWrittenDownAsync()
    {
        var context = await this.CreateContextAsync("winner").ConfigureAwait(false);
        this._failure = Failure.SaveThrows;
        Assert.That(await MissionCoinGranter.GrantRewardAsync(context.PersistenceContextProvider, context.Configuration, Grant, "HNMO Lucky Number").ConfigureAwait(false), Is.False);
        Assert.That(UnpaidCoinGrantStore.Current.All().Single().GrantedBy, Is.EqualTo("HNMO Lucky Number"));
    }

    /// <summary>Nothing is written down for an account which doesn't exist or a wrong amount.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AGrantWhichCanNeverBeGivenIsNotKeptAsync()
    {
        var context = await this.CreateContextAsync("winner").ConfigureAwait(false);
        await MissionCoinGranter.GrantAsync(context, Grant with { LoginName = "nobody" }).ConfigureAwait(false);
        await MissionCoinGranter.GrantAsync(context, Grant with { Amount = 0 }).ConfigureAwait(false);
        Assert.That(UnpaidCoinGrantStore.Current.All(), Is.Empty);
    }

    /// <summary>An owed grant whose account isn't there (a changed login name) is kept, tried once a day, and doesn't hold up the others.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AnOwedGrantWithoutAnAccountIsKeptAsync()
    {
        var context = await this.CreateContextAsync("winner").ConfigureAwait(false);
        var renamed = Grant with { LoginName = "latecomer", Reference = "test:prize:2" };
        MissionCoinGranter.Owe(renamed, "HNMO test");
        MissionCoinGranter.Owe(Grant, "HNMO test");
        await MissionCoinGranter.GrantAsync(context, renamed, "HNMO test").ConfigureAwait(false);
        Assert.That(new UnpaidCoinGrantStore(this._file).All(), Has.Count.EqualTo(2), "the first try keeps it as well");

        UnpaidCoinGrantStore.Current.MakeAllDue();
        var now = DateTime.UtcNow;
        Assert.That(await MissionCoinGranter.RetryUnpaidAsync(context, now).ConfigureAwait(false), Is.EqualTo(1), "the other one is given");
        Assert.That(new UnpaidCoinGrantStore(this._file).All().Single().NextAttemptUtc, Is.EqualTo(now.AddDays(1)));

        await CreatePlayerAsync(context, "latecomer").ConfigureAwait(false);
        Assert.That(await MissionCoinGranter.RetryUnpaidAsync(context, now.AddDays(1)).ConfigureAwait(false), Is.EqualTo(1));
        Assert.That(UnpaidCoinGrantStore.Current.All(), Is.Empty);
        Assert.That(await AmountsAsync(context, "latecomer").ConfigureAwait(false), Is.EqualTo(new[] { 120 }));
    }

    /// <summary>The time between attempts grows up to an hour.</summary>
    [Test]
    public void AttemptsGetRarer()
    {
        var store = new UnpaidCoinGrantStore(null);
        var now = new DateTime(2026, 12, 25, 0, 0, 0, DateTimeKind.Utc);
        store.Add(Grant, "test", now);
        store.Add(Grant with { Amount = 5 }, "test", now);
        Assert.That(store.All().Single().Amount, Is.EqualTo(120), "one entry per reference");
        var waits = new List<double> { (store.All().Single().NextAttemptUtc - now).TotalMinutes };
        for (var i = 0; i < 8; i++)
        {
            store.Postpone(Grant.Reference, now);
            waits.Add((store.All().Single().NextAttemptUtc - now).TotalMinutes);
        }

        Assert.That(waits, Is.EqualTo(new double[] { 1, 2, 4, 8, 16, 32, 60, 60, 60 }));
        store.MakeAllDue();
        Assert.That(store.Due(now), Has.Count.EqualTo(1));
    }

    /// <summary>The seller of an escrow contract gets the coins although the database was away when the buyer paid.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TheSellerOfAnEscrowContractIsPaidLaterAsync()
    {
        var configuration = new EscrowConfiguration { Enabled = true, FileName = this._file, MinAccountAgeDays = 0, RequireSecondPassword = false };
        var plugInConfiguration = new PlugInConfiguration { TypeId = typeof(EscrowContractsPlugIn).GUID, IsActive = true, CustomConfiguration = JsonSerializer.Serialize(configuration) };
        var context = await this.CreateContextAsync("seller", plugInConfiguration).ConfigureAwait(false);
        var buyer = await CreatePlayerAsync(context, "buyer").ConfigureAwait(false);
        buyer.Account!.WCoinC = 500;
        var plugIn = EscrowContractsPlugIn.Get(context)!;
        var seller = await CreatePlayerAsync(context, "zenseller").ConfigureAwait(false);
        seller.Money = 10_000;
        await plugIn.HandlePacketAsync(seller, 1, JsonSerializer.Serialize(new { escrowedZen = 1_000, priceCurrency = "WCoinC", priceAmount = 100, deadlineHours = 24 })).ConfigureAwait(false);
        var contract = plugIn.GetEngine().Store.Read(d => d.Contracts.Single());

        this._failure = Failure.NoConnection;
        await plugIn.HandlePacketAsync(buyer, 2, JsonSerializer.Serialize(new { contractId = contract.ContractId, confirmHighValue = true })).ConfigureAwait(false);
        Assert.That(buyer.Account.WCoinC, Is.EqualTo(400), "the buyer paid");
        Assert.That(this._writtenBeforeTheGrant, Is.EqualTo(1), "a stop of the program before the grant loses nothing");
        var unpaid = UnpaidCoinGrantStore.Current.All().Single();
        Assert.That((unpaid.LoginName, unpaid.Reference), Is.EqualTo(("zenseller", $"escrow:{contract.ContractId}")));

        this._failure = Failure.None;
        Assert.That(await MissionCoinGranter.RetryUnpaidAsync(context, DateTime.UtcNow.AddMinutes(2)).ConfigureAwait(false), Is.EqualTo(1));
        Assert.That(await AmountsAsync(context, "zenseller").ConfigureAwait(false), Does.Contain(unpaid.Amount));
        Assert.That(unpaid.Amount, Is.InRange(90, 100));
    }

    /// <summary>The plug-in which tries again runs with the game server and is found by it.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ThePlugInTriesAgainAsync()
    {
        var context = await this.CreateContextAsync("winner").ConfigureAwait(false);
        MissionCoinGranter.Owe(Grant, "HNMO test");
        var plugIn = new UnpaidCoinGrantsPlugIn();
        await plugIn.ExecuteTaskAsync((GameContext)context).ConfigureAwait(false);
        Assert.That(UnpaidCoinGrantStore.Current.All(), Has.Count.EqualTo(1), "not due yet");
        plugIn.ForceStart();
        await plugIn.ExecuteTaskAsync((GameContext)context).ConfigureAwait(false);
        Assert.That(UnpaidCoinGrantStore.Current.All(), Is.Empty);
        Assert.That(await AmountsAsync(context, "winner").ConfigureAwait(false), Is.EqualTo(new[] { 120 }));
    }

    private static async ValueTask<Player> CreatePlayerAsync(IGameContext context, string login)
    {
        var id = Guid.NewGuid();
        var player = await PlayerTestHelper.CreatePlayerAsync(context, id).ConfigureAwait(false);
        var account = player.PersistenceContext.CreateNew<Account>();
        account.LoginName = login;
        account.RegistrationDate = DateTime.UtcNow.AddYears(-1);
        await player.SetAccountAsync(account).ConfigureAwait(false);
        player.SelectedCharacter!.Id = id;
        player.SelectedCharacter.Name = login;
        await player.PersistenceContext.SaveChangesAsync().ConfigureAwait(false);
        return player;
    }

    private static async ValueTask<IReadOnlyList<int>> AmountsAsync(IGameContext context, string login)
    {
        using var database = context.PersistenceContextProvider.CreateNewPlayerContext(context.Configuration);
        var id = await database.GetAccountIdByLoginNameAsync(login).ConfigureAwait(false);
        return (await database.GetCashShopCoinHistoryAsync(id!.Value, 0, 20).ConfigureAwait(false)).Select(g => g.Amount).ToList();
    }

    private async ValueTask<IGameContext> CreateContextAsync(string login, params PlugInConfiguration[] plugIns)
    {
        var context = GameContextTestHelper.CreateGameContext(plugIns);
        ((GameContext)context).StopPeriodicTasks(); // else its own plug-in tries the list, too
        var realm = context.PersistenceContextProvider;
        using (var database = realm.CreateNewPlayerContext(context.Configuration))
        {
            database.CreateNew<Account>().LoginName = login;
            await database.SaveChangesAsync().ConfigureAwait(false);
        }

        var shared = new Mock<ISharedAccountStore>();
        shared.As<ISharedPersistenceContextProvider>()
            .Setup(s => s.CreateNewPlayerContext(It.IsAny<GameConfiguration>()))
            .Returns<GameConfiguration>(configuration =>
            {
                this._writtenBeforeTheGrant = Math.Max(this._writtenBeforeTheGrant, UnpaidCoinGrantStore.Current.All().Count);
                return this._failure switch
                {
                    Failure.None => realm.CreateNewPlayerContext(configuration),
                    Failure.NoConnection => throw new InvalidOperationException("The database is away."),
                    _ => this.FailingContext(),
                };
            });
        SharedAccountStore.Current = shared.Object;
        return context;
    }

    private IPlayerContext FailingContext()
    {
        var context = new Mock<IPlayerContext>();
        context.Setup(c => c.GetAccountIdByLoginNameAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(Guid.NewGuid());
        context.Setup(c => c.CreateNew<CashShopCoinGrant>(It.IsAny<object?[]>())).Returns(new CashShopCoinGrant());
        var save = context.Setup(c => c.SaveChangesAsync(It.IsAny<CancellationToken>()));
        if (this._failure == Failure.SaveThrows)
        {
            save.ThrowsAsync(new InvalidOperationException("refused"));
        }
        else
        {
            save.ReturnsAsync(false);
        }

        return context.Object;
    }
}
