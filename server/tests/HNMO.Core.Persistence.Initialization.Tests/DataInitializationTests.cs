// <copyright file="DataInitializationTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.MuHelper;
using HNMO.GameLogic.PlayerActions.ItemConsumeActions;
using HNMO.GameLogic.PlayerShopCurrencies;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.CharacterCreated;
using HNMO.GameLogic.PlugIns.ChatCommands;
using HNMO.GameLogic.PlugIns.PeriodicTasks;
using HNMO.GameServer.MessageHandler;
using HNMO.Network;
using HNMO.Persistence.InMemory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>Tests for the first data of the versions.</summary>
[TestFixture]
public class DataInitializationTests
{
    private InMemoryPersistenceContextProvider _provider = null!;
    private TestContent _content = null!;

    /// <summary>Makes an empty database.</summary>
    [SetUp]
    public void SetUp()
    {
        this._provider = new();
        this._content = new();
    }

    /// <summary>The key, the caption and the identifier of each version are fixed.</summary>
    [Test]
    public void VersionsAreFixed()
    {
        var season = new SeasonSixDataInitialization(this._provider, this._content, NullLoggerFactory.Instance);
        var classic = new ClassicDataInitialization(this._provider, this._content, NullLoggerFactory.Instance);
        Assert.Multiple(() =>
        {
            Assert.That(season.Key, Is.EqualTo("season6"));
            Assert.That(season.Caption, Is.EqualTo("1.04d - Season 6 Episode 3"));
            Assert.That(season.GetType().GUID, Is.EqualTo(new Guid("9C21C359-F192-4AF5-8C05-1AC4AFD10897")));
            Assert.That(classic.Key, Is.EqualTo("0.97d"));
            Assert.That(classic.Caption, Is.EqualTo("0.97d - Classic"));
            Assert.That(classic.GetType().GUID, Is.EqualTo(new Guid("7D97D04C-6B4C-429E-9120-7A4F2B8C097D")));
        });
    }

    /// <summary>A wrong serial isn't stored, because no client could connect then.</summary>
    [Test]
    public void WrongSerialIsAnError()
        => Assert.That(() => new SeasonSixDataInitialization(this._provider, this._content, NullLoggerFactory.Instance).CreateInitialDataAsync(1, false), Throws.InvalidOperationException);

    /// <summary>Everything happens in a fixed order.</summary>
    /// <param name="classic">Whether it's Classic.</param>
    /// <param name="accounts">Whether there are accounts for tests.</param>
    /// <returns>The task.</returns>
    [TestCase(false, false)]
    [TestCase(false, true)]
    [TestCase(true, true)]
    public async Task OrderOfTheStepsAsync(bool classic, bool accounts)
    {
        await this.InitializeAsync(classic, accounts: accounts).ConfigureAwait(false);
        string[] expected = classic
            ? ["save", "add classic=True level=400", "versions level=350 maps=3", "profiles items=6", "save", "safezones changes=3", "accounts plugins=0", "plugins True", "save"]
            : ["save", "add classic=False level=400", "versions level=400 maps=3", "profiles items=7", "save", "safezones changes=3", "accounts plugins=0", "plugins True", "save"];
        Assert.That(this._content.Calls, Is.EqualTo(expected.Where(x => accounts || !x.StartsWith("accounts", StringComparison.Ordinal))));
    }

    /// <summary>The accounts for tests of guilds come only together with the other ones, and only if they are wanted.</summary>
    /// <param name="accounts">Whether there are the other ones.</param>
    /// <param name="social">Whether these are wanted.</param>
    /// <returns>The task.</returns>
    [Test]
    public async Task SocialTestAccountsAsync([Values] bool accounts, [Values] bool social)
    {
        var content = new TestContent();
        await new SeasonSix(this._provider, content, NullLoggerFactory.Instance) { CreateSocialTestAccounts = social }.CreateInitialDataAsync(1, accounts).ConfigureAwait(false);
        Assert.That(content.Calls.Where(x => x.Contains("accounts", StringComparison.Ordinal)), Is.EqualTo(!accounts ? [] : social ? ["accounts plugins=0", "social accounts"] : new[] { "accounts plugins=0" }));
    }

    /// <summary>Classic switches off what is newer or unknown, but not in a content which is finished.</summary>
    /// <param name="isFinished">Whether the content is finished.</param>
    /// <returns>The task.</returns>
    [Test]
    public async Task FinishedContentStaysAsync([Values] bool isFinished)
    {
        await new Classic(this._provider, new TestContent { IsFinished = isFinished }, NullLoggerFactory.Instance).CreateInitialDataAsync(1, false).ConfigureAwait(false);
        using var context = this._provider.CreateNewContext();
        var configuration = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();
        Assert.That((configuration.Monsters.Single(x => x.Number == 531).IsActive, configuration.Items.Single(x => x.Number == 37).IsActive), Is.EqualTo((isFinished, isFinished)));
        Assert.That(configuration.MaximumMasterLevel, Is.Zero);
    }

    /// <summary>Season 9 has more master levels. The other realms with this version don't.</summary>
    /// <param name="realm">The realm.</param>
    /// <param name="expected">The highest master level.</param>
    /// <returns>The task.</returns>
    [TestCase("s6", 200)]
    [TestCase("arena", 200)]
    [TestCase("s9", 330)]
    public async Task MasterLevelOfTheRealmAsync(string realm, int expected)
    {
        await new SeasonSix(this._provider, this._content, NullLoggerFactory.Instance) { Realm = realm }.CreateInitialDataAsync(1, false).ConfigureAwait(false);
        using var context = this._provider.CreateNewContext();
        Assert.That((await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single().MaximumMasterLevel, Is.EqualTo(expected));
    }

    /// <summary>Checks the servers of a new database of Season 6.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ServersOfSeasonSixAsync()
    {
        await this.InitializeAsync(false, 3).ConfigureAwait(false);

        var clients = await this.GetAsync<GameClientDefinition>().ConfigureAwait(false);
        var connect = (await this.GetAsync<ConnectServerDefinition>().ConfigureAwait(false)).OrderBy(x => x.ServerId).ToList();
        var servers = (await this.GetAsync<GameServerDefinition>().ConfigureAwait(false)).OrderBy(x => x.ServerID).ToList();
        var chat = (await this.GetAsync<ChatServerDefinition>().ConfigureAwait(false)).Single();
        var configuration = (await this.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();
        Assert.Multiple(() =>
        {
            Assert.That(configuration.GetId(), Is.EqualTo(SeedIds.Create<GameConfiguration>(1)));
            Assert.That(clients.Select(x => (x.Season, x.Episode, x.Description, Encoding.ASCII.GetString(x.Version!))), Is.EquivalentTo(new[] { (6, 3, "HNMO (classic client)", "10404"), (106, 3, "HNMO", "20404") }));
            Assert.That(clients.Select(x => x.Serial), Is.All.EqualTo(TestContent.Serial));
            Assert.That(clients.Select(x => x.Language.ToString()), Is.All.EqualTo("English"));
            Assert.That(clients.Select(x => x.GetId()), Is.EquivalentTo(new[] { SeedIds.Create<GameClientDefinition>(0x104D), SeedIds.Create<GameClientDefinition>(0x204D) }));

            Assert.That(connect.Select(x => (x.ServerId, x.ClientListenerPort, x.Client!.Season)), Is.EqualTo(new[] { (0, 44405, 6), (1, 44406, 106) }));
            Assert.That(connect.Select(x => x.Description), Is.EqualTo(new[] { "Classic Windows client (port 44405)", "Web game (port 44406)" }));
            Assert.That(connect.Select(x => x.MaxConnections), Is.All.EqualTo(10000));
            Assert.That(connect[1].GetId(), Is.EqualTo(new Guid("00000006-006a-0003-0000-000000000000")));

            Assert.That(servers.Select(x => x.Description), Is.EqualTo(new[] { "Server 0", "Server 1", "Server 2" }));
            Assert.That(servers.Select(x => x.ExperienceRate), Is.All.EqualTo(1));
            Assert.That(servers.Select(x => x.GameConfiguration), Is.All.SameAs(configuration));
            Assert.That(servers.Select(x => x.ServerConfiguration), Is.All.SameAs(servers[0].ServerConfiguration).And.All.Not.Null);
            Assert.That(servers[0].ServerConfiguration!.MaximumPlayers, Is.EqualTo(1000));
            Assert.That(servers[0].ServerConfiguration!.GetId(), Is.EqualTo(SeedIds.Create<GameServerConfiguration>(0)));
            Assert.That(servers[0].ServerConfiguration!.Maps, Has.Count.EqualTo(3));
            Assert.That(servers.SelectMany(x => x.Endpoints).Select(x => (x.NetworkPort, x.Client!.Season)), Is.EqualTo(new[] { (45901, 6), (45902, 106), (45903, 6), (45904, 106), (45905, 6), (45906, 106) }));
            Assert.That(servers[2].Endpoints.Last().GetId(), Is.EqualTo(new Guid("00000005-0002-0001-0000-000000000000")));

            Assert.That((chat.ServerId, chat.Description, chat.GetId()), Is.EqualTo((0, "Chat Server", SeedIds.Create<ChatServerDefinition>(0))));
            Assert.That(chat.Endpoints.Single().NetworkPort, Is.EqualTo(45980));
            Assert.That(chat.Endpoints.Single().Client!.Season, Is.EqualTo(6));
            Assert.That(chat.Endpoints.Single().GetId(), Is.EqualTo(SeedIds.Create<ChatServerEndpoint>(0)));
            Assert.That(configuration.Maps.Select(x => x.SafezoneMap), Is.All.SameAs(configuration.Maps.First()));
        });
    }

    /// <summary>The chat server takes the client of Season 6, else the web game, else the oldest one from Season 6 on, else the oldest.</summary>
    /// <param name="clients">The season and episode of each client.</param>
    /// <param name="expected">The number of the selected one.</param>
    /// <returns>The task.</returns>
    [TestCase("0.97 9.1 106.3 6.3", 3)]
    [TestCase("0.97 6.2 106.2 106.3", 3)]
    [TestCase("0.97 6.2 106.2 9.1", 1)]
    [TestCase("0.97 5.3 7.0 6.0", 3)]
    [TestCase("0.97 5.3", 0)]
    public async Task ClientOfTheChatServerAsync(string clients, int expected)
    {
        var profiles = clients.Split(' ').Select((x, i) => new GameClientProfile((short)i, byte.Parse(x.Split('.')[0]), byte.Parse(x.Split('.')[1]), ClientLanguage.English, "10404", TestContent.SerialHash, x));
        await new SeasonSix(this._provider, this._content, NullLoggerFactory.Instance) { Profiles = [.. profiles] }.CreateInitialDataAsync(1, false).ConfigureAwait(false);
        var chat = (await this.GetAsync<ChatServerDefinition>().ConfigureAwait(false)).Single();
        Assert.That(chat.Endpoints.Single().Client!.Description, Is.EqualTo(clients.Split(' ')[expected]));
    }

    /// <summary>Checks what is different in Classic.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ClassicAsync()
    {
        await this.InitializeAsync(true).ConfigureAwait(false);
        var configuration = (await this.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();
        var connect = (await this.GetAsync<ConnectServerDefinition>().ConfigureAwait(false)).OrderBy(x => x.ServerId).ToList();
        var servers = await this.GetAsync<GameServerConfiguration>().ConfigureAwait(false);
        var chat = (await this.GetAsync<ChatServerDefinition>().ConfigureAwait(false)).Single();
        var state = (await this.GetAsync<ConfigurationUpdateState>().ConfigureAwait(false)).Single();
        Assert.Multiple(() =>
        {
            Assert.That((configuration.MaximumLevel, configuration.MaximumMasterLevel, configuration.MasterExperienceRate, configuration.MinimumMonsterLevelForMasterExperience), Is.EqualTo((350, 0, 0f, 255)));
            Assert.That(configuration.Maps.Where(x => x.IsActive).Select(x => x.Number), Is.EqualTo(new[] { 0, 2 }));
            Assert.That(servers.Single().Maps, Has.Count.EqualTo(3));
            Assert.That(connect.Select(x => (x.Client!.Season, x.Client.Episode, x.Client.Description, x.ClientListenerPort)), Is.EqualTo(new[] { (0, 97, "Version 0.97d Client", 44405), (106, 3, "HNMO (Classic 0.97d)", 44406) }));
            Assert.That(chat.Endpoints.Single().Client!.Season, Is.EqualTo(106));
            Assert.That(state.InitializationKey, Is.EqualTo("0.97d"));
        });
    }

    /// <summary>A new database runs the updates of its version, or notes that it has them.</summary>
    /// <param name="classic">Whether it's Classic.</param>
    /// <param name="expected">The note of the update.</param>
    /// <returns>The task.</returns>
    [TestCase(false, "0c40d2a2-96be-4703-be10-d0f6a0c2a8c2 2 There were settings: True")]
    [TestCase(true, "0c40d2a2-96be-4703-be10-d0f6a0c2a8c3 1 Included")]
    public async Task UpdatesAsync(bool classic, string expected)
    {
        await this.InitializeAsync(classic).ConfigureAwait(false);
        var notes = await this.GetAsync<ConfigurationUpdate>().ConfigureAwait(false);
        Assert.That(notes.Select(x => $"{x.Key} {x.Version} {x.Description}"), Is.EqualTo(new[] { expected }));
        Assert.That(notes.Single().InstalledAt, Is.Not.Null);
    }

    /// <summary>There is one configuration of the system. An existing one stays as it is.</summary>
    /// <param name="exists">Whether there is one already.</param>
    /// <returns>The task.</returns>
    [TestCase(false)]
    [TestCase(true)]
    public async Task SystemConfigurationAsync(bool exists)
    {
        if (exists)
        {
            using var context = this._provider.CreateNewContext();
            context.CreateNew<SystemConfiguration>().TimeZoneId = "Australia/Sydney";
            await context.SaveChangesAsync().ConfigureAwait(false);
        }

        await this.InitializeAsync(false).ConfigureAwait(false);
        var system = (await this.GetAsync<SystemConfiguration>().ConfigureAwait(false)).Single();
        Assert.Multiple(() =>
        {
            Assert.That(system.TimeZoneId, exists ? Is.EqualTo("Australia/Sydney") : Is.Null);
            Assert.That(system.AutoStart, Is.EqualTo(!exists));
            Assert.That(system.AutoUpdateSchema, Is.EqualTo(!exists));
            Assert.That(system.ReadConsoleInput, Is.False);
            Assert.That(system.IpResolver, Is.EqualTo(exists ? IpResolverType.Auto : IpResolverType.Custom));
            Assert.That(system.IpResolverParameter, Is.EqualTo(exists ? null : "192.0.2.1"));
            Assert.That(system.GetId() == SeedIds.Create<SystemConfiguration>(0), Is.EqualTo(!exists));
        });
    }

    /// <summary>Every plug-in has settings. The ones which have to be chosen by the host are switched off.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task PlugInsOfSeasonSixAsync()
    {
        await this.InitializeAsync(false).ConfigureAwait(false);
        var configuration = (await this.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();
        var settings = configuration.PlugInConfigurations.ToDictionary(x => x.TypeId);
        Type[] types = [.. PlugInManager.DiscoverPlugInTypes(typeof(CashShopFeaturePlugIn).Assembly), .. PlugInManager.DiscoverPlugInTypes(typeof(CharacterMoveBaseHandlerPlugIn).Assembly), typeof(SeasonSixDataInitialization)];
        Assert.Multiple(() =>
        {
            Assert.That(settings.Keys, Is.SupersetOf(types.Select(x => x.GUID)));
            Assert.That(configuration.PlugInConfigurations.Select(x => x.GetId()), Is.EqualTo(configuration.PlugInConfigurations.Select(x => x.TypeId)));
            Assert.That(
                types.Where(x => !settings[x.GUID].IsActive),
                Is.EquivalentTo(types.Where(x => x.IsAssignableTo(typeof(IDisabledByDefault)) || x.IsAssignableTo(typeof(CharacterMoveBaseHandlerPlugIn)))));
            Assert.That(types.Where(x => x.IsAssignableTo(typeof(CharacterMoveBaseHandlerPlugIn))), Is.Not.Empty);
            Assert.That(
                types.Where(x => settings[x.GUID].CustomConfiguration is not null),
                Is.EquivalentTo(types.Where(x => x.IsAssignableTo(typeof(ISupportDefaultCustomConfiguration)))));
        });
    }

    /// <summary>Some plug-ins get objects of the new configuration. The server can read them.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task PlugInsWithObjectsAsync()
    {
        await this.InitializeAsync(false).ConfigureAwait(false);
        var configuration = (await this.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();
        using var source = new GameConfigurationDataSource(NullLogger<GameConfigurationDataSource>.Instance, this._provider);
        await source.GetOwnerAsync().ConfigureAwait(false);
        var bless = Read<BlessJewelConsumeHandlerPlugInConfiguration>(typeof(BlessJewelConsumeHandlerPlugIn));
        var currencies = Read<PlayerShopCurrenciesConfiguration>(typeof(PlayerShopCurrenciesFeaturePlugIn));
        var doppelganger = Read<DoppelgangerEventDefinition>(typeof(DoppelgangerFeaturePlugIn));
        Assert.Multiple(() =>
        {
            Assert.That(bless.RepairTargetItems.Select(x => (x.Group, x.Number)), Is.EqualTo(new[] { (13, 37) }));
            Assert.That((bless.MinimumLevel, bless.MaximumLevel, bless.SuccessRatePercentage, bless.SuccessRateBonusWithLuckPercentage), Is.EqualTo((0, 5, 100, 0)));
            Assert.That(currencies.PriceItems.Select(x => (x.Group, x.Number)), Is.EqualTo(new[] { (14, 13), (14, 14), (12, 15), (14, 22), (14, 16) }));
            Assert.That(doppelganger.IceWalker, Is.SameAs(configuration.Monsters.Single(x => x.Number == 531)));
        });

        T Read<T>(Type type)
            where T : class
            => configuration.PlugInConfigurations.Single(x => x.TypeId == type.GUID).GetConfiguration<T>(new ByDataSourceReferenceHandler(source))!;
    }

    /// <summary>Each version has the base groups of drops, and the Arena Herald isn't there in Classic.</summary>
    /// <param name="classic">Whether it's Classic.</param>
    /// <returns>The task.</returns>
    [TestCase(false)]
    [TestCase(true)]
    public async Task BaseContentAsync(bool classic)
    {
        await this.InitializeAsync(classic).ConfigureAwait(false);
        var configuration = (await this.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();
        Assert.That(configuration.DropItemGroups, Has.Count.EqualTo(3));
        Assert.That(configuration.Maps.Select(x => x.DropItemGroups.Count), Is.All.EqualTo(3));
        Assert.That(configuration.Monsters.Single(x => x.Number == BaseContent.ArenaHeraldNumber).IsActive, Is.EqualTo(!classic));
    }

    /// <summary>In Classic, the plug-ins for later things are switched off, and the helper, too.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task PlugInsOfClassicAsync()
    {
        await this.InitializeAsync(false).ConfigureAwait(false);
        var usual = (await this.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single().PlugInConfigurations.ToDictionary(x => x.TypeId);
        this._provider = new();
        await this.InitializeAsync(true).ConfigureAwait(false);
        var classic = (await this.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single().PlugInConfigurations.ToDictionary(x => x.TypeId);

        Type[] later =
        [
            typeof(CashShopFeaturePlugIn), typeof(CrywolfPlugIn), typeof(DoppelgangerFeaturePlugIn), typeof(ImperialGuardianFeaturePlugIn), typeof(KanturuStartPlugIn), typeof(RaklionPlugIn),
            typeof(GensFeaturePlugIn), typeof(GensBattleZonePlugIn), typeof(GensMembershipPlugIn), typeof(GensRankingPlugIn), typeof(GensRelationshipRulesPlugIn), typeof(OfflineLevelingChatCommandPlugIn),
            typeof(AddManaRaysForMagicGladiator),
        ];
        using var source = new GameConfigurationDataSource(NullLogger<GameConfigurationDataSource>.Instance, this._provider);
        await source.GetOwnerAsync().ConfigureAwait(false);
        var references = new ByDataSourceReferenceHandler(source);
        var helper = classic[typeof(MuHelperFeaturePlugIn).GUID].GetConfiguration<MuHelperConfiguration>(references)!;
        var usualHelper = usual[typeof(MuHelperFeaturePlugIn).GUID].GetConfiguration<MuHelperConfiguration>(references)!;
        Assert.Multiple(() =>
        {
            Assert.That(later.Select(x => classic[x.GUID].IsActive), Has.None.True);
            Assert.That(usual.Values.Where(x => x.IsActive && !classic[x.TypeId].IsActive).Select(x => x.TypeId), Is.SubsetOf(later.Select(x => x.GUID)).And.Not.Empty);
            Assert.That(classic.Values.Where(x => x.IsActive && !usual[x.TypeId].IsActive), Is.Empty);
            Assert.That((helper.Enabled, helper.MaxLevel), Is.EqualTo((false, 350)));
            Assert.That((helper.PayInterval, helper.StageInterval, helper.MinLevel), Is.EqualTo((usualHelper.PayInterval, usualHelper.StageInterval, usualHelper.MinLevel)));
            Assert.That(classic[typeof(MuHelperFeaturePlugIn).GUID].IsActive, Is.EqualTo(usual[typeof(MuHelperFeaturePlugIn).GUID].IsActive));
        });
    }

    private async Task<List<T>> GetAsync<T>()
        where T : class
    {
        using var context = this._provider.CreateNewContext();
        return [.. await context.GetAsync<T>().ConfigureAwait(false)];
    }

    private Task InitializeAsync(bool classic, byte servers = 1, bool accounts = false)
    {
        var provider = SaveRecorder.Create<IPersistenceContextProvider>(this._provider, this._content.Calls);
        DataInitializationBase initialization = classic ? new Classic(provider, this._content, NullLoggerFactory.Instance) : new SeasonSix(provider, this._content, NullLoggerFactory.Instance);
        initialization.IpResolver = IpResolverType.Custom;
        initialization.IpResolverParameter = "192.0.2.1";
        return initialization.CreateInitialDataAsync(servers, accounts);
    }

    private sealed class SeasonSix(IPersistenceContextProvider contextProvider, IGameContent content, ILoggerFactory loggerFactory) : SeasonSixDataInitialization(contextProvider, content, loggerFactory)
    {
        public IReadOnlyList<GameClientProfile>? Profiles { get; init; }

        protected override IReadOnlyList<GameClientProfile> Clients => this.Profiles ?? [.. base.Clients.Reverse().Select(x => x with { SerialHash = TestContent.SerialHash })];
    }

    private sealed class Classic(IPersistenceContextProvider contextProvider, IGameContent content, ILoggerFactory loggerFactory) : ClassicDataInitialization(contextProvider, content, loggerFactory)
    {
        protected override IReadOnlyList<GameClientProfile> Clients => [.. base.Clients.Select(x => x with { SerialHash = TestContent.SerialHash })];
    }
}
