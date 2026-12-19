// <copyright file="NameRulesTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.ComponentModel.DataAnnotations;
using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlayerActions.Character;
using HNMO.GameLogic.PlayerActions.Guild;
using HNMO.GameLogic.PlugIns.BannedWords;
using HNMO.GameLogic.Views.Character;
using HNMO.GameLogic.Views.Login;
using HNMO.GameServer;
using HNMO.GuildServer;
using HNMO.Interfaces;
using HNMO.Persistence.InMemory;
using HNMO.Persistence.Initialization.Updates;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

/// <summary>
/// Failing-first tests for reserved word match modes, typed-case boundaries,
/// substring-only repeat-collapse, default plugin activation, case-insensitive lookups,
/// and existing-account login compatibility.
/// </summary>
[TestFixture]
public class NameRulesTests
{
    private readonly List<GameServerContext> _contexts = [];

    /// <summary>Disposes any created game server contexts.</summary>
    /// <returns>The async task.</returns>
    [TearDown]
    public async Task TearDownAsync()
    {
        foreach (var context in this._contexts)
        {
            await context.DisposeAsync().ConfigureAwait(false);
        }

        this._contexts.Clear();
    }

    /// <summary>All 9 Substring reserved words match standalone and embedded variants by default.</summary>
    /// <param name="candidate">Candidate name.</param>
    [TestCase("administrator")]
    [TestCase("xadministratorx")]
    [TestCase("gamemaster")]
    [TestCase("bestgamemaster")]
    [TestCase("moderator")]
    [TestCase("promoderator")]
    [TestCase("developer")]
    [TestCase("thedeveloper1")]
    [TestCase("henryn")]
    [TestCase("HenrynTeam")]
    [TestCase("hnmo")]
    [TestCase("MyHnmo")]
    [TestCase("quantrivien")]
    [TestCase("RealQuanTriVien")]
    [TestCase("nhanvien")]
    [TestCase("NhanVien01")]
    [TestCase("official")]
    [TestCase("OfficialNews")]
    public void DefaultSubstringReservedWords_MatchStandaloneAndEmbedded(string candidate)
    {
        var cfg = new BannedWordsConfiguration();

        var result = BannedWordsEngine.EvaluateName(candidate, cfg);

        Assert.That(result.IsMatched, Is.True, candidate);
    }

    /// <summary>All 13 WholeOrPrefix reserved words match standalone variants by default.</summary>
    /// <param name="candidate">Candidate name.</param>
    [TestCase("gm")]
    [TestCase("GM")]
    [TestCase("mod")]
    [TestCase("Mod")]
    [TestCase("dev")]
    [TestCase("sys")]
    [TestCase("host")]
    [TestCase("admin")]
    [TestCase("staff")]
    [TestCase("owner")]
    [TestCase("server")]
    [TestCase("system")]
    [TestCase("support")]
    [TestCase("hotro")]
    [TestCase("quantri")]
    public void DefaultWholeOrPrefixReservedWords_MatchStandalone(string candidate)
    {
        var cfg = new BannedWordsConfiguration();

        var result = BannedWordsEngine.EvaluateName(candidate, cfg);

        Assert.That(result.IsMatched, Is.True, candidate);
    }

    /// <summary>WholeOrPrefix uses Main's exact typed-case boundary rule without blocking innocent names.</summary>
    /// <param name="candidate">Candidate name as typed.</param>
    /// <param name="expectedBlocked">True when blocked, false when allowed.</param>
    [TestCase("HostHN", true)]
    [TestCase("DevOne", true)]
    [TestCase("ModVN", true)]
    [TestCase("GM01", true)]
    [TestCase("Admin_1", true)]
    [TestCase("GM_Alex", true)]
    [TestCase("Admin01", true)]
    [TestCase("MyHnmo", true)]
    [TestCase("Henrryn", true)]
    [TestCase("SysAdmin", true)]
    [TestCase("Staff01", true)]
    [TestCase("Owner_1", true)]
    [TestCase("ServerVN", true)]
    [TestCase("System99", true)]
    [TestCase("Support_1", true)]
    [TestCase("HoTro01", true)]
    [TestCase("QuanTri1", true)]
    [TestCase("GmAlex", true)]
    [TestCase("Hostel", false)]
    [TestCase("Devon", false)]
    [TestCase("Devil", false)]
    [TestCase("Model", false)]
    [TestCase("MODEL", false)]
    [TestCase("hostel", false)]
    [TestCase("Modric", false)]
    [TestCase("Systema", false)]
    [TestCase("Sigma", false)]
    [TestCase("Ogma", false)]
    [TestCase("Serverus", false)]
    [TestCase("HOSTEL", false)]
    [TestCase("MODRIC", false)]
    public void WholeOrPrefix_RespectsTypedCaseBoundaryRule(string candidate, bool expectedBlocked)
    {
        var cfg = new BannedWordsConfiguration();

        var result = BannedWordsEngine.EvaluateName(candidate, cfg);

        Assert.That(result.IsMatched, Is.EqualTo(expectedBlocked), candidate);
    }

    /// <summary>Repeat-collapse applies only to Substring entries, leaving WholeOrPrefix repeated-letter names allowed.</summary>
    /// <param name="candidate">Candidate name.</param>
    /// <param name="expectedBlocked">True when blocked, false when allowed.</param>
    [TestCase("hhhnmo", true)]
    [TestCase("heeenryn", true)]
    [TestCase("developper", true)]
    [TestCase("aadministrator", true)]
    [TestCase("quaaantrivien", true)]
    [TestCase("nhaaanvien", true)]
    [TestCase("oofffiicciall", true)]
    [TestCase("Aaadmin", false)]
    [TestCase("Hoost", false)]
    [TestCase("Moody", false)]
    [TestCase("Moodle", false)]
    [TestCase("Deev", false)]
    [TestCase("Syys", false)]
    [TestCase("Gmm", false)]
    public void RepeatCollapse_AppliesOnlyToSubstringEntries(string candidate, bool expectedBlocked)
    {
        var cfg = new BannedWordsConfiguration();

        var result = BannedWordsEngine.EvaluateName(candidate, cfg);

        Assert.That(result.IsMatched, Is.EqualTo(expectedBlocked), candidate);
    }

    /// <summary>BannedWordsPlugIn is enabled by default on fresh plugin initialization.</summary>
    [Test]
    public void BannedWordsPlugIn_IsActiveByDefault()
    {
        Assert.That(typeof(IDisabledByDefault).IsAssignableFrom(typeof(BannedWordsPlugIn)), Is.False);
    }

    /// <summary>CreateCharacterAction enforces default reserved words even without explicit plugin activation, and allows safe names.</summary>
    /// <returns>The async task.</returns>
    [Test]
    public async Task CreateCharacterAction_EnforcesDefaultReservedWordsAndRespectsCustomRegexAsync()
    {
        var provider = new InMemoryPersistenceContextProvider();
        using var setup = provider.CreateNewContext();
        var gameConfig = setup.CreateNew<GameConfiguration>();
        gameConfig.CharacterNameRegex = "^[a-zA-Z0-9]{3,10}$";
        gameConfig.MaximumCharactersPerAccount = 5;
        gameConfig.RecoveryInterval = int.MaxValue;
        var map = setup.CreateNew<GameMapDefinition>();
        map.Number = 0;
        map.TerrainData = new byte[ushort.MaxValue + 3];
        var gate = setup.CreateNew<ExitGate>();
        gate.IsSpawnGate = true;
        gate.X1 = 125;
        gate.Y1 = 125;
        gate.X2 = 125;
        gate.Y2 = 125;
        gate.Map = map;
        map.ExitGates.Add(gate);
        gameConfig.Maps.Add(map);

        var dk = setup.CreateNew<CharacterClass>();
        dk.Number = 16;
        dk.CanGetCreated = true;
        dk.HomeMap = map;
        gameConfig.CharacterClasses.Add(dk);
        await setup.SaveChangesAsync().ConfigureAwait(false);

        using var playerCtx = provider.CreateNewPlayerContext(gameConfig);
        var account = playerCtx.CreateNew<Account>();
        account.LoginName = "CleanAcc";
        await playerCtx.SaveChangesAsync().ConfigureAwait(false);

        var plugInManager = new PlugInManager(Array.Empty<PlugInConfiguration>(), NullLoggerFactory.Instance, null, null);
        plugInManager.DiscoverAndRegisterPlugInsOf<IFeaturePlugIn>();
        var gameContext = CreateGameContext(gameConfig, provider, plugInManager);
        var player = new TestActionPlayer(gameContext) { Account = account };
        await player.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.Authenticated).ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.CharacterSelection).ConfigureAwait(false);

        var createAction = new CreateCharacterAction();
        await createAction.CreateCharacterAsync(player, "HostHN", dk.Number).ConfigureAwait(false);
        await createAction.CreateCharacterAsync(player, "MyHnmo", dk.Number).ConfigureAwait(false);
        await createAction.CreateCharacterAsync(player, "heeenryn", dk.Number).ConfigureAwait(false);
        Assert.That(account.Characters, Is.Empty);

        await createAction.CreateCharacterAsync(player, "Hostel", dk.Number).ConfigureAwait(false);
        await createAction.CreateCharacterAsync(player, "Moody", dk.Number).ConfigureAwait(false);
        Assert.That(account.Characters.Select(c => c.Name), Is.EquivalentTo(new[] { "Hostel", "Moody" }));

        // GameConfiguration.CharacterNameRegex remains host-configurable (e.g. allowing underscore or Unicode while still enforcing BannedWords).
        gameConfig.CharacterNameRegex = "^[a-zA-Z0-9_]{3,12}$";
        await createAction.CreateCharacterAsync(player, "Admin_1", dk.Number).ConfigureAwait(false);
        await createAction.CreateCharacterAsync(player, "Hero_01", dk.Number).ConfigureAwait(false);
        Assert.That(account.Characters.Select(c => c.Name), Is.EquivalentTo(new[] { "Hostel", "Moody", "Hero_01" }));
    }

    /// <summary>GuildCreateAction blocks default reserved guild names and allows innocent names.</summary>
    /// <returns>The async task.</returns>
    [Test]
    public async Task GuildCreateAction_EnforcesDefaultReservedWordsAndCaseInsensitiveUniquenessAsync()
    {
        var provider = new InMemoryPersistenceContextProvider();
        using var setup = provider.CreateNewContext();
        var gameConfig = setup.CreateNew<GameConfiguration>();
        gameConfig.RecoveryInterval = int.MaxValue;
        var map = setup.CreateNew<GameMapDefinition>();
        map.Number = 0;
        map.TerrainData = new byte[ushort.MaxValue + 3];
        gameConfig.Maps.Add(map);
        var levelAttr = setup.CreateNew<AttributeDefinition>(Stats.Level.Id, Stats.Level.Designation, string.Empty);
        var dk = setup.CreateNew<CharacterClass>();
        dk.Number = 16;
        dk.HomeMap = map;
        var levelAttrDef = setup.CreateNew<StatAttributeDefinition>();
        levelAttrDef.Attribute = levelAttr;
        levelAttrDef.BaseValue = 150;
        dk.StatAttributes.Add(levelAttrDef);
        gameConfig.CharacterClasses.Add(dk);
        await setup.SaveChangesAsync().ConfigureAwait(false);

        var plugInManager = new PlugInManager(Array.Empty<PlugInConfiguration>(), NullLoggerFactory.Instance, null, null);
        plugInManager.DiscoverAndRegisterPlugInsOf<IFeaturePlugIn>();

        var gameServers = new Dictionary<int, IGameServer>();
        var mockGameServer = new Mock<IGameServer>();
        var guildServer = new GuildServer(new GuildChangeToGameServerPublisher(gameServers), provider, NullLogger<GuildServer>.Instance);
        var mapInitializer = new MapInitializer(gameConfig, NullLogger<MapInitializer>.Instance, NullDropGenerator.Instance, null);
        var serverConfig = setup.CreateNew<GameServerConfiguration>();
        serverConfig.MaximumPlayers = 10;
        var serverDef = setup.CreateNew<GameServerDefinition>();
        serverDef.GameConfiguration = gameConfig;
        serverDef.ServerConfiguration = serverConfig;
        var serverContext = new GameServerContext(
            serverDef,
            guildServer,
            Mock.Of<IEventPublisher>(),
            Mock.Of<ILoginServer>(),
            Mock.Of<IFriendServer>(),
            provider,
            mapInitializer,
            NullLoggerFactory.Instance,
            plugInManager,
            NullDropGenerator.Instance,
            new ConfigurationChangeMediator());
        mapInitializer.PlugInManager = serverContext.PlugInManager;
        mapInitializer.PathFinderPool = serverContext.PathFinderPool;
        this._contexts.Add(serverContext);

        var player = new TestActionPlayer(serverContext);
        mockGameServer.Setup(gs => gs.AssignGuildToPlayerAsync(It.IsAny<string>(), It.IsAny<GuildMemberStatus>()))
            .Callback((string _, GuildMemberStatus status) => player.GuildStatus = status);
        gameServers[0] = mockGameServer.Object;
        var ch = PlayerTestHelper.CreateCharacter(serverContext, Guid.NewGuid());
        ch.Id = Guid.NewGuid();
        ch.Name = "GuildLead";
        ch.Attributes.First(a => a.Definition == levelAttr).Value = 150;
        await PlayerTestHelper.EnterWorldAsync(player, ch).ConfigureAwait(false);

        var action = new GuildCreateAction();
        await action.CreateGuildAsync(player, "Admin_1", new byte[16]).ConfigureAwait(false);
        await action.CreateGuildAsync(player, "MyHnmo", new byte[16]).ConfigureAwait(false);
        Assert.That(player.GuildStatus, Is.Null);
        Assert.That(await guildServer.GuildExistsAsync("Admin_1").ConfigureAwait(false), Is.False);
        Assert.That(await guildServer.GuildExistsAsync("MyHnmo").ConfigureAwait(false), Is.False);

        await action.CreateGuildAsync(player, "Dragons", new byte[16]).ConfigureAwait(false);
        Assert.That(player.GuildStatus, Is.Not.Null);
        Assert.That(await guildServer.GuildExistsAsync("dragons").ConfigureAwait(false), Is.True);
    }

    /// <summary>Existing accounts and characters with reserved names keep logging in cleanly while new reserved names are rejected.</summary>
    /// <returns>The async task.</returns>
    [Test]
    public async Task ExistingReservedAccountAndCharacter_LogInCleanlyWhileNewOnesAreRejectedAsync()
    {
        var provider = new InMemoryPersistenceContextProvider();
        using var setup = provider.CreateNewContext();
        var gameConfig = setup.CreateNew<GameConfiguration>();
        gameConfig.CharacterNameRegex = "^[a-zA-Z0-9]{3,10}$";
        gameConfig.MaximumCharactersPerAccount = 5;
        gameConfig.RecoveryInterval = int.MaxValue;
        var map = setup.CreateNew<GameMapDefinition>();
        map.Number = 0;
        map.TerrainData = new byte[ushort.MaxValue + 3];
        var gate = setup.CreateNew<ExitGate>();
        gate.IsSpawnGate = true;
        gate.Map = map;
        map.ExitGates.Add(gate);
        gameConfig.Maps.Add(map);
        var dk = setup.CreateNew<CharacterClass>();
        dk.Number = 16;
        dk.CanGetCreated = true;
        dk.HomeMap = map;
        gameConfig.CharacterClasses.Add(dk);
        await setup.SaveChangesAsync().ConfigureAwait(false);

        using (var seed = provider.CreateNewPlayerContext(gameConfig))
        {
            var oldAccount = seed.CreateNew<Account>();
            oldAccount.LoginName = "AdminOld";
            oldAccount.PasswordHash = BCrypt.Net.BCrypt.HashPassword("pw", 4);
            var oldChar = seed.CreateNew<Character>();
            oldChar.Name = "GmLegacy";
            oldChar.CharacterClass = dk;
            oldChar.CurrentMap = map;
            oldAccount.Characters.Add(oldChar);
            await seed.SaveChangesAsync().ConfigureAwait(false);
        }

        var plugInManager = new PlugInManager(Array.Empty<PlugInConfiguration>(), NullLoggerFactory.Instance, null, null);
        plugInManager.DiscoverAndRegisterPlugInsOf<IFeaturePlugIn>();

        var loginServer = new Mock<ILoginServer>();
        loginServer.Setup(l => l.TryLoginAsync("AdminOld", It.IsAny<byte>())).ReturnsAsync(true);
        var mapInitializer = new MapInitializer(gameConfig, NullLogger<MapInitializer>.Instance, NullDropGenerator.Instance, null);
        var serverConfig = setup.CreateNew<GameServerConfiguration>();
        serverConfig.MaximumPlayers = 10;
        var serverDef = setup.CreateNew<GameServerDefinition>();
        serverDef.GameConfiguration = gameConfig;
        serverDef.ServerConfiguration = serverConfig;
        var serverContext = new GameServerContext(
            serverDef,
            Mock.Of<IGuildServer>(),
            Mock.Of<IEventPublisher>(),
            loginServer.Object,
            Mock.Of<IFriendServer>(),
            provider,
            mapInitializer,
            NullLoggerFactory.Instance,
            plugInManager,
            NullDropGenerator.Instance,
            new ConfigurationChangeMediator());
        mapInitializer.PlugInManager = serverContext.PlugInManager;
        mapInitializer.PathFinderPool = serverContext.PathFinderPool;
        this._contexts.Add(serverContext);

        var player = new TestActionPlayer(serverContext);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
        await new LoginAction().LoginAsync(player, "AdminOld", "pw").ConfigureAwait(false);

        Assert.That(player.Account?.LoginName, Is.EqualTo("AdminOld"));
        Assert.That(player.PlayerState.CurrentState, Is.EqualTo(PlayerState.Authenticated));
        await player.PlayerState.TryAdvanceToAsync(PlayerState.CharacterSelection).ConfigureAwait(false);

        await new CreateCharacterAction().CreateCharacterAsync(player, "AdminNew", dk.Number).ConfigureAwait(false);
        await new CreateCharacterAction().CreateCharacterAsync(player, "GmNew", dk.Number).ConfigureAwait(false);
        await new CreateCharacterAction().CreateCharacterAsync(player, "Hostel", dk.Number).ConfigureAwait(false);
        Assert.That(player.Account!.Characters.Select(c => c.Name), Is.EquivalentTo(new[] { "GmLegacy", "Hostel" }));

        await new SelectCharacterAction().SelectCharacterAsync(player, "GmLegacy").ConfigureAwait(false);
        Assert.That(player.SelectedCharacter?.Name, Is.EqualTo("GmLegacy"));
        Assert.That(player.PlayerState.CurrentState, Is.EqualTo(PlayerState.EnteredWorld));
    }

    /// <summary>Account login lookup is case-insensitive.</summary>
    /// <returns>The async task.</returns>
    [Test]
    public async Task AccountLookup_IsCaseInsensitiveAsync()
    {
        var provider = new InMemoryPersistenceContextProvider();
        using var setup = provider.CreateNewContext();
        var gameConfig = setup.CreateNew<GameConfiguration>();
        await setup.SaveChangesAsync().ConfigureAwait(false);

        using var ctx = provider.CreateNewPlayerContext(gameConfig);
        var account = ctx.CreateNew<Account>();
        account.LoginName = "PlayerOne";
        await ctx.SaveChangesAsync().ConfigureAwait(false);

        Assert.That(await ctx.GetAccountByLoginNameAsync("playerone").ConfigureAwait(false), Is.Not.Null);
    }

    /// <summary>One-time 1.0.8 migration preserves disabled plug-in state, merges name-only reserved terms, and leaves custom chat lists untouched.</summary>
    /// <returns>The async task.</returns>
    [Test]
    public async Task OneTimeMigration_PreservesDisabledStateAndMergesNameOnlyReservedTermsAsync()
    {
        var disabledProvider = new InMemoryPersistenceContextProvider();
        using (var setup = disabledProvider.CreateNewContext())
        {
            var disabledHostConfig = setup.CreateNew<HNMO.DataModel.Configuration.GameConfiguration>();
            var disabledRow = setup.CreateNew<PlugInConfiguration>();
            disabledRow.TypeId = typeof(BannedWordsPlugIn).GUID;
            disabledRow.IsActive = false;
            disabledRow.CustomConfiguration = """{"EnglishWords":["customword"],"VietnameseWords":["tudocquyen"],"FilterCharacterNames":true}""";
            disabledHostConfig.PlugInConfigurations.Add(disabledRow);
            await setup.SaveChangesAsync().ConfigureAwait(false);
        }

        using (var ctx = disabledProvider.CreateNewContext())
        {
            var disabledGameConfig = (await ctx.GetAsync<HNMO.DataModel.Configuration.GameConfiguration>().ConfigureAwait(false)).First();
            var update = new EnableBannedWordsNameRulesUpdatePlugInSeason6();
            await update.ApplyUpdateAsync(ctx, disabledGameConfig).ConfigureAwait(false);
            await ctx.SaveChangesAsync().ConfigureAwait(false);

            // Disabled host must remain disabled (IsActive = false) with custom chat words intact and reserved terms in Reserved*Words only.
            var disabledRow = disabledGameConfig.PlugInConfigurations.Single(p => p.TypeId == typeof(BannedWordsPlugIn).GUID);
            Assert.That(disabledRow.IsActive, Is.False);
            var disabledParsed = BannedWordsPlugIn.DeserializeConfiguration(disabledRow.CustomConfiguration);
            Assert.That(disabledParsed.Migrated, Is.True);
            Assert.That(disabledParsed.MigrationNoticeDismissed, Is.False);
            Assert.That(disabledParsed.EnglishWords, Is.EqualTo(new[] { "customword" }));
            Assert.That(disabledParsed.VietnameseWords, Is.EqualTo(new[] { "tudocquyen" }));
            Assert.That(disabledParsed.ReservedEnglishWords, Does.Contain("hnmo").And.Contain("admin").And.Contain("gm").And.Contain("server").And.Contain("support"));
            Assert.That(disabledParsed.ReservedVietnameseWords, Does.Contain("hotro").And.Contain("quantri").And.Contain("quantrivien").And.Contain("nhanvien"));

            var disabledChat = BannedWordsEngine.EvaluateChat("server admin support", disabledParsed);
            Assert.That(disabledChat.IsMatched, Is.False);
            Assert.That(disabledChat.FilteredText, Is.EqualTo("server admin support"));
            Assert.That(BannedWordsEngine.EvaluateName("admin", disabledParsed).IsMatched, Is.True);
            Assert.That(BannedWordsEngine.EvaluateName("MyHnmo", disabledParsed).IsMatched, Is.True);

            // Re-running migration remains idempotent and preserves IsActive = false.
            await update.ApplyUpdateAsync(ctx, disabledGameConfig).ConfigureAwait(false);
            Assert.That(disabledRow.IsActive, Is.False);
        }

        var activeProvider = new InMemoryPersistenceContextProvider();
        using (var setup = activeProvider.CreateNewContext())
        {
            var activeHostConfig = setup.CreateNew<HNMO.DataModel.Configuration.GameConfiguration>();
            var activeRow = setup.CreateNew<PlugInConfiguration>();
            activeRow.TypeId = typeof(BannedWordsPlugIn).GUID;
            activeRow.IsActive = true;
            activeRow.CustomConfiguration = """{"EnglishWords":["customword"],"VietnameseWords":["tudocquyen"],"FilterChat":false,"FilterCharacterNames":true}""";
            activeHostConfig.PlugInConfigurations.Add(activeRow);
            await setup.SaveChangesAsync().ConfigureAwait(false);
        }

        using (var ctx = activeProvider.CreateNewContext())
        {
            var activeGameConfig = (await ctx.GetAsync<HNMO.DataModel.Configuration.GameConfiguration>().ConfigureAwait(false)).First();
            var update = new EnableBannedWordsNameRulesUpdatePlugInSeason6();
            await update.ApplyUpdateAsync(ctx, activeGameConfig).ConfigureAwait(false);
            await ctx.SaveChangesAsync().ConfigureAwait(false);

            // Active host keeps IsActive = true and enforces reserved names on admin/registration even when FilterChat = false.
            var activeRow = activeGameConfig.PlugInConfigurations.Single(p => p.TypeId == typeof(BannedWordsPlugIn).GUID);
            Assert.That(activeRow.IsActive, Is.True);
            var activeParsed = BannedWordsPlugIn.DeserializeConfiguration(activeRow.CustomConfiguration);
            Assert.That(activeParsed.Migrated, Is.True);
            Assert.That(activeParsed.EnglishWords, Is.EqualTo(new[] { "customword" }));
            Assert.That(activeParsed.VietnameseWords, Is.EqualTo(new[] { "tudocquyen" }));
            Assert.That(BannedWordsPlugIn.EvaluateForAdminOrRegistration("admin", activeGameConfig).IsMatched, Is.True);
            Assert.That(BannedWordsPlugIn.EvaluateForAdminOrRegistration("gm", activeGameConfig).IsMatched, Is.True);
            Assert.That(BannedWordsPlugIn.EvaluateForAdminOrRegistration("hnmo", activeGameConfig).IsMatched, Is.True);
            Assert.That(BannedWordsPlugIn.EvaluateForAdminOrRegistration("Hostel", activeGameConfig).IsMatched, Is.False);
        }
    }

    private static IGameContext CreateGameContext(GameConfiguration gameConfig, InMemoryPersistenceContextProvider provider, PlugInManager plugInManager)
    {
        var mapInitializer = new MapInitializer(gameConfig, NullLogger<MapInitializer>.Instance, NullDropGenerator.Instance, null);
        var gameContext = new GameContext(gameConfig, provider, mapInitializer, NullLoggerFactory.Instance, plugInManager, NullDropGenerator.Instance, new ConfigurationChangeMediator());
        mapInitializer.PlugInManager = gameContext.PlugInManager;
        mapInitializer.PathFinderPool = gameContext.PathFinderPool;
        return gameContext;
    }

    private sealed class TestActionPlayer(IGameContext gameContext)
        : Player(gameContext)
    {
        protected override ICustomPlugInContainer<HNMO.GameLogic.Views.IViewPlugIn> CreateViewPlugInContainer()
            => new MockViewPlugInContainer();
    }
}
