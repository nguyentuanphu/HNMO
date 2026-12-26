// <copyright file="LuckyNumberLatePaymentTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using System.Globalization;
using System.IO;
using System.Reflection;
using Microsoft.Extensions.Logging.Abstractions;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.PlugIns.LuckyNumber;
using HNMO.Persistence.EntityFramework;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;

/// <summary>
/// The winners of the daily lucky number get their coins later when they couldn't be paid at the draw, and never twice.
/// With <c>HNMO_TEST_POSTGRES=1</c> also on a PostgreSQL database, else only in memory.
/// </summary>
/// <param name="isPostgres">If set, the database is PostgreSQL.</param>
[TestFixture(false)]
[TestFixture(true)]
[NonParallelizable]
internal class LuckyNumberLatePaymentTest(bool isPostgres)
{
    private const int Coins = 200;

    private IPersistenceContextProvider _database = null!;
    private GameConfiguration _configuration = null!;
    private ISharedAccountStore? _sharedStoreBefore;
    private string _file = string.Empty;
    private string _login = string.Empty;

    /// <summary>What goes wrong with the database.</summary>
    private enum Fault
    {
        /// <summary>Nothing.</summary>
        None,

        /// <summary>It doesn't answer.</summary>
        Away,

        /// <summary>It saves the payment, then the answer is lost and it's away.</summary>
        AnswerLost,
    }

    /// <summary>Creates the database.</summary>
    /// <returns>The task.</returns>
    [OneTimeSetUp]
    public async Task CreateDatabaseAsync()
    {
        if (!isPostgres)
        {
            this._database = new InMemoryPersistenceContextProvider();
            using var context = this._database.CreateNewContext();
            this._configuration = context.CreateNew<GameConfiguration>();
            await context.SaveChangesAsync().ConfigureAwait(false);
            return;
        }

        if (Environment.GetEnvironmentVariable("HNMO_TEST_POSTGRES") != "1")
        {
            Assert.Ignore("Needs a PostgreSQL database; set HNMO_TEST_POSTGRES=1.");
        }

        JsonConverterRegistry.RegisterConverter(new HNMO.Persistence.EntityFramework.Json.BinaryAsHexJsonConverter());
        using (await new PersistenceContextProvider(new NullLoggerFactory(), null).ReCreateDatabaseAsync().ConfigureAwait(false))
        {
        }

        this._database = new PersistenceContextProvider(new NullLoggerFactory(), null);
        await new VersionSeasonSix.DataInitialization(this._database, new NullLoggerFactory()).CreateInitialDataAsync(1, true).ConfigureAwait(false);
        this._configuration = (GameConfiguration)await new GameConfigurationDataSource(new NullLogger<GameConfigurationDataSource>(), this._database).GetOwnerAsync().ConfigureAwait(false);
    }

    /// <summary>Creates an account which picked the winning number yesterday.</summary>
    /// <returns>The task.</returns>
    [SetUp]
    public async Task CreateWinnerAsync()
    {
        this._sharedStoreBefore = SharedAccountStore.Current;
        SharedAccountStore.Current = null;
        this._file = Path.Combine(Path.GetTempPath(), $"hnmo-lucky-late-{Guid.NewGuid():N}.json");
        this._login = "w" + Guid.NewGuid().ToString("N")[..8];
        using (var context = this._database.CreateNewPlayerContext(this._configuration))
        {
            var account = context.CreateNew<Account>();
            account.LoginName = this._login;
            account.PasswordHash = "-";
            account.EMail = "winner@example.com";
            await context.SaveChangesAsync().ConfigureAwait(false);
        }

        this.Pick(this._login);
    }

    /// <summary>Removes the file.</summary>
    [TearDown]
    public void Clean()
    {
        SharedAccountStore.Current = this._sharedStoreBefore;
        File.Delete(this._file);
        File.Delete(this._file + ".bak");
    }

    /// <summary>The database is away at the draw: the winner is paid when it's back.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task DatabaseIsAwayAtTheDrawAsync()
    {
        await this.CheckAsync(Fault.Away).ConfigureAwait(false);
        Assert.That(this.Winner(), Is.Not.Null.And.Property(nameof(LuckyNumberWinnerEntry.CoinsGranted)).False);
        Assert.That(await this.GetPaymentsAsync().ConfigureAwait(false), Is.Empty);

        await this.CheckAsync(Fault.None).ConfigureAwait(false);
        await this.AssertPaidOnceAsync().ConfigureAwait(false);
    }

    /// <summary>The server stops between the draw and the payment: the winner is paid after the next start.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ServerStopsBeforeThePaymentAsync()
    {
        Assert.That(this.CreatePlugIn().GetEngine().DrawDueRounds(DateTime.UtcNow), Is.Not.Empty);

        await this.CheckAsync(Fault.None).ConfigureAwait(false);
        await this.AssertPaidOnceAsync().ConfigureAwait(false);
    }

    /// <summary>The payment is saved, but not its mark: it's marked at the next check and not paid a second time.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task PaymentIsSavedWithoutItsMarkAsync()
    {
        await this.CheckAsync(Fault.AnswerLost).ConfigureAwait(false);
        Assert.That(this.Winner()!.CoinsGranted, Is.False);
        Assert.That(await this.GetPaymentsAsync().ConfigureAwait(false), Has.Count.EqualTo(1));

        await this.CheckAsync(Fault.None).ConfigureAwait(false);
        await this.AssertPaidOnceAsync().ConfigureAwait(false);
        await this.CheckAsync(Fault.None).ConfigureAwait(false);
        await this.AssertPaidOnceAsync().ConfigureAwait(false);
    }

    /// <summary>A winner whose account was deleted is tried once, and doesn't keep the others from their coins.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task DeletedAccountIsNotTriedAgainAsync()
    {
        var kept = this._login;
        this._login = "deleted";
        this.Pick(this._login);
        await this.CheckAsync(Fault.Away).ConfigureAwait(false);

        Assert.That(await this.CheckAsync(Fault.None).ConfigureAwait(false), Is.GreaterThan(0));
        Assert.That(this.Winner()!.CoinsGranted, Is.False);
        Assert.That(await this.CheckAsync(Fault.None).ConfigureAwait(false), Is.Zero, "the database isn't asked anymore");

        this._login = kept;
        await this.AssertPaidOnceAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// A season without a cash shop gives no coins, only the item. Who won while it was on keeps the coins, and gets them when
    /// it's on again.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SeasonWithoutCashShopGivesOnlyTheItemAsync()
    {
        await this.CheckAsync(Fault.None, hasCashShop: false).ConfigureAwait(false);
        Assert.That(this.Winner(), Is.Not.Null.And.Property(nameof(LuckyNumberWinnerEntry.Coins)).Zero);
        Assert.That(this.Winner()!.JewelCount, Is.GreaterThan(0));
        Assert.That(LuckyNumberStore.Open(this._file).Read(data => data.OwedByAccount[this._login].Count), Is.EqualTo(1));

        await this.CheckAsync(Fault.None).ConfigureAwait(false);
        Assert.That(await this.GetPaymentsAsync().ConfigureAwait(false), Is.Empty, "the round was drawn without coins");
    }

    /// <summary>Coins which were won before the cash shop was turned off wait until it's on again.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task EarlierCoinsWaitForTheCashShopAsync()
    {
        await this.CheckAsync(Fault.Away).ConfigureAwait(false);
        await this.CheckAsync(Fault.None, hasCashShop: false).ConfigureAwait(false);
        Assert.That(await this.GetPaymentsAsync().ConfigureAwait(false), Is.Empty);

        await this.CheckAsync(Fault.None).ConfigureAwait(false);
        await this.AssertPaidOnceAsync().ConfigureAwait(false);
    }

    private static string Yesterday(LuckyNumberConfiguration configuration)
        => DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, LuckyNumberEngine.ResolveTimeZone(configuration.TimeZoneId)))
            .AddDays(-1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private LuckyNumberPlugIn CreatePlugIn() => new()
    {
        Configuration = new LuckyNumberConfiguration { FileName = this._file, MinNumber = 7, MaxNumber = 7, ExactMatchCoins = Coins },
    };

    private void Pick(string login)
    {
        LuckyNumberStore.Open(this._file).Mutate(data =>
        {
            var key = Yesterday(new LuckyNumberConfiguration());
            var round = data.Rounds.FirstOrDefault(r => r.DateKey == key);
            if (round is null)
            {
                data.Rounds.Add(round = new LuckyNumberRound { DateKey = key });
            }

            round.Picks.Insert(0, new LuckyNumberPickEntry { LoginName = login, CharacterName = login, Number = 7 });
            return (true, true);
        });
    }

    private LuckyNumberWinnerEntry? Winner()
        => LuckyNumberStore.Open(this._file).Read(data => data.Rounds.SelectMany(round => round.Winners).SingleOrDefault(winner => winner.LoginName == this._login));

    /// <summary>Starts the server anew and runs its regular check once.</summary>
    /// <returns>How often the database was asked for the players' data.</returns>
    private async Task<int> CheckAsync(Fault fault, bool hasCashShop = true)
    {
        var database = new FaultyProvider(this._database, fault);
        var plugInManager = new PlugInManager(null, new NullLoggerFactory(), null, null);
        var mapInitializer = new MapInitializer(this._configuration, new NullLogger<MapInitializer>(), NullDropGenerator.Instance, null);
        await using var gameContext = new GameContext(this._configuration, database, mapInitializer, new NullLoggerFactory(), plugInManager, NullDropGenerator.Instance, new ConfigurationChangeMediator());
        if (hasCashShop)
        {
            gameContext.FeaturePlugIns.AddPlugIn(new CashShopFeaturePlugIn(), true);
        }

        await this.CreatePlugIn().ExecuteTaskAsync(gameContext).ConfigureAwait(false);
        return database.Calls;
    }

    private async Task<IReadOnlyList<CashShopCoinGrant>> GetPaymentsAsync()
    {
        using var context = this._database.CreateNewPlayerContext(this._configuration);
        var accountId = await context.GetAccountIdByLoginNameAsync(this._login).ConfigureAwait(false);
        return (await context.GetPendingCashShopCoinGrantsAsync(accountId!.Value).ConfigureAwait(false)).ToList();
    }

    private async Task AssertPaidOnceAsync()
    {
        Assert.That((await this.GetPaymentsAsync().ConfigureAwait(false)).Select(grant => grant.Amount), Is.EqualTo(new[] { Coins }));
        Assert.That(this.Winner()!.CoinsGranted, Is.True);
    }

    private sealed class FaultyProvider(IPersistenceContextProvider inner, Fault fault) : IPersistenceContextProvider
    {
        public Fault Fault { get; set; } = fault;

        public int Calls { get; private set; }

        public IRepositoryProvider RepositoryProvider => inner.RepositoryProvider;

        public IContext CreateNewContext() => inner.CreateNewContext();

        public IContext CreateNewContext(GameConfiguration gameConfiguration) => inner.CreateNewContext(gameConfiguration);

        public IPlayerContext CreateNewPlayerContext(GameConfiguration gameConfiguration)
        {
            this.Calls++;
            var proxy = DispatchProxy.Create<IPlayerContext, FaultyContext>();
            ((FaultyContext)(object)proxy).Set(this, inner.CreateNewPlayerContext(gameConfiguration));
            return proxy;
        }

        public IConfigurationContext CreateNewConfigurationContext() => inner.CreateNewConfigurationContext();

        public IContext CreateNewTradeContext() => inner.CreateNewTradeContext();

        public IFriendServerContext CreateNewFriendServerContext() => inner.CreateNewFriendServerContext();

        public IGuildServerContext CreateNewGuildContext() => inner.CreateNewGuildContext();

        public IContext CreateNewTypedContext(Type editType, bool useCache, GameConfiguration? gameConfiguration = null)
            => inner.CreateNewTypedContext(editType, useCache, gameConfiguration);
    }

    private class FaultyContext : DispatchProxy
    {
        private FaultyProvider _provider = null!;
        private IPlayerContext _inner = null!;

        public void Set(FaultyProvider provider, IPlayerContext inner) => (this._provider, this._inner) = (provider, inner);

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (this._provider.Fault == Fault.Away && targetMethod!.Name != nameof(IDisposable.Dispose))
            {
                throw new IOException("The database is away.");
            }

            if (this._provider.Fault == Fault.AnswerLost && targetMethod!.Name == nameof(IContext.SaveChangesAsync))
            {
                return this.SaveAndLoseAnswerAsync();
            }

            return targetMethod!.Invoke(this._inner, args);
        }

        private async ValueTask<bool> SaveAndLoseAnswerAsync()
        {
            await this._inner.SaveChangesAsync().ConfigureAwait(false);
            this._provider.Fault = Fault.Away;
            throw new IOException("The answer is lost.");
        }
    }
}
