// <copyright file="Realm.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.RealmProbe;

using System.Collections.Concurrent;
using System.Diagnostics;
using HNMO.DataModel;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.PlayerActions.CashShop;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.PlayerActions.Trade;
using HNMO.GameLogic.PlugIns.GameplayRules;
using HNMO.GameLogic.PlugIns.Onboarding;
using HNMO.GameLogic.Seasons;
using HNMO.GameLogic.Views.Trade;
using HNMO.GuildServer;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.EntityFramework;
using HNMO.PlugIns;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Moq;
using Npgsql;

/// <summary>
/// A season with the same parts as in the server: its own database, the shared accounts and coins, its players and its
/// guild server. Only the network and the maps are missing.
/// </summary>
internal sealed class Realm : IAsyncDisposable
{
    private const byte FirstBagSlot = 12;

    private readonly PersistenceContextProvider _provider;
    private readonly GameContext _gameContext;
    private readonly GuildServer _guilds;
    private readonly ErrorLog _log;
    private readonly CashShopPackage? _saleablePackage;
    private readonly CashShopActions _shop = new();
    private readonly Dictionary<string, ProbePlayer> _players = [];

    private Realm(PersistenceContextProvider provider, GameContext gameContext, ErrorLog log)
    {
        this._provider = provider;
        this._gameContext = gameContext;
        this._log = log;
        this._guilds = new GuildServer(Mock.Of<IGuildChangePublisher>(), provider, log.CreateLogger<GuildServer>());
        this._saleablePackage = gameContext.Configuration.CashShopConfiguration!.Packages
            .Where(p => p is { IsForSale: true, IsGiftable: true, CoinType: CashShopCoinType.WCoinC } && p.Products.Count == 1)
            .Where(p => p.Products.Single() is { Quantity: 1, ItemDefinition: { Width: 1, Height: 1 } } product
                        && product.Duration == TimeSpan.Zero && CashShopProductDelivery.CanDeliver(gameContext, product))
            .OrderBy(p => p.PackageSequence)
            .FirstOrDefault();
    }

    private CashShopPackage Package => this._saleablePackage ?? throw new InvalidOperationException("The cash shop sells nothing for WCoinC which fits.");

    private static ICoordinatedSharedCoinStore? SharedCoins => SharedAccountStore.Current as ICoordinatedSharedCoinStore;

    /// <summary>Starts the season, in the order of the server.</summary>
    /// <param name="connectionString">The connection string of the database of the season.</param>
    /// <param name="sharedDatabase">The name of the shared database.</param>
    /// <returns>The season.</returns>
    public static async Task<Realm> StartAsync(string connectionString, string sharedDatabase)
    {
        JsonConverterRegistry.RegisterConverter(new LocalizedStringJsonConverter());
        JsonConverterRegistry.RegisterConverter(new HNMO.Persistence.EntityFramework.Json.BinaryAsHexJsonConverter());
        ConnectionConfigurator.Initialize(new OneDatabaseSettingProvider(connectionString));
        var log = new ErrorLog();
        var provider = new PersistenceContextProvider(log, null);
        provider.EnableHnmoRowPersistence();

        // As the server does it: only a season with its own database next to the shared one uses the store.
        if (HnmoSeasonInstance.UsesSeparateSharedDatabase())
        {
            var shared = ConnectionConfigurator.SharedDatabaseConnectionString(PersistenceContextProvider.ResolveConnectionString()!, hostSetsPoolSize: false);
            if (new NpgsqlConnectionStringBuilder(shared).Database != sharedDatabase)
            {
                throw new InvalidOperationException("The shared database isn't the expected one.");
            }

            SharedAccountStore.Current = new PostgresSharedAccountStore(shared, log, isSeparateDatabase: true);
        }

        var configuration = (GameConfiguration)await new GameConfigurationDataSource(log.CreateLogger<GameConfigurationDataSource>(), provider).GetOwnerAsync().ConfigureAwait(false);
        var maps = new MapInitializer(configuration, log.CreateLogger<MapInitializer>(), NullDropGenerator.Instance, null);
        var plugIns = new PlugInManager(
            [
                new PlugInConfiguration { TypeId = typeof(CashShopFeaturePlugIn).GUID, IsActive = true },
                
                // Its gifts to new players would be counted as errors.
                new PlugInConfiguration { TypeId = typeof(OnboardingPlugIn).GUID, IsActive = false },
            ],
            log,
            null,
            null);
        var gameContext = new GameContext(configuration, provider, maps, log, plugIns, NullDropGenerator.Instance, new ConfigurationChangeMediator());
        maps.PlugInManager = gameContext.PlugInManager;
        maps.PathFinderPool = gameContext.PathFinderPool;
        return new Realm(provider, gameContext, log);
    }

    /// <summary>Logs the accounts in, with their first characters.</summary>
    /// <param name="logins">The login names.</param>
    /// <returns>The answer.</returns>
    public async Task<object> LoadAsync(string[] logins)
    {
        foreach (var login in logins)
        {
            if (SharedAccountStore.Current is { } store)
            {
                var status = await SeasonSharedAccounts.MirrorDetailedAsync(store, this.CreateContext, login).ConfigureAwait(false);
                if (status != SharedAccountMirrorStatus.Mirrored)
                {
                    throw new InvalidOperationException($"The login of {login} failed: {status}.");
                }
            }

            var player = new ProbePlayer(this._gameContext);
            player.Account = await player.PersistenceContext.GetAccountByLoginNameAsync(login).ConfigureAwait(false);
            await player.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
            await player.PlayerState.TryAdvanceToAsync(PlayerState.Authenticated).ConfigureAwait(false);
            await player.PlayerState.TryAdvanceToAsync(PlayerState.CharacterSelection).ConfigureAwait(false);
            await player.SetSelectedCharacterAsync(player.Account!.Characters.OrderBy(c => c.Name, StringComparer.Ordinal).First()).ConfigureAwait(false);
            await player.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);
            this._players[login] = player;
        }

        return new { players = this._players.Count };
    }

    /// <summary>
    /// Everybody plays at once: the first four trade with each other, the others buy, give and use, all earn coins and are
    /// saved meanwhile, the guilds change, and the season cleans up after breaks.
    /// </summary>
    /// <param name="seed">The seed of the random numbers.</param>
    /// <param name="rounds">The number of rounds.</param>
    /// <returns>What happened, for the comparison with the databases.</returns>
    public async Task<object> PlayAsync(int seed, int rounds)
    {
        var players = this._players.Values.ToArray();
        var result = new PlayResult();
        var guilds = this.PlayGuildsAsync(players, rounds, result);
        var work = new List<Task>
        {
            Task.Run(() => this.TradeAsync(players[0], players[1], new Random(seed), rounds, result)),
            Task.Run(() => this.TradeAsync(players[2], players[3], new Random(seed + 1), rounds, result)),
            guilds,
        };
        work.AddRange(players.Skip(4).Select((player, i) => Task.Run(() => this.ShopAsync(player, players, new Random(seed + 10 + i), rounds, result))));
        work.AddRange(players.Where(player => player.Account!.LoginName != Environment.GetEnvironmentVariable("HNMO_PROBE_NO_COINS")).Select((player, i) => Task.Run(() => EarnAsync(player, new Random(seed + 20 + i), rounds, result))));
        using var finished = new CancellationTokenSource();
        var upkeep = Task.Run(async () =>
        {
            while (!finished.IsCancellationRequested)
            {
                foreach (var player in players)
                {
                    await player.SaveProgressWhilePlayingAsync().ConfigureAwait(false);
                }

                await this.RecoverAsync().ConfigureAwait(false);
                result.Upkeeps++;
            }
        });
        try
        {
            await Task.WhenAll(work).ConfigureAwait(false);
        }
        finally
        {
            await finished.CancelAsync().ConfigureAwait(false);
            await upkeep.ConfigureAwait(false);
        }

        foreach (var player in players)
        {
            await player.ApplyPendingCashShopCoinGrantsAsync().ConfigureAwait(false);
            result.Saved.Add(player.Account!.LoginName, await player.SaveProgressAsync().ConfigureAwait(false));
            result.Money.Add(player.SelectedCharacter!.Name, player.Money);
            result.Items.Add(player.SelectedCharacter!.Name, player.SelectedCharacter.Inventory!.Items.Select(item => item.GetId()).Order().ToArray());
        }

        result.Errors.AddRange(this._log.Errors);
        return result;
    }

    /// <summary>Buys the package once.</summary>
    /// <param name="login">The login name.</param>
    /// <returns>The answer which the player sees, and the coins the player has.</returns>
    public async Task<object> BuyAsync(string login)
    {
        var player = this._players[login];
        var price = this.Package.Products.Single().Price;
        await this._shop.OpenAsync(player).ConfigureAwait(false);
        return await this.BuyAsync(player, price).ConfigureAwait(false);
    }

    /// <summary>The price is raised while the shop is open, and the player buys what it still shows; then the player opens it again.</summary>
    /// <param name="login">The login name.</param>
    /// <returns>The answers.</returns>
    public async Task<object> BuyAfterRaiseAsync(string login)
    {
        var player = this._players[login];
        var product = this.Package.Products.Single();
        await this._shop.OpenAsync(player).ConfigureAwait(false);
        product.Price++;
        var first = await this.BuyAsync(player, product.Price).ConfigureAwait(false);
        await this._shop.OpenAsync(player).ConfigureAwait(false);
        return new { first, second = await this.BuyAsync(player, product.Price).ConfigureAwait(false) };
    }

    /// <summary>The player gets coins in the game, which are saved with the progress.</summary>
    /// <param name="login">The login name.</param>
    /// <param name="amount">The number of coins; with 0 only a save.</param>
    /// <returns>Whether it was saved, and how long it took.</returns>
    public async Task<object> EarnAsync(string login, int amount)
    {
        var player = this._players[login];
        var watch = Stopwatch.StartNew();
        string saved;
        try
        {
            saved = (await SaveCoinsAsync(player, amount).ConfigureAwait(false)).ToString();
        }
        catch (Exception ex)
        {
            saved = ex.GetType().Name;
        }

        return new { saved, coins = player.Account!.WCoinC, milliseconds = watch.ElapsedMilliseconds };
    }

    /// <summary>The player changes to another page of the vault.</summary>
    /// <param name="login">The login name.</param>
    /// <param name="page">The index of the page.</param>
    /// <returns>Whether it worked, and what is in the page.</returns>
    public async Task<object> OpenVaultPageAsync(string login, int page)
    {
        var player = this._players[login];
        var (success, message) = await MultiVaultPlugIn.Get(this._gameContext)!.SwitchVaultAsync(player, page).ConfigureAwait(false);
        var vault = player.Account!.Vault!;
        return new
        {
            success,
            message,
            content = $"{vault.Money} Zen: {string.Join(", ", vault.Items.OrderBy(item => item.ItemSlot).Select(item => $"{item.Definition!.Group}/{item.Definition.Number}+{item.Level} in slot {item.ItemSlot}"))}",
        };
    }

    /// <summary>All players take the coins which were granted meanwhile, and are saved.</summary>
    /// <returns>Whether all were saved.</returns>
    public async Task<object> SettleAsync()
    {
        var saved = true;
        foreach (var player in this._players.Values)
        {
            await player.ApplyPendingCashShopCoinGrantsAsync().ConfigureAwait(false);
            saved &= await player.SaveProgressAsync().ConfigureAwait(false);
        }

        return new { saved };
    }

    /// <summary>Settles what a break of this season left behind, as its start does.</summary>
    /// <returns>The answer.</returns>
    public async Task<object> RecoverAsync()
    {
        if (SharedCoins is not { } store)
        {
            return new { committed = 0, rolledBack = 0 };
        }

        var report = await SharedCoinCoordinator.RecoverAsync(store, this.CreateContext).ConfigureAwait(false);
        return new { committed = report.Committed.Count, rolledBack = report.RolledBack.Count };
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync()
    {
        this._log.Dispose();
        return ValueTask.CompletedTask;
    }

    private static ValueTask<bool> SaveCoinsAsync(ProbePlayer player, int amount) => player.RunPersistenceExclusiveAsync(async () =>
    {
        if (!player.Account!.TryAddCashShopCoins(CashShopCoinType.WCoinC, amount))
        {
            throw new InvalidOperationException("The coins don't fit.");
        }

        return await player.SaveProgressWhilePlayingAsync().ConfigureAwait(false);
    });

    private static async Task EarnAsync(ProbePlayer player, Random random, int rounds, PlayResult result)
    {
        for (var round = 0; round < rounds; round++)
        {
            var amount = random.Next(1, 10);
            PlayResult.Add(result.Earned, player.Account!.LoginName, amount);
            await SaveCoinsAsync(player, amount).ConfigureAwait(false);
        }
    }

    private async Task<object> BuyAsync(ProbePlayer player, int price)
    {
        player.ForgetShopResult();
        string? error = null;
        try
        {
            await this._shop.BuyAsync(player, this.Package.PackageSequence, 0, this.Package.CoinType).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            error = ex.GetBaseException().Message;
        }

        return new { result = player.LastShopResult, error, price, coins = player.Account!.WCoinC };
    }

    private async Task TradeAsync(ProbePlayer first, ProbePlayer second, Random random, int rounds, PlayResult result)
    {
        var button = new TradeButtonAction();
        for (var round = 0; round < rounds; round++)
        {
            if (!await new TradeRequestAction().RequestTradeAsync(first, second).ConfigureAwait(false))
            {
                PlayResult.Add(result.Trades, "refused", 1);
                continue;
            }

            await new TradeAcceptAction().HandleTradeAcceptAsync(second, true).ConfigureAwait(false);
            foreach (var player in new[] { first, second })
            {
                await new TradeMoneyAction().TradeMoneyAsync(player, (uint)random.Next(0, 5000)).ConfigureAwait(false);
                if (player.Inventory!.Items.Where(item => item.ItemSlot >= FirstBagSlot && item.ItemSlot < InventoryConstants.FirstStoreItemSlotIndex).ToList() is { Count: > 0 } own)
                {
                    await new MoveItemAction().MoveItemAsync(player, own[random.Next(own.Count)].ItemSlot, Storages.Inventory, 0, Storages.Trade).ConfigureAwait(false);
                }
            }

            var items = first.TemporaryStorage!.Items.Count() + second.TemporaryStorage!.Items.Count();

            // Both press at the same time.
            first.TakeTradeResult();
            await Task.WhenAll(new[] { first, second }.Select(player => Task.Run(async () => await button.TradeButtonChangedAsync(player, TradeButtonState.Checked).ConfigureAwait(false)))).ConfigureAwait(false);
            var ended = first.TakeTradeResult();
            PlayResult.Add(result.Trades, ended?.ToString() ?? "open", 1);
            if (ended == TradeResult.Success)
            {
                PlayResult.Add(result.Trades, "items", items);
            }
            else if (ended is null)
            {
                await new TradeCancelAction().CancelTradeAsync(first).ConfigureAwait(false);
            }
        }
    }

    private async Task ShopAsync(ProbePlayer player, ProbePlayer[] everybody, Random random, int rounds, PlayResult result)
    {
        var price = this.Package.Products.Single().Price;
        for (var round = 0; round < rounds; round++)
        {
            await this._shop.OpenAsync(player).ConfigureAwait(false);
            await this._shop.ShowPointsAsync(player).ConfigureAwait(false);
            var kind = (round % 3) switch { 0 => "buy", 1 => "gift", _ => "use" };
            player.ForgetShopResult();
            switch (kind)
            {
                case "buy":
                    await this._shop.BuyAsync(player, this.Package.PackageSequence, 0, this.Package.CoinType).ConfigureAwait(false);
                    break;
                case "gift":
                    var receiver = everybody[random.Next(everybody.Length)].SelectedCharacter!.Name;
                    await this._shop.GiftAsync(player, this.Package.PackageSequence, 0, this.Package.CoinType, receiver, "Hello").ConfigureAwait(false);
                    break;
                default:
                    await this._shop.UseStorageItemAsync(player, 0, this.Package.Products.Single().PriceSequence).ConfigureAwait(false);
                    break;
            }

            PlayResult.Add(result.Shop, $"{kind} {player.LastShopResult}", 1);
            if (kind != "use" && player.LastShopResult == "Success")
            {
                PlayResult.Add(result.Paid, player.Account!.LoginName, price);
            }

            this._shop.Close(player);
        }
    }

    /// <summary>Two guilds: their score grows, members come, are promoted and leave, all at once.</summary>
    private async Task PlayGuildsAsync(ProbePlayer[] players, int rounds, PlayResult result)
    {
        await Task.WhenAll(Enumerable.Range(0, 2).Select(g => Task.Run(async () =>
        {
            var name = "Probe" + g;
            var members = players.Where((_, i) => i % 2 == g).Select(p => p.SelectedCharacter!).ToList();
            if (!await this._guilds.CreateGuildAsync(name, members[0].Name, members[0].GetId(), [1, 2], 0).ConfigureAwait(false))
            {
                throw new InvalidOperationException("The guild wasn't created.");
            }

            var id = await this._guilds.GetGuildIdByNameAsync(name).ConfigureAwait(false);
            var changes = Enumerable.Range(1, rounds).Select(amount => Task.Run(async () => await this._guilds.IncreaseGuildScoreAsync(id, amount).ConfigureAwait(false)))
                .Concat(members.Skip(1).Select((member, i) => Task.Run(async () =>
                {
                    await this._guilds.CreateGuildMemberAsync(id, member.GetId(), member.Name, GuildPosition.NormalMember, 0).ConfigureAwait(false);
                    await this._guilds.ChangeGuildMemberPositionAsync(id, member.GetId(), GuildPosition.BattleMaster).ConfigureAwait(false);
                    if (i == 0)
                    {
                        await this._guilds.KickMemberAsync(id, member.Name).ConfigureAwait(false);
                    }
                })));
            await Task.WhenAll(changes).ConfigureAwait(false);
            var list = await this._guilds.GetGuildListAsync(id).ConfigureAwait(false);
            lock (result.Guilds)
            {
                result.Guilds.Add($"{name} {rounds * (rounds + 1) / 2}: {string.Join(", ", list.OrderBy(m => m.PlayerName, StringComparer.Ordinal).Select(m => $"{m.PlayerName} {(byte)m.PlayerPosition}"))}");
            }
        }))).ConfigureAwait(false);
    }

    private IPlayerContext CreateContext() => this._provider.CreateNewPlayerContext(this._gameContext.Configuration);

    /// <summary>What happened in the game, for the comparison with the databases.</summary>
    private sealed class PlayResult
    {
        public ConcurrentDictionary<string, int> Earned { get; } = new();

        public ConcurrentDictionary<string, int> Paid { get; } = new();

        public ConcurrentDictionary<string, int> Shop { get; } = new();

        public ConcurrentDictionary<string, int> Trades { get; } = new();

        public List<string> Guilds { get; } = [];

        public Dictionary<string, bool> Saved { get; } = [];

        public Dictionary<string, int> Money { get; } = [];

        public Dictionary<string, Guid[]> Items { get; } = [];

        public List<string> Errors { get; } = [];

        public int Upkeeps { get; set; }

        public static void Add(ConcurrentDictionary<string, int> counts, string key, int amount) => counts.AddOrUpdate(key, amount, (_, old) => old + amount);
    }

    /// <summary>Keeps the errors which the game logs.</summary>
    private sealed class ErrorLog : ILoggerFactory, ILogger
    {
        public ConcurrentQueue<string> Errors { get; } = new();

        public void AddProvider(ILoggerProvider provider)
        {
        }

        public ILogger CreateLogger(string categoryName) => this;

        public void Dispose()
        {
        }

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Error;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (this.IsEnabled(logLevel))
            {
                this.Errors.Enqueue($"{formatter(state, exception)} {exception}");
            }
        }
    }

    private sealed class OneDatabaseSettingProvider(string connectionString) : IDatabaseConnectionSettingProvider
    {
        public Task? Initialization => null;

        public Task InitializeAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public ConnectionSetting GetConnectionSetting<TContextType>()
            where TContextType : DbContext
            => this.GetConnectionSetting(typeof(TContextType));

        public ConnectionSetting GetConnectionSetting(Type contextType)
            => new() { ContextTypeName = contextType.FullName, ConnectionString = connectionString, DatabaseEngine = DatabaseEngine.Npgsql };
    }
}
