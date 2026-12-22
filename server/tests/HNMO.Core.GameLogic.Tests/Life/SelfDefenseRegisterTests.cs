// <copyright file="SelfDefenseRegisterTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.Threading;
using HNMO.DataModel.Entities;

/// <summary>
/// Tests who may defend against whom, and for how long. The rules are the same in all realms.
/// </summary>
[TestFixture]
internal class SelfDefenseRegisterTests
{
    private static readonly PvpSituation OpenField = new(new PvpParticipant(), new PvpParticipant());

    private ThreadSafeClock _clock = null!;
    private SelfDefenseRegister<string> _register = null!;

    [SetUp]
    public void SetUp()
    {
        this._clock = new ThreadSafeClock();
        this._register = new SelfDefenseRegister<string>(this._clock);
    }

    [Test]
    public void SelfDefenseLastsOneMinute()
    {
        Assert.That(this.Hit("A", "B"), Is.EqualTo(new SelfDefenseNotice<string>(true, "A", "B")));

        this._clock.Advance(59.999);
        Assert.That(this._register.IsActive("A", "B"), Is.True);
        Assert.That(this._register.IsActive("B", "A"), Is.False);

        this._clock.Advance(0.001);
        Assert.That(this._register.IsActive("A", "B"), Is.False);
        Assert.That(this._register.RemoveExpired(), Is.Empty, "the exact end is not yet over for the clean-up");

        this._clock.Advance(0.001);
        Assert.That(this._register.RemoveExpired(), Is.EqualTo(new[] { new SelfDefenseNotice<string>(false, "A", "B") }));
        Assert.That(this._register.RemoveExpired(), Is.Empty);
    }

    [Test]
    public void OtherTimeout()
    {
        this._register = new SelfDefenseRegister<string>(this._clock, TimeSpan.FromSeconds(5));
        this.Hit("A", "B");
        this._clock.Advance(5);

        Assert.That(this._register.IsActive("A", "B"), Is.False);
    }

    [Test]
    public void FurtherHitsExtendWithoutAMessage()
    {
        this.Hit("A", "B");
        this._clock.Advance(40);
        Assert.That(this.Hit("A", "B"), Is.Null);
        this._clock.Advance(59);

        Assert.That(this._register.IsActive("A", "B"), Is.True);
    }

    [Test]
    public void DefenseCreatesAndExtendsNothing()
    {
        this.Hit("A", "B");
        Assert.That(this.Hit("B", "A"), Is.Null);
        Assert.That(this._register.IsActive("B", "A"), Is.False);

        this._clock.Advance(60);
        Assert.That(this._register.IsActive("A", "B"), Is.False);
        Assert.That(this.Hit("B", "A"), Is.EqualTo(new SelfDefenseNotice<string>(true, "B", "A")), "the first one is over");
    }

    [Test]
    public void ExpiredEntryIsRenewedWithoutAMessage()
    {
        this.Hit("A", "B");
        this._clock.Advance(61);

        Assert.That(this.Hit("A", "B"), Is.Null);
        Assert.That(this._register.IsActive("A", "B"), Is.True);
        Assert.That(this._register.RemoveExpired(), Is.Empty);

        this._clock.Advance(61);
        this._register.RemoveExpired();
        Assert.That(this.Hit("A", "B"), Is.Not.Null, "a removed entry starts again");
    }

    [TestCase(CombatantKind.Player, CombatantKind.Player, true)]
    [TestCase(CombatantKind.SummonedMonster, CombatantKind.Player, true)]
    [TestCase(CombatantKind.Pet, CombatantKind.Player, true)]
    [TestCase(CombatantKind.Monster, CombatantKind.Player, false)]
    [TestCase(CombatantKind.Trap, CombatantKind.Player, false)]
    [TestCase(CombatantKind.SiegeStructure, CombatantKind.Player, false)]
    [TestCase(CombatantKind.Player, CombatantKind.Trap, false)]
    [TestCase(CombatantKind.Player, CombatantKind.SiegeStructure, false)]
    [TestCase(CombatantKind.Player, CombatantKind.SummonedMonster, true)]
    [TestCase(CombatantKind.Player, CombatantKind.Pet, false)]
    [TestCase(CombatantKind.Player, CombatantKind.Monster, false)]
    [TestCase(CombatantKind.SummonedMonster, CombatantKind.SummonedMonster, true)]
    public void OwnersTakePart(CombatantKind attacker, CombatantKind target, bool starts)
    {
        this._register.OnHit(new(attacker, "A"), new(target, "B"), OpenField, 1, 0, false);

        Assert.That(this._register.IsActive("A", "B"), Is.EqualTo(starts));
    }

    [Test]
    public void NobodyDefendsAgainstThemselvesOrAgainstNobody()
    {
        Assert.That(this._register.OnHit(new(CombatantKind.Player, "A"), new(CombatantKind.SummonedMonster, "A"), OpenField, 1, 0, false), Is.Null);
        Assert.That(this._register.OnHit(new(CombatantKind.SummonedMonster, null), new(CombatantKind.Player, "A"), OpenField, 1, 0, false), Is.Null);
        Assert.That(this._register.OnHit(new(CombatantKind.Player, "A"), new(CombatantKind.SummonedMonster, null), OpenField, 1, 0, false), Is.Null);
        Assert.That(this._register.CanArrangeDuel("A", "B"), Is.True);
    }

    [TestCase(0u, 0u, false, false)]
    [TestCase(1u, 0u, false, true)]
    [TestCase(0u, 1u, false, true)]
    [TestCase(1u, 1u, true, false)]
    public void OnlyDirectDamageCounts(uint health, uint shield, bool isReflected, bool starts)
    {
        this._register.OnHit(new(CombatantKind.Player, "A"), new(CombatantKind.Player, "B"), OpenField, health, shield, isReflected);

        Assert.That(this._register.IsActive("A", "B"), Is.EqualTo(starts));
    }

    [Test]
    public void ExemptFightNeitherStartsNorExtends()
    {
        var exempt = OpenField with { AreRivalGuilds = true };
        Assert.That(this.Hit("A", "B", exempt), Is.Null);
        Assert.That(this._register.IsActive("A", "B"), Is.False);

        this.Hit("A", "B");
        this._clock.Advance(30);
        this.Hit("A", "B", exempt);
        this._clock.Advance(30);
        Assert.That(this._register.IsActive("A", "B"), Is.False);
    }

    [Test]
    public void KillOfTheAggressorIsJustified([Values] HeroState state)
    {
        this.Hit("A", "B");
        var isMinorOutlawAtMost = state is not (HeroState.PlayerKiller1stStage or HeroState.PlayerKiller2ndStage);

        Assert.That(this._register.IsJustifiedKill("B", "A", state), Is.EqualTo(isMinorOutlawAtMost));
        Assert.That(this._register.IsJustifiedKill("A", "B", state), Is.False);
        this._clock.Advance(60);
        Assert.That(this._register.IsJustifiedKill("B", "A", state), Is.False);
    }

    [Test]
    public void AggressorsCannotArrangeDuels()
    {
        this.Hit("A", "B");

        Assert.That(this._register.CanArrangeDuel("A", "C"), Is.False);
        Assert.That(this._register.CanArrangeDuel("C", "A"), Is.False);
        Assert.That(this._register.CanArrangeDuel("B", "C"), Is.True);

        this._clock.Advance(60);
        Assert.That(this._register.CanArrangeDuel("A", "C"), Is.False, "the exact end still counts");
        this._clock.Advance(0.001);
        Assert.That(this._register.CanArrangeDuel("A", "C"), Is.True);
    }

    [Test]
    public void VictimReadsFirst()
    {
        var start = new SelfDefenseNotice<string>(true, "A", "B");
        var end = start with { IsStart = false };

        Assert.That(start.Receivers, Is.EqualTo(new[] { "B", "A" }));
        Assert.That(end.Receivers, Is.EqualTo(new[] { "B", "A" }));
        Assert.That(start.TextParameters, Is.EqualTo(new[] { "A", "B" }));
        Assert.That(end.TextParameters, Is.EqualTo(new[] { "B", "A" }));
    }

    [Test]
    public void RandomFightsFollowASimpleModel()
    {
        var random = new Random(604);
        string[] players = ["A", "B", "C", "D"];
        var lastHits = new Dictionary<string, long>();
        long now = 0;
        for (var i = 0; i < 20_000; i++)
        {
            var step = random.Next(0, 20);
            now += step;
            this._clock.Advance(step);
            if (random.Next(10) == 0)
            {
                var over = lastHits.Where(hit => now - hit.Value > 60).Select(hit => hit.Key).ToList();
                Assert.That(this._register.RemoveExpired().Select(notice => notice.Aggressor + notice.Victim), Is.EquivalentTo(over));
                over.ForEach(key => lastHits.Remove(key));
            }

            var aggressor = players[random.Next(4)];
            var victim = players[random.Next(4)];
            var isIgnored = aggressor == victim || IsActive(victim + aggressor);
            var isNew = !isIgnored && !lastHits.ContainsKey(aggressor + victim);
            Assert.That(this.Hit(aggressor, victim) is not null, Is.EqualTo(isNew));
            if (!isIgnored)
            {
                lastHits[aggressor + victim] = now;
            }

            foreach (var pair in players.SelectMany(first => players.Select(second => (first, second))))
            {
                Assert.That(this._register.IsActive(pair.first, pair.second), Is.EqualTo(IsActive(pair.first + pair.second)));
            }
        }

        bool IsActive(string pair) => lastHits.TryGetValue(pair, out var hit) && now - hit < 60;
    }

    /// <summary>Every start has its end, also when several threads hit while another one cleans up.</summary>
    /// <returns>The task of the test.</returns>
    [Test]
    public async Task EveryStartHasOneEndUnderLoadAsync()
    {
        const int EnoughStarts = 1_000;
        string[] players = ["A", "B", "C", "D"];
        var startCount = 0;
        var isDone = false;
        var attacks = Enumerable.Range(0, 3).Select(seed => Task.Run(() =>
        {
            var random = new Random(606 + seed);
            var starts = new List<string>();
            while (!Volatile.Read(ref isDone))
            {
                if (this.Hit(players[random.Next(4)], players[random.Next(4)]) is { } notice)
                {
                    starts.Add(notice.Aggressor + notice.Victim);
                    Interlocked.Increment(ref startCount);
                }

                Thread.SpinWait(5);
            }

            return starts;
        })).ToArray();

        var ends = new List<string>();
        try
        {
            while (Volatile.Read(ref startCount) < EnoughStarts && !attacks.Any(attack => attack.IsCompleted))
            {
                this._clock.Advance(20);
                CleanUp();
            }
        }
        finally
        {
            Volatile.Write(ref isDone, true);
        }

        var allStarts = (await Task.WhenAll(attacks).ConfigureAwait(false)).SelectMany(starts => starts);
        this._clock.Advance(61);
        CleanUp();
        Assert.That(ends.CountBy(pair => pair), Is.EquivalentTo(allStarts.CountBy(pair => pair)));

        void CleanUp() => ends.AddRange(this._register.RemoveExpired().Select(notice => notice.Aggressor + notice.Victim));
    }

    private SelfDefenseNotice<string>? Hit(string attacker, string target, PvpSituation? situation = null)
        => this._register.OnHit(new(CombatantKind.Player, attacker), new(CombatantKind.Player, target), situation ?? OpenField, 1, 0, false);
}
