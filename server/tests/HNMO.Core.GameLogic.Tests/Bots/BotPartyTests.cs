// <copyright file="BotPartyTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Bots;

using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Bots;
using HNMO.GameLogic.PlayerActions.Party;
using HNMO.GameLogic.Tests.Players;
using HNMO.Persistence;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests which bots go together, and with whom they go.</summary>
[TestFixture]
internal sealed class BotPartyTests
{
    private readonly List<Player> _players = [];
    private PlayerWorld _world = null!;
    private BotManager _manager = null!;

    /// <summary>Makes a world.</summary>
    [SetUp]
    public void SetUp()
    {
        this._players.Clear();
        this._world = new();
        this._world.Configuration.MaximumPartySize = 5;
        this._manager = new();
    }

    /// <summary>All leave.</summary>
    /// <returns>The task.</returns>
    [TearDown]
    public async Task TearDownAsync()
    {
        await this._manager.StopAllAsync().ConfigureAwait(false);
        foreach (var player in this._players)
        {
            await player.DisposeAsync().ConfigureAwait(false);
        }

        this._world.Clock.Advance(10_000);
        Assert.That(() => this._world.Clock.RunningDelays, Is.Zero.After(5000, 5));
        Assert.That(this._world.Logger.Errors, Is.Empty);
    }

    /// <summary>However they are drawn, the groups follow the rules.</summary>
    /// <param name="count">The number of bots.</param>
    [TestCase(0)]
    [TestCase(1)]
    [TestCase(2)]
    [TestCase(3)]
    [TestCase(10)]
    [TestCase(60)]
    public void Compose(int count)
    {
        var sizes = new HashSet<int>();
        for (var seed = 0; seed < 50; seed++)
        {
            var numbers = new Random(seed);
            var members = Enumerable.Range(0, count).Select(_ => new BotPartyCandidate(null!, new((byte)(4 * numbers.Next(7)), numbers.Next(2)), numbers.Next(100, 130))).ToList();
            var groups = BotPartyComposer.Compose(members, new SystemRandomSource(numbers));
            Assert.That(groups.SelectMany(x => x).Distinct<object>(ReferenceEqualityComparer.Instance).Count(), Is.EqualTo(groups.Sum(x => x.Count)));
            Assert.That(groups.Sum(x => x.Count), Is.LessThanOrEqualTo((int)(count * 0.8)));
            foreach (var group in groups)
            {
                sizes.Add(group.Count);
                Assert.That(group.Count, Is.InRange(2, 4));
                Assert.That(group.Select(x => x.Build), Is.Unique);
                Assert.That(group.Max(x => x.Level) - group.Min(x => x.Level), Is.LessThanOrEqualTo(12));
                Assert.That(group[0], Is.EqualTo(group.OrderBy(x => x.Build.IsSupportElf).ThenByDescending(x => x.Level).First()));
            }
        }

        Assert.That(sizes, Is.EquivalentTo(count switch { < 3 => Array.Empty<int>(), 3 => [2], _ => [2, 3, 4] }));
    }

    /// <summary>With equal levels and enough builds, 80 of 100 bots are in a party, and each elf who helps has an own one.</summary>
    [Test]
    public void ComposeAll()
    {
        for (var seed = 0; seed < 20; seed++)
        {
            var members = Enumerable.Range(0, 100).Select(x => new BotPartyCandidate(null!, new((byte)(4 * (x % 7)), x / 7 % 2), 100)).ToList();
            var groups = BotPartyComposer.Compose(members, new SystemRandomSource(new Random(seed)));
            Assert.That(groups.Sum(x => x.Count), Is.InRange(78, 80));
            Assert.That(groups.Count(x => x.Any(y => y.Build.IsSupportElf)), Is.EqualTo(7));
        }
    }

    /// <summary>All members are shuffled, also the first and the last one.</summary>
    [Test]
    public void ComposeShuffles()
    {
        var members = new byte[] { 0, 4, 12, 16, 20 }.Select(x => new BotPartyCandidate(null!, new(x, 0), 100)).ToList();
        var groups = BotPartyComposer.Compose(members, new SystemRandomSource(new LowestRandom()));
        Assert.That(groups.Select(x => string.Join(' ', x.Select(y => members.IndexOf(y)))), Is.EqualTo(new[] { "1 2", "3 4" }));
    }

    /// <summary>How near the levels have to be.</summary>
    /// <param name="first">A level.</param>
    /// <param name="second">The other one.</param>
    /// <param name="isExpected">Whether they are near enough.</param>
    [TestCase(100, 112, true)]
    [TestCase(113, 100, false)]
    [TestCase(100, 88, true)]
    public void LevelGap(double first, double second, bool isExpected) => Assert.That(BotPartyPolicy.IsLevelGapAllowed(first, second), Is.EqualTo(isExpected));

    /// <summary>The parties are made anew, but who is with a player stays there.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task FormAsync()
    {
        var bots = await this.SpawnAsync((4, "Aa", 100), (8, "Bb", 101), (12, "Cc", 102), (16, "Dd", 103), (0, "Ee", 104)).ConfigureAwait(false);
        var human = await this.EnterAsync(100).ConfigureAwait(false);
        await new PartyRequestAction().HandlePartyRequestAsync(human, bots[4]).ConfigureAwait(false);
        await this.PassAnswerTimeAsync().ConfigureAwait(false);
        Assert.That(() => human.Party, Is.Not.Null.After(2000, 5));
        var kept = human.Party!;
        Assert.That(kept.PartyList, Is.EqualTo(new Player[] { human, bots[4] }));
        for (var i = 0; i < 5; i++)
        {
            var before = bots[..4].Select(x => x.Party).Where(x => x is not null).ToList();
            await this._manager.FormPartiesAsync(this._world).ConfigureAwait(false);
            Assert.That(bots[4].Party, Is.SameAs(kept));
            var parties = bots[..4].Select(x => x.Party).Where(x => x is not null).Distinct().ToList();
            Assert.That(parties, Has.Count.EqualTo(1));
            Assert.That(parties[0]!.PartyList, Has.Count.InRange(2, 3));
            Assert.That(before, Has.None.SameAs(parties[0]));
            Assert.That(before.All(x => x!.IsClosed), Is.True);
            Assert.That(parties[0]!.PartyMaster, Is.EqualTo(parties[0]!.PartyList.Cast<Player>().MaxBy(x => x.Attributes![Stats.Level])));
        }
    }

    /// <summary>Those of another game, and the dead ones, aren't taken.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task FormWithoutDeadAsync()
    {
        var bots = await this.SpawnAsync((4, "Aa", 100), (8, "Bb", 101), (12, "Cc", 102)).ConfigureAwait(false);
        await this._manager.FormPartiesAsync(new PlayerWorld()).ConfigureAwait(false);
        Assert.That(bots.Select(x => x.Party), Is.All.Null);
        await bots[0].KillInstantlyAsync().ConfigureAwait(false);
        await this._manager.FormPartiesAsync(this._world).ConfigureAwait(false);
        Assert.That(bots.Select(x => x.Party), Is.All.Null, "Two are left, and less than two of them should be in a party.");
    }

    /// <summary>A bot goes with a player who asks, whatever the levels and the sizes of the parties are.</summary>
    /// <param name="case">What's special.</param>
    /// <param name="isExpected">Whether it goes.</param>
    /// <returns>The task.</returns>
    [TestCase("alone", true)]
    [TestCase("level", true)]
    [TestCase("member", true)]
    [TestCase("leader", true)]
    [TestCase("not the leader", false)]
    [TestCase("full", false)]
    [TestCase("dead", false)]
    [TestCase("revenge", false)]
    [TestCase("leader of as many", true)]
    [TestCase("with a player", false)]
    [TestCase("asked by a bot", false)]
    public async Task RequestAsync(string @case, bool isExpected)
    {
        var bots = await this.SpawnAsync((4, "Aa", 100), (8, "Bb", 101), (12, "Cc", 102)).ConfigureAwait(false);
        var human = await this.EnterAsync(@case == "level" ? 113 : 112).ConfigureAwait(false);
        var other = await this.EnterAsync(100).ConfigureAwait(false);
        switch (@case)
        {
            case "member":
                this._world.PartyManager.CreateParty(bots[1], bots[0])!.Add(bots[2]);
                break;
            case "leader":
                this._world.PartyManager.CreateParty(bots[0], bots[1]);
                break;
            case "leader of as many":
                this._world.PartyManager.CreateParty(bots[0], bots[1]);
                this._world.PartyManager.CreateParty(human, other);
                break;
            case "not the leader":
                this._world.PartyManager.CreateParty(other, human);
                break;
            case "full":
                this._world.Configuration.MaximumPartySize = 2;
                this._world.PartyManager.CreateParty(human, other);
                break;
            case "dead":
                await bots[0].TakeHitAsync(new HitResult(new HitInfo(100_000, 0, default)), TestCombatant.Monster()).ConfigureAwait(false);
                break;
            case "revenge":
                bots[0].Navigator.OnKilledByPlayer(this._world.SecondMap.Definition, default);
                break;
            case "with a player":
                this._world.PartyManager.CreateParty(other, bots[0]);
                break;
            case "asked by a bot":
                human.Account!.IsBot = true;
                this._world.PartyManager.CreateParty(bots[1], bots[0]);
                break;
            default:
                break;
        }

        var before = bots[0].Party;
        await new PartyRequestAction().HandlePartyRequestAsync(human, bots[0]).ConfigureAwait(false);
        Assert.That(BotPartyHandler.TryScheduleAccept(bots[0], human), Is.False, "It has been asked already, or it doesn't go.");
        Assert.That(bots[0].Party, Is.SameAs(before), "It takes its time.");
        await this.PassAnswerTimeAsync().ConfigureAwait(false);
        Assert.That(() => human.Party is { } party && bots[0].Party == party, Is.EqualTo(isExpected).After(2000, 5));
        Assert.That(bots[0].Party, isExpected ? Is.Not.Null.And.SameAs(human.Party) : Is.SameAs(before));
        Assert.That(before?.PartyList.Contains(bots[0]) is true, Is.EqualTo(before is not null && !isExpected));
    }

    /// <summary>What has changed until the bot answers counts.</summary>
    /// <param name="change">What has changed.</param>
    /// <returns>The task.</returns>
    [TestCase("party")]
    [TestCase("gone")]
    public async Task ChangedAsync(string change)
    {
        var bot = (await this.SpawnAsync((4, "Aa", 100)).ConfigureAwait(false))[0];
        var human = await this.EnterAsync(100).ConfigureAwait(false);
        var other = await this.EnterAsync(100).ConfigureAwait(false);
        Assert.That(BotPartyHandler.TryScheduleAccept(bot, human), Is.True);
        if (change == "party")
        {
            this._world.PartyManager.CreateParty(other, human);
        }
        else
        {
            await human.DisconnectAsync().ConfigureAwait(false);
        }

        await this.PassAnswerTimeAsync().ConfigureAwait(false);
        await Task.Delay(50).ConfigureAwait(false);
        Assert.That(bot.Party, Is.Null);
        Assert.That(() => BotPartyHandler.TryScheduleAccept(bot, other), Is.EqualTo(true).After(2000, 5), "It can be asked again.");
    }

    /// <summary>Lets the time pass until a bot answers; that's between two and five seconds.</summary>
    private async Task PassAnswerTimeAsync()
    {
        for (var i = 0; i < 26; i++)
        {
            this._world.Clock.Advance(200);
            await Task.Delay(2).ConfigureAwait(false);
        }
    }

    private async Task<BotPlayer[]> SpawnAsync(params (int Class, string Name, int Level)[] bots)
    {
        using (var context = this._world.PersistenceContextProvider.CreateNewPlayerContext(this._world.Configuration))
        {
            var account = context.CreateNew<Account>();
            (account.LoginName, account.PasswordHash, account.IsBot) = ("bot0001", "-", true);
            for (byte i = 0; i < bots.Length; i++)
            {
                var character = this.Create(bots[i].Name, bots[i].Level, i);
                character.CharacterClass = this.GetClass((byte)bots[i].Class);
                account.Characters.Add(character);
            }

            Assert.That(await context.SaveChangesAsync().ConfigureAwait(false), Is.True);
        }

        for (byte i = 0; i < bots.Length; i++)
        {
            Assert.That(await this._manager.SpawnBotAsync(this._world, "bot0001", i).ConfigureAwait(false), Is.True);
        }

        return [.. this._manager.Bots.OrderBy(x => x.Name, StringComparer.Ordinal)];
    }

    private Character Create(string name, int level, byte slot)
    {
        this._world.StoredValues.Clear();
        this._world.StoredValues.Add((Stats.Level, level));
        var result = this._world.Character();
        (result.Name, result.CharacterSlot) = (name, slot);
        return result;
    }

    /// <summary>Gets a class which only has another number.</summary>
    private Model.CharacterClass GetClass(byte number)
    {
        if (this._world.Configuration.CharacterClasses.FirstOrDefault(x => x.Number == number && x != this._world.Class) is Model.CharacterClass known)
        {
            return known;
        }

        var result = new Model.CharacterClass { Id = Guid.NewGuid(), Number = number, Name = "Class " + number };
        foreach (var value in this._world.Class.StatAttributes)
        {
            result.StatAttributes.Add(value);
        }

        foreach (var value in this._world.Class.BaseAttributeValues)
        {
            result.BaseAttributeValues.Add(value);
        }

        foreach (var value in this._world.Class.AttributeCombinations)
        {
            result.AttributeCombinations.Add(value);
        }

        this._world.Configuration.CharacterClasses.Add(result);
        return result;
    }

    private async Task<Player> EnterAsync(int level)
    {
        var (player, _) = await this._world.EnterAsync(this.Create("Human" + this._players.Count, level, 0)).ConfigureAwait(false);
        this._players.Add(player);
        return player;
    }

    /// <summary>Always draws the lowest number.</summary>
    private sealed class LowestRandom : Random
    {
        public override int Next(int minValue, int maxValue) => minValue;
    }
}
