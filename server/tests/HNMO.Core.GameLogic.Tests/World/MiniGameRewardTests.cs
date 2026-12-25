// <copyright file="MiniGameRewardTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.World;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.DataModel.Statistics;
using HNMO.GameLogic.Limits;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Tests.Actions;
using HNMO.GameLogic.Tests.Players;
using HNMO.Persistence;
using Flags = HNMO.DataModel.Configuration.MiniGameSuccessFlags;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for the rewards and the ranking of mini games. The numbers are those of the vectors.</summary>
[TestFixture]
internal class MiniGameRewardTests : MiniGameRunTestBase
{
    private readonly Model.MonsterDefinition _gate = Npc(131);
    private readonly Model.MonsterDefinition _statue = Npc(132);
    private readonly CaseRules _case = new();
    private Model.ItemDefinition _chaos = null!;

    /// <summary>Makes the item of the rewards.</summary>
    [SetUp]
    public void SetUpItem()
    {
        this._chaos = new() { Id = Guid.NewGuid(), Group = 12, Number = 15, Name = "Jewel of Chaos", Width = 1, Height = 1, Durability = 1 };
        this.World.Configuration.Items.Add(this._chaos);
        this.World.Configuration.MaximumInventoryMoney = 2_000_000_000;
    }

    /// <summary>What the players of a blood castle get.</summary>
    [TestCase(1, "winner", 300, 1000, 20_000, 93_000, 1)]
    [TestCase(6, "party winner", 200, 1205, 250_000, 302_000, 1)]
    [TestCase(6, "party", 200, 800, 250_000, null, 1)]
    [TestCase(6, "dead party", 200, 400, 250_000, null, 0)]
    [TestCase(6, "other", 200, 600, 120_000, null, 0)]
    [TestCase(3, "loser", 0, -300, 50_000, 0, 0)]
    public async Task BloodCastleAsync(int level, string who, int seconds, int score, int money, int? experience, int items)
    {
        var definition = this.DefineBloodCastle(level);
        var (player, _, game) = await this.JoinAsync(definition).ConfigureAwait(false);
        var (other, _, _) = await this.JoinAsync(definition, "Other").ConfigureAwait(false);
        if (who.Contains("party", StringComparison.Ordinal))
        {
            Assert.That(this.Game.PartyManager.CreateParty(player, other), Is.Not.Null);
        }

        if (who.Contains("dead", StringComparison.Ordinal))
        {
            await player.TakeHitAsync(new HitResult(new HitInfo(100_000, 0, 0)), other).ConfigureAwait(false);
        }

        var isLost = who == "loser";
        var winner = isLost ? null : who.Contains("winner", StringComparison.Ordinal) ? player : other;
        var rewards = new MiniGameRewards(game, this.Game, winner, TimeSpan.FromSeconds(seconds + 0.9), isLost ? new HashSet<MonsterDefinition>() : [this._gate, this._statue]);
        var (oldMoney, oldExperience) = (player.Money, player.SelectedCharacter!.Experience);
        var result = await rewards.GiveAsync(player, 1, 0).ConfigureAwait(false);
        Assert.That((result.Score, result.Money, player.Money - oldMoney), Is.EqualTo((score, money, money)));
        Assert.That(result.ShownExperience, Is.EqualTo(definition.Rewards.First(x => x.RewardType == MiniGameRewardType.Experience).RewardAmount));
        Assert.That(Drops(game), Has.Length.EqualTo(items));
        if (experience is not null)
        {
            Assert.That(player.SelectedCharacter.Experience - oldExperience, Is.EqualTo(experience));
        }

        Assert.That(this.World.Logger.Errors, Is.Empty);
    }

    /// <summary>The kills of a devil square give points, and the best four players a reward. Then the ranking is stored.</summary>
    [Test]
    public async Task DevilSquareAsync([Values] bool isSaved)
    {
        var proxy = System.Reflection.DispatchProxy.Create<IPersistenceContextProvider, FailingProvider>();
        var saves = (FailingProvider)(object)proxy;
        (saves.Inner, saves.Root, saves.HasTypedContexts) = (this.World.PersistenceContextProvider, saves, true);
        this.World.PersistenceContextProvider = proxy;
        await this.Game.DisposeAsync().ConfigureAwait(false);
        this.Game = this.Create();
        this.Spawn(17, SpawnTrigger.OnceAtEventStart, quantity: 80);
        var definition = this.Define(MiniGameType.DevilSquare, x => (x.GameLevel, x.MapCreationPolicy, x.SaveRankingStatistics) = (4, MiniGameMapCreationPolicy.Shared, isSaved));
        var table = new[] { (20_000, 60_000), (10_000, 55_000), (8_000, 50_000), (6_000, 45_000) };
        foreach (var (rank, (experience, money)) in table.Index())
        {
            definition.Rewards.Add(Reward(MiniGameRewardType.Experience, experience, rank: rank + 1));
            definition.Rewards.Add(Reward(MiniGameRewardType.Money, money, rank: rank + 1));
        }

        int[] kills = [5, 20, 30, 10, 15];
        var players = new List<(Player Player, PlayerViews Views)>();
        HostedMiniGame game = null!;
        for (var i = 0; i < kills.Length; i++)
        {
            (var player, var views, game) = await this.JoinAsync(definition, $"P{kills[i]}").ConfigureAwait(false);
            players.Add((player, views));
        }

        using var context = this.World.PersistenceContextProvider.CreateNewContext(this.World.Configuration);
        players.ForEach(x => context.Attach(x.Player.SelectedCharacter!));
        context.Attach(definition);
        await context.SaveChangesAsync().ConfigureAwait(false);
        await this.BeginAsync(game).ConfigureAwait(false);
        var monsters = new Queue<Monster>(game.Map.GetObjects().OfType<Monster>());
        Assert.That(monsters, Has.Count.EqualTo(80));
        foreach (var (index, (player, _)) in players.Index())
        {
            for (var i = 0; i < kills[index]; i++)
            {
                await KillAsync(monsters.Dequeue(), player).ConfigureAwait(false);
            }
        }

        // Points of kills which come later on their way.
        await this.UntilAsync(() => players.Sum(x => ((ScoredMiniGame)game).GetPoints(x.Player)) == 320).ConfigureAwait(false);
        var money5 = players.ToDictionary(x => x.Player.Name, x => x.Player.Money);
        players.ForEach(x => x.Views.TakeLog());
        saves.Log.Clear();
        game.FinishEvent();
        await this.UntilWaitingAsync(30_000).ConfigureAwait(false);
        const string All = "P30 120 20000 60000, P20 80 10000 55000, P15 60 8000 50000, P10 40 6000 45000, P5 20 0 0";
        foreach (var (rank, name) in new[] { "P30", "P20", "P15", "P10", "P5" }.Index())
        {
            var (player, views) = players.Single(x => x.Player.Name == name);
            Assert.That(views.TakeLog().Where(x => x.StartsWith("rank", StringComparison.Ordinal)), Is.EqualTo(new[] { $"rank {rank + 1}: {All}" }));
            Assert.That(player.Money - money5[name], Is.EqualTo(rank < 4 ? table[rank].Item2 : 0));
        }

        Assert.That(saves.Log.Count(x => x == nameof(IContext.SaveChangesAsync)), Is.EqualTo(isSaved ? 1 : 0), "In a storage in memory, the entries are there without it.");
        var entries = (await context.GetAsync<MiniGameRankingEntry>().ConfigureAwait(false)).OrderBy(x => x.Rank).ToList();
        Assert.That(entries.Select(x => $"{x.Rank} {x.Character?.Name} {x.Score}"), Is.EqualTo(isSaved ? new[] { "1 P30 120", "2 P20 80", "3 P15 60", "4 P10 40", "5 P5 20" } : []));
        Assert.That(entries.All(x => x.GameInstanceId == ((ScoredMiniGame)game).InstanceId && x.MiniGame == definition && x.Timestamp == this.World.Clock.UtcNow), Is.True);
        Assert.That(this.World.Logger.Errors, Is.Empty);
    }

    /// <summary>The points stay when the connection is lost, and the time runs down.</summary>
    [Test]
    public async Task PointsAfterDisconnectAsync()
    {
        this.Spawn(17, SpawnTrigger.OnceAtEventStart, quantity: 2);
        var definition = this.Define(MiniGameType.DevilSquare, x => (x.GameLevel, x.MapCreationPolicy) = (3, MiniGameMapCreationPolicy.Shared));
        var (player, _, game) = await this.JoinAsync(definition).ConfigureAwait(false);
        await this.JoinAsync(definition, "Other").ConfigureAwait(false);
        await this.BeginAsync(game).ConfigureAwait(false);
        await KillAsync(game.Map.GetObjects().OfType<Monster>().First(), player).ConfigureAwait(false);
        await this.UntilAsync(() => ((ScoredMiniGame)game).GetPoints(player) == 3).ConfigureAwait(false);
        this.World.Clock.Advance(5 * Minute);
        Assert.That(((ScoredMiniGame)game).RemainingTime, Is.EqualTo(TimeSpan.FromMinutes(15)));
        await player.DisconnectAsync().ConfigureAwait(false);
        game.FinishEvent();
        await this.UntilWaitingAsync(30_000).ConfigureAwait(false);
        Assert.That(((ScoredMiniGame)game).GetPoints(player), Is.EqualTo(3));
    }

    /// <summary>Money only comes up to the limit, with a message.</summary>
    [TestCase(1_999_950_000, 120_000, 50_000, true)]
    [TestCase(1_999_880_000, 120_000, 120_000, false)]
    [TestCase(2_000_000_000, 120_000, 0, true)]
    [TestCase(100, -5, 0, false)]
    public async Task MoneyAsync(int money, int amount, int paid, bool isShown)
    {
        var definition = this.Define(MiniGameType.BloodCastle);
        definition.Rewards.Add(Reward(MiniGameRewardType.Money, amount));
        var (player, views, game) = await this.JoinAsync(definition).ConfigureAwait(false);
        Assert.That(player.TryAddMoney(money - player.Money), Is.True);
        views.TakeLog();
        var result = await new MiniGameRewards(game, this.Game, null, default, new HashSet<MonsterDefinition>()).GiveAsync(player, 1, 0).ConfigureAwait(false);
        Assert.That((result.Money, player.Money, result.ShownExperience), Is.EqualTo((paid, money + paid, 0)));
        Assert.That(this.World.Logger.Errors, Is.Empty);
        Assert.That(views.TakeLog().Any(x => x.Contains(PlayerMessage.AwardMoneyFailByFullInventory, StringComparison.Ordinal)), Is.EqualTo(isShown));
    }

    /// <summary>An item goes to the inventory, else to the case, and else to the ground. A dropped one always lies on the ground.</summary>
    [TestCase(MiniGameRewardType.Item, true, RewardCaseResult.Added, 1, 0, 0)]
    [TestCase(MiniGameRewardType.Item, false, RewardCaseResult.Refused, 0, 1, 1)]
    [TestCase(MiniGameRewardType.Item, false, RewardCaseResult.Added, 0, 1, 0)]
    [TestCase(MiniGameRewardType.Item, false, RewardCaseResult.Uncertain, 0, 1, 0)]
    [TestCase(MiniGameRewardType.ItemDrop, true, RewardCaseResult.Added, 0, 0, 1)]
    public async Task ItemAsync(MiniGameRewardType type, bool hasSpace, RewardCaseResult result, int inInventory, int inCase, int onGround)
    {
        await this.Game.DisposeAsync().ConfigureAwait(false);
        this._case.Result = result;
        this._case.Calls.Clear();
        this.Game = new(this.World.Configuration, this.World.PersistenceContextProvider, this.World.PlugInManager, this.World, RealmKind.SeasonNine, this.World.Clock) { MiniGameRules = this._case };
        var definition = this.Define(MiniGameType.IllusionTemple);
        definition.Rewards.Add(Reward(type, 1, item: this.Group(0)));
        var (player, views, game) = await this.JoinAsync(definition).ConfigureAwait(false);
        if (!hasSpace)
        {
            while (await player.Inventory!.AddItemAsync(new Model.Item { Id = Guid.NewGuid(), Definition = this._chaos, Durability = 1 }).ConfigureAwait(false))
            {
                // Until it's full.
            }
        }

        var count = player.Inventory!.Items.Count();
        views.TakeLog();
        await new MiniGameRewards(game, this.Game, null, default, new HashSet<MonsterDefinition>()).GiveAsync(player, 1, 0).ConfigureAwait(false);
        Assert.That((player.Inventory.Items.Count() - count, this._case.Calls.Count, Drops(game).Length), Is.EqualTo((inInventory, inCase, onGround)));
        Assert.That(this._case.Calls, Has.All.EqualTo("12:15 IllusionTemple 7"));
        Assert.That(this.World.Logger.Errors.Count(), Is.EqualTo(result == RewardCaseResult.Uncertain ? 1 : 0));
        Assert.That(Drops(game).All(x => x.Position.EuclideanDistanceTo(player.Position) < 3), Is.True);
    }

    /// <summary>Each item has its own chance. Without a chance it's certain.</summary>
    [TestCase(0, 50, 50)]
    [TestCase(1, 50, 50)]
    [TestCase(0.5, 10, 40)]
    public async Task ChanceAsync(double chance, int minimum, int maximum)
    {
        var definition = this.Define(MiniGameType.ChaosCastle);
        definition.Rewards.Add(Reward(MiniGameRewardType.ItemDrop, 50, item: this.Group(chance)));
        definition.Rewards.Add(Reward(MiniGameRewardType.ItemDrop, 1));
        var (player, _, game) = await this.JoinAsync(definition).ConfigureAwait(false);
        await new MiniGameRewards(game, this.Game, null, default, new HashSet<MonsterDefinition>(), new RecordingRandomSource(7)).GiveAsync(player, 1, 0).ConfigureAwait(false);
        Assert.That(Drops(game), Has.Length.InRange(minimum, maximum));
    }

    /// <summary>The experience follows the rate of the server, and stops at the highest number.</summary>
    [TestCase(3f, 1000, 3000)]
    [TestCase(0f, 1000, 1000)]
    [TestCase(1f, -5, 0)]
    [TestCase(1000f, int.MaxValue, int.MaxValue)]
    public async Task ExperienceRateAsync(float rate, int amount, int expected)
    {
        this.World.Configuration.ExperienceRate = rate;
        var definition = this.Define(MiniGameType.BloodCastle);
        definition.Rewards.Add(Reward(MiniGameRewardType.Experience, amount));
        var (player, _, game) = await this.JoinAsync(definition).ConfigureAwait(false);
        var old = player.SelectedCharacter!.Experience;
        await new MiniGameRewards(game, this.Game, null, default, new HashSet<MonsterDefinition>()).GiveAsync(player, 1, 0).ConfigureAwait(false);
        Assert.That(player.SelectedCharacter.Experience - old, Is.EqualTo(expected));
    }

    private static DroppedItem[] Drops(MiniGameContext game) => [.. game.Map.GetObjects().OfType<DroppedItem>()];

    private static Model.MiniGameReward Reward(MiniGameRewardType type, int amount, Flags success = Flags.None, MonsterDefinition? kill = null, int? rank = null, DropItemGroup? item = null)
        => new() { Id = Guid.NewGuid(), RewardType = type, RewardAmount = amount, RequiredSuccess = success, RequiredKill = kill, Rank = rank, ItemReward = item };

    private Model.DropItemGroup Group(double chance)
    {
        var result = new Model.DropItemGroup { Id = Guid.NewGuid(), Chance = chance, Description = "Reward" };
        result.PossibleItems.Add(this._chaos);
        return result;
    }

    private Model.MiniGameDefinition DefineBloodCastle(int level)
    {
        var (kill, quest, second, won, lost) = level switch
        {
            1 => (20_000, 5_000, 160, 20_000, 10_000),
            3 => (80_000, 15_000, 200, 100_000, 50_000),
            _ => (110_000, 30_000, 260, 250_000, 120_000),
        };
        var result = this.Define(MiniGameType.BloodCastle, x => (x.GameLevel, x.MapCreationPolicy) = ((byte)level, MiniGameMapCreationPolicy.Shared));
        foreach (var reward in new[]
                 {
                     Reward(MiniGameRewardType.Experience, kill, kill: this._gate),
                     Reward(MiniGameRewardType.Experience, kill, kill: this._statue),
                     Reward(MiniGameRewardType.Experience, quest, Flags.WinnerExists),
                     Reward(MiniGameRewardType.ExperiencePerRemainingSeconds, second, Flags.Winner),
                     Reward(MiniGameRewardType.Money, won, Flags.WinnerOrInWinningParty),
                     Reward(MiniGameRewardType.Money, lost, Flags.Loser),
                     Reward(MiniGameRewardType.ItemDrop, 1, Flags.WinnerOrInWinningParty | Flags.Alive, item: this.Group(1)),
                     Reward(MiniGameRewardType.Score, 600, Flags.WinnerExists | Flags.Alive),
                     Reward(MiniGameRewardType.Score, 300, Flags.WinnerExists | Flags.Dead),
                     Reward(MiniGameRewardType.Score, level < 3 ? 400 : 405, Flags.Winner),
                     Reward(MiniGameRewardType.Score, 200, Flags.WinningParty | Flags.Alive),
                     Reward(MiniGameRewardType.Score, 100, Flags.WinningParty | Flags.Dead),
                     Reward(MiniGameRewardType.Score, -300, Flags.WinnerNotExists),
                 })
        {
            result.Rewards.Add(reward);
        }

        return result;
    }

    private sealed class CaseRules : IMiniGameRules
    {
        public RewardCaseResult Result { get; set; }

        public List<string> Calls { get; } = [];

        public bool IsMiniGameAllowed(RealmKind realm, MiniGameDefinition definition) => true;

        public Item? FindFreeTicket(Player player, MiniGameDefinition miniGameDefinition, byte ticketInventoryIndex) => null;

        public ValueTask<RewardCaseResult> KeepRewardAsync(Player player, Item item, MiniGameType source, int days)
        {
            this.Calls.Add($"{item.Definition!.Group}:{item.Definition.Number} {source} {days}");
            return new(this.Result);
        }
    }
}
