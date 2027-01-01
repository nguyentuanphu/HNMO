// <copyright file="BotRoutineTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests.Offline;

using System.Reflection;
using System.Text.Json;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Bots;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Offline;
using HNMO.Pathfinding;
using HNMO.PlugIns;
using Moq;
using MonsterAttribute = HNMO.Persistence.BasicModel.MonsterAttribute;
using MonsterDefinition = HNMO.Persistence.BasicModel.MonsterDefinition;
using MonsterSpawnArea = HNMO.Persistence.BasicModel.MonsterSpawnArea;

/// <summary>
/// Tests the daily routine of the bots: supplies, coming and going, parties and giving way to players.
/// </summary>
[TestFixture]
[NonParallelizable]
public class BotRoutineTests
{
    private const short WeakMonsterNumber = 30101;

    private const short HuntedMonsterNumber = 30102;

    /// <summary>A bot buys the smallest potion which restores enough, then smaller ones, and larger ones last.</summary>
    /// <param name="level">The level of the bot.</param>
    /// <param name="maximumHealth">Its maximum health.</param>
    /// <param name="expected">The expected potion numbers in order.</param>
    [TestCase(1, 100, new[] { 0, 1, 2, 3 })]
    [TestCase(60, 250, new[] { 1, 0, 2, 3 })]
    [TestCase(110, 700, new[] { 2, 1, 0, 3 })]
    [TestCase(300, 5000, new[] { 3, 2, 1, 0 })]
    public void PotionSuitsTheCharacter(int level, double maximumHealth, int[] expected)
    {
        var kinds = BotShoppingHandler.OrderBySuitability(HealingHandler.HealthPotionPriority, level, maximumHealth);
        Assert.That(kinds.Select(k => k.Number), Is.EqualTo(expected));
    }

    /// <summary>The reserve for travelling is the highest fare of the warps which the level of the bot allows.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async ValueTask TravelReserveIsTheHighestAllowedFareAsync()
    {
        var bot = await CreateBotAsync().ConfigureAwait(false);
        foreach (var (level, costs) in new[] { (10, 2000), (90, 5000), (300, 20000) })
        {
            bot.GameContext.Configuration.WarpList.Add(new Persistence.BasicModel.WarpInfo { LevelRequirement = level, Costs = costs });
        }

        bot.Attributes![Stats.Level] = 5;
        Assert.That(BotShoppingHandler.GetTravelReserve(bot), Is.Zero);
        bot.Attributes[Stats.Level] = 100;
        Assert.That(BotShoppingHandler.GetTravelReserve(bot), Is.EqualTo(5000));

        // Without potions, it only goes shopping with more than the reserve.
        bot.Money = 5500;
        Assert.That(BotShoppingHandler.NeedsShopping(bot), Is.False);
        bot.Money = 6000;
        Assert.That(BotShoppingHandler.NeedsShopping(bot), Is.True);
    }

    /// <summary>The purchase of potions stops at the reserve for travelling.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async ValueTask PotionsLeaveTheTravelReserveAsync()
    {
        var bot = await CreateBotAsync().ConfigureAwait(false);
        bot.GameContext.Configuration.WarpList.Add(new Persistence.BasicModel.WarpInfo { LevelRequirement = 10, Costs = 5000 });
        bot.Attributes![Stats.Level] = 100;
        var potion = new Persistence.BasicModel.Item { Definition = new Persistence.BasicModel.ItemDefinition { Group = 14, Number = 1, Value = 100, Durability = 1, Width = 1, Height = 1 }, Durability = 1 };
        var store = new Persistence.BasicModel.ItemStorage();
        store.Items.Add(potion);

        bot.Money = 5000;
        Assert.That(BotShoppingHandler.FindBestOffer(bot, store, HealingHandler.HealthPotionPriority), Is.Null);
        bot.Money = 100_000;
        Assert.That(BotShoppingHandler.FindBestOffer(bot, store, HealingHandler.HealthPotionPriority), Is.SameAs(potion));
    }

    /// <summary>The number of bots moves evenly between two hours, and over midnight.</summary>
    [Test]
    public void PresenceMovesEvenlyBetweenHours()
    {
        var gameContext = (GameContext)GameContextTestHelper.CreateGameContext();
        gameContext.ServerTimeZone = TimeZoneInfo.Utc;
        double At(int hour, int minute) => BotFeaturePlugIn.GetPresenceActivity(gameContext, new DateTime(2026, 6, 15, hour, minute, 0, DateTimeKind.Utc));

        Assert.Multiple(() =>
        {
            Assert.That(At(22, 0), Is.EqualTo(0.8).Within(0.0001));
            Assert.That(At(22, 30), Is.EqualTo(0.65).Within(0.0001));
            Assert.That(At(23, 30), Is.EqualTo(0.4).Within(0.0001));
            Assert.That(Enumerable.Range(0, 1439).Max(m => Math.Abs(At((m + 1) / 60, (m + 1) % 60) - At(m / 60, m % 60))), Is.LessThan(0.01));
        });
    }

    /// <summary>For every real player one bot less, but never less than at the quietest hour.</summary>
    /// <param name="activity">The activity of the hour.</param>
    /// <param name="players">The real players.</param>
    /// <param name="expected">The expected number of bots.</param>
    [TestCase(1.0, 0, 50)]
    [TestCase(1.0, 7, 43)]
    [TestCase(1.0, 500, 30)]
    [TestCase(0.5, 7, 33)]
    [TestCase(0.0, 7, 30)]
    public void BotsMakeRoomForPlayers(double activity, int players, int expected)
        => Assert.That(BotFeaturePlugIn.GetTargetOnline(50, 0.6, activity, players), Is.EqualTo(expected));

    /// <summary>With the setting on, bots really leave when players are in the game; bots themselves don't count as players.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task BotsLeaveWhenPlayersComeAsync()
    {
        var gameContext = (GameContext)GameContextTestHelper.CreateGameContext();
        await CreateBotAccountsAsync(gameContext, 2).ConfigureAwait(false);
        var configuration = new BotConfiguration { Enabled = true, NumberOfAccounts = 2, MaxCharactersPerAccount = 1, MinOnlineSharePercent = 0, MakeRoomForPlayers = true };
        var plugIn = new BotFeaturePlugIn { Configuration = configuration };
        async Task<int> CountBotsAsync() => (await gameContext.GetPlayersAsync().ConfigureAwait(false)).Count(BotFairnessRules.IsBot);
        try
        {
            await plugIn.ExecuteTaskAsync(gameContext).ConfigureAwait(false);
            plugIn.ForceStart();
            await plugIn.ExecuteTaskAsync(gameContext).ConfigureAwait(false);
            Assert.That(await CountBotsAsync().ConfigureAwait(false), Is.EqualTo(2));
            Assert.That(await BotFeaturePlugIn.CountRealPlayersAsync(gameContext).ConfigureAwait(false), Is.Zero);

            for (var i = 0; i < 2; i++)
            {
                await gameContext.AddPlayerAsync(await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false)).ConfigureAwait(false);
            }

            Assert.That(await BotFeaturePlugIn.CountRealPlayersAsync(gameContext).ConfigureAwait(false), Is.EqualTo(2));
            foreach (var left in new[] { 1, 0, 0 })
            {
                plugIn.ForceMaintenance();
                await plugIn.ExecuteTaskAsync(gameContext).ConfigureAwait(false);
                Assert.That(await CountBotsAsync().ConfigureAwait(false), Is.EqualTo(left));
            }
        }
        finally
        {
            configuration.Enabled = false;
            await plugIn.ExecuteTaskAsync(gameContext).ConfigureAwait(false);
        }
    }

    /// <summary>A bot which is in a party with a player never leaves for the presence rotation.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task BotInAPartyWithAPlayerStaysOnlineAsync()
    {
        var gameContext = GameContextTestHelper.CreateGameContext();
        await CreateBotAccountsAsync(gameContext, 2).ConfigureAwait(false);
        var manager = new BotManager();
        try
        {
            Assert.That(await manager.SpawnBotAsync(gameContext, BotGenerator.GetLoginName(1), 0).ConfigureAwait(false), Is.True);
            Assert.That(await manager.SpawnBotAsync(gameContext, BotGenerator.GetLoginName(2), 0).ConfigureAwait(false), Is.True);
            var companion = manager.Bots.First();
            var other = manager.Bots.Last();
            var human = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
            var party = gameContext.PartyManager.CreateParty();
            await party.AddAsync(human).ConfigureAwait(false);
            await party.AddAsync(companion).ConfigureAwait(false);

            var otherName = other.Name;
            Assert.That(await manager.StopRandomBotAsync().ConfigureAwait(false), Is.EqualTo(otherName));
            Assert.That(await manager.StopRandomBotAsync().ConfigureAwait(false), Is.Null);
            Assert.That(manager.Bots, Is.EqualTo(new[] { companion }));
            Assert.That(companion.Party, Is.SameAs(party));
        }
        finally
        {
            await manager.StopAllAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    /// The bots of a server which come after its startup, because another server generates the accounts, form their
    /// parties as soon as they are there, and not an hour later.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task LateBotsFormPartiesAsync()
    {
        var plugIn = new BotFeaturePlugIn { Configuration = new BotConfiguration { Enabled = true, PresenceRotation = false } };
        var gameContext = (GameContext)GameContextTestHelper.CreateGameContext();
        await plugIn.ExecuteTaskAsync(gameContext).ConfigureAwait(false);
        var state = ((System.Collections.IDictionary)typeof(BotFeaturePlugIn).GetField("_states", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(plugIn)!)[gameContext]!;
        T Get<T>(string name) => (T)state.GetType().GetProperty(name)!.GetValue(state)!;
        void Set(string name, object value) => state.GetType().GetProperty(name)!.SetValue(state, value);
        async Task MaintainAsync()
        {
            Set("NextMaintenanceUtc", DateTime.MinValue);
            await plugIn.ExecuteTaskAsync(gameContext).ConfigureAwait(false);
        }

        // The state after a startup at which the account wasn't there yet.
        state.GetType().GetField("_startupState", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(state, 2);
        Set("HasLateStartupBots", true);
        Get<System.Collections.Concurrent.ConcurrentQueue<(string Login, byte Slot)>>("PendingRespawns").Enqueue((BotGenerator.GetLoginName(1), 0));
        var nextReform = Get<DateTime>("NextPartyReformUtc");
        try
        {
            await MaintainAsync().ConfigureAwait(false);
            Assert.That(Get<bool>("HasLateStartupBots"), Is.True, "no bot arrived yet");
            Assert.That(Get<DateTime>("NextPartyReformUtc"), Is.EqualTo(nextReform));

            await CreateBotAccountsAsync(gameContext, 1).ConfigureAwait(false);
            await MaintainAsync().ConfigureAwait(false);
            Assert.That(Get<BotManager>("Manager").BotCount, Is.EqualTo(1));
            Assert.That(Get<bool>("HasLateStartupBots"), Is.False, "the parties were formed");
            nextReform = Get<DateTime>("NextPartyReformUtc");

            await MaintainAsync().ConfigureAwait(false);
            Assert.That(Get<DateTime>("NextPartyReformUtc"), Is.EqualTo(nextReform), "and not again on every pass");
        }
        finally
        {
            await Get<BotManager>("Manager").StopAllAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    /// A bot which gives way to a player walks to another ground, past the monsters at the player, and doesn't pick one
    /// of these monsters as its next target.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async ValueTask BotGivesWayToAPlayerAsync()
    {
        var bot = await CreateBotAsync().ConfigureAwait(false);
        bot.Attributes![Stats.Level] = 100;
        await bot.SkillList!.AddLearnedSkillAsync(new Persistence.BasicModel.Skill { AttackDamage = 100, Range = 1, SkillType = SkillType.DirectHit, DamageType = DamageType.Curse }).ConfigureAwait(false);

        var definition = new Persistence.BasicModel.GameMapDefinition { Id = Guid.NewGuid(), Number = 0, TerrainData = new byte[ushort.MaxValue + 4] };
        definition.MonsterSpawns.Add(new MonsterSpawnArea { MonsterDefinition = CreateMonsterDefinition(HuntedMonsterNumber), GameMap = definition, X1 = 120, X2 = 120, Y1 = 50, Y2 = 50, Quantity = 1, SpawnTrigger = SpawnTrigger.Automatic });
        var map = new GameMap(definition, TimeSpan.FromMinutes(1), 8);
        bot.SetCurrentMapSilently(map);
        bot.Position = new Point(50, 50);
        await map.AddAsync(bot).ConfigureAwait(false);

        var human = await PlayerTestHelper.CreatePlayerAsync(bot.GameContext).ConfigureAwait(false);
        human.Account!.IsBot = false;
        await human.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);
        human.IsAlive = true;
        human.SetCurrentMapSilently(map);
        human.Position = new Point(48, 50);
        await map.AddAsync(human).ConfigureAwait(false);
        await AddMonsterAsync(bot.GameContext, map, new Point(52, 50)).ConfigureAwait(false);

        using var navigator = new BotNavigator(bot);
        Assert.That(navigator.TryFindNearestMonsterGround(map, out _), Is.False, "the monster belongs to the player");

        var positions = new List<Point>();
        for (var i = 0; i < 4; i++)
        {
            await navigator.EvaluateAsync(CancellationToken.None).ConfigureAwait(false);
            for (var wait = 0; wait < 100 && bot.IsWalking; wait++)
            {
                await Task.Delay(50).ConfigureAwait(false);
            }

            positions.Add(bot.Position);
        }

        Assert.That(positions.Select(p => (int)p.X), Is.Ordered.Ascending);
        Assert.That(positions[^1].X, Is.GreaterThan(positions[0].X), "it goes on past the monster");
        Assert.That(bot.HuntingOrigin.X, Is.GreaterThan(100), "it doesn't fight on the way");
    }

    private static async ValueTask<OfflinePlayer> CreateBotAsync()
    {
        var gameContext = GameContextTestHelper.CreateGameContext(
        [
            new PlugInConfiguration { TypeId = typeof(BotFeaturePlugIn).GUID, IsActive = true, CustomConfiguration = JsonSerializer.Serialize(new BotConfiguration()) },
        ]);
        var bot = await PlayerTestHelper.CreateOfflineLevelingPlayerAsync(gameContext).ConfigureAwait(false);
        bot.Account!.IsBot = true;
        await bot.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);
        bot.IsAlive = true;
        return bot;
    }

    private static async ValueTask CreateBotAccountsAsync(IGameContext gameContext, int count)
    {
        var configuration = gameContext.Configuration;
        using var context = gameContext.PersistenceContextProvider.CreateNewPlayerContext(configuration);
        for (var i = 1; i <= count; i++)
        {
            var account = context.CreateNew<Account>();
            account.LoginName = BotGenerator.GetLoginName(i);
            account.IsBot = true;
            var characterClass = context.CreateNew<CharacterClass>();
            characterClass.HomeMap = configuration.Maps.First();
            var character = context.CreateNew<Character>();
            character.Name = $"Routine{i}";
            character.CharacterClass = characterClass;
            account.Characters.Add(character);
        }

        await context.SaveChangesAsync().ConfigureAwait(false);
    }

    private static MonsterDefinition CreateMonsterDefinition(short number)
    {
        var definition = new MonsterDefinition { Id = Guid.NewGuid(), Number = number, ObjectKind = NpcObjectKind.Monster };
        foreach (var (attribute, value) in new[] { (Stats.Level, 1f), (Stats.MinimumPhysBaseDmg, 0), (Stats.MaximumPhysBaseDmg, 0), (Stats.DefenseBase, 0), (Stats.MaximumHealth, 1), (Stats.AttackRatePvm, 0) })
        {
            definition.Attributes.Add(new MonsterAttribute { AttributeDefinition = attribute, Value = value });
        }

        return definition;
    }

    private static async ValueTask AddMonsterAsync(IGameContext gameContext, GameMap map, Point position)
    {
        var definition = CreateMonsterDefinition(WeakMonsterNumber);
        var area = new MonsterSpawnArea { MonsterDefinition = definition, GameMap = map.Definition, X1 = position.X, X2 = position.X, Y1 = position.Y, Y2 = position.Y, Quantity = 1 };
        var monster = new Monster(area, definition, map, NullDropGenerator.Instance, Mock.Of<INpcIntelligence>(), gameContext.PlugInManager, gameContext.PathFinderPool);
        monster.Initialize();
        monster.Attributes[Stats.CurrentHealth] = 1;
        await map.AddAsync(monster).ConfigureAwait(false);
    }
}
