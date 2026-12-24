// <copyright file="CastleSiegeCrownTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.CastleSiege;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.CastleSiege;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Tests.Players;
using HNMO.Interfaces;
using HNMO.Pathfinding;

/// <summary>Tests for the switches and the crown.</summary>
[TestFixture]
internal class CastleSiegeCrownTests : CastleSiegeBattleTestBase
{
    /// <summary>SMS-18: an interrupted attempt leaves at least one second.</summary>
    [TestCase(29.8, 30, 29)]
    [TestCase(28.5, 30, 28.5)]
    [TestCase(0.5, 0, 0)]
    [TestCase(0.5, 1, 0)]
    public void Interruption(double seconds, int holdTime, double expected)
    {
        var crown = new CastleSiegeCrown();
        for (var left = seconds; left > 0; left -= 2)
        {
            crown.Hold(TimeSpan.FromSeconds(Math.Min(2, left)), 30);
        }

        Assert.That(crown.AccumulatedTime.TotalSeconds, Is.EqualTo(seconds).Within(0.0001));
        crown.Interrupt(holdTime);
        Assert.That(crown.AccumulatedTime.TotalSeconds, Is.EqualTo(expected).Within(0.0001));
        crown.Reset();
        Assert.That(crown.AccumulatedTime, Is.EqualTo(TimeSpan.Zero));
    }

    [Test]
    public void Steps()
    {
        var crown = new CastleSiegeCrown();
        Assert.That(crown.Hold(TimeSpan.FromSeconds(10), 5), Is.False);
        Assert.That(crown.Hold(TimeSpan.FromSeconds(-1), 5), Is.False);
        Assert.That(crown.AccumulatedTime.TotalSeconds, Is.EqualTo(2));
        Assert.That(crown.Hold(TimeSpan.FromSeconds(1.9), 4), Is.False);
        Assert.That(crown.Hold(TimeSpan.FromSeconds(0.1), 4), Is.True);
    }

    /// <summary>Who stands there has the switch, also a defender, and keeps it until the player leaves or dies.</summary>
    [Test]
    public async Task SwitchesAsync()
    {
        await this.BeginAsync().ConfigureAwait(false);
        var (wolf, wolfViews) = await this.FightAsync("Wolf", Wolves, FirstSwitchPlace, GuildPosition.NormalMember).ConfigureAwait(false);
        var (second, _) = await this.FightAsync("Wolf2", Wolves, new(160, 202), GuildPosition.NormalMember).ConfigureAwait(false);
        var (bear, _) = await this.FightAsync("Bear", Bears, new(161, 201)).ConfigureAwait(false);
        var (guard, _) = await this.FightAsync("Guard", Owner, FirstSwitchPlace).ConfigureAwait(false);
        await this.FightAsync("Guest", 0, SecondSwitchPlace).ConfigureAwait(false);
        var (firstId, secondId) = (this.Find<NonPlayerCharacter>(217).Id, this.Find<NonPlayerCharacter>(218).Id);
        wolfViews.TakeLog();
        await this.TickAsync().ConfigureAwait(false);
        var (first, other) = wolf.Id < guard.Id ? ("Attack1 Wolves Wolf", wolf) : ("Defense Owner Guard", guard);
        Assert.That(Lines(wolfViews), Is.EqualTo(new[] { $"switch {firstId} True {first}", $"switch {secondId} True Attack2 Bears Bear" }));

        // The first one keeps it.
        await second.MoveAsync(SecondSwitchPlace).ConfigureAwait(false);
        await this.TickAsync().ConfigureAwait(false);
        Assert.That(Lines(wolfViews), Is.Empty);
        await other.MoveAsync(new(140, 200)).ConfigureAwait(false);
        await this.TickAsync().ConfigureAwait(false);
        Assert.That(Lines(wolfViews), Is.EqualTo(new[] { $"switch {firstId} True {(other == wolf ? "Defense Owner Guard" : "Attack1 Wolves Wolf")}" }));
        await wolf.MoveAsync(FirstSwitchPlace).ConfigureAwait(false);
        await guard.MoveAsync(new(140, 200)).ConfigureAwait(false);
        await bear.MoveAsync(new(162, 200)).ConfigureAwait(false);
        await this.TickAsync().ConfigureAwait(false);
        Assert.That(Lines(wolfViews), Does.Contain($"switch {secondId} True Attack1 Wolves Wolf2").And.Contain("crown True"));
        await this.TickAsync(3).ConfigureAwait(false);
        Assert.That(Lines(wolfViews), Is.Empty);
        await second.MoveAsync(new(160, 204)).ConfigureAwait(false);
        await bear.MoveAsync(new(170, 200)).ConfigureAwait(false);
        await this.TickAsync().ConfigureAwait(false);
        Assert.That(Lines(wolfViews), Is.EqualTo(new[] { $"switch {secondId} False None", "crown False" }));
        await HitAsync(wolf, guard, 1_000_000).ConfigureAwait(false);
        wolfViews.TakeLog();
        await this.TickAsync().ConfigureAwait(false);
        Assert.That(Lines(wolfViews), Is.EqualTo(new[] { $"switch {firstId} False None" }));
    }

    [Test]
    public async Task OnlyInTheBattleAsync()
    {
        await this.PrepareAsync().ConfigureAwait(false);
        var (wolf, views) = await this.FightAsync("Wolf", Wolves, FirstSwitchPlace).ConfigureAwait(false);
        await this.TickAsync(2).ConfigureAwait(false);
        Assert.That(Lines(views), Is.Empty);
        await this.BeginAsync().ConfigureAwait(false);
        await wolf.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        await wolf.MoveAsync(FirstSwitchPlace).ConfigureAwait(false);
        views.TakeLog();
        await this.TickAsync().ConfigureAwait(false);
        Assert.That(Lines(views), Has.Count.EqualTo(1));
        await this.EndAsync().ConfigureAwait(false);
        Assert.That(Lines(views), Is.EqualTo(new[] { $"switch {this.Find<NonPlayerCharacter>(217).Id} False None", "castle Owner" }));
        await this.TickAsync(2).ConfigureAwait(false);
        Assert.That(Lines(views), Is.Empty);
    }

    /// <summary>Any attacker can take the crown, but the time only counts while both switches are on the same side.</summary>
    [Test]
    public async Task CrownNeedsBothSwitchesAsync()
    {
        var (_, second, user, views) = await this.HoldSwitchesAsync(GuildPosition.NormalMember).ConfigureAwait(false);
        Assert.That((this.Battle.CrownTime, Lines(views)[0]), Is.EqualTo((TimeSpan.Zero, "crown Attempt 0")));
        await this.TickAsync(10).ConfigureAwait(false);
        Assert.That(this.Battle.CrownTime.TotalSeconds, Is.EqualTo(10));
        Assert.That(Lines(views), Is.EqualTo(Enumerable.Range(1, 10).Select(x => $"crown Attempt {x}")));
        await second.MoveAsync(new(170, 190)).ConfigureAwait(false);
        await this.TickAsync(3).ConfigureAwait(false);
        Assert.That(this.Battle.CrownTime.TotalSeconds, Is.EqualTo(10));
        Assert.That(Lines(views), Is.EqualTo(new[] { "crown Fail 10", $"switch {this.Find<NonPlayerCharacter>(218).Id} False None", "crown False" }));

        // The next attempt goes on. Somebody else who comes doesn't take the crown away.
        await second.MoveAsync(SecondSwitchPlace).ConfigureAwait(false);
        var (_, bearViews) = await this.FightAsync("Bear", Bears, CrownPlace).ConfigureAwait(false);
        await this.TickAsync().ConfigureAwait(false);
        Assert.That(Lines(views)[0], Is.EqualTo("crown Attempt 10"));
        await this.TickAsync().ConfigureAwait(false);
        Assert.That((this.Battle.CrownTime.TotalSeconds, Lines(views)[0]), Is.EqualTo((11d, "crown Attempt 11")));
        await user.MoveAsync(new(180, 220)).ConfigureAwait(false);
        bearViews.TakeLog();
        await this.TickAsync(3).ConfigureAwait(false);
        Assert.That(Lines(views), Is.EqualTo(new[] { "crown Fail 11" }));
        Assert.That(Lines(bearViews), Is.Empty);
        Assert.That(this.Battle.CrownTime.TotalSeconds, Is.EqualTo(11));
    }

    /// <summary>The defence can hold both switches, but not the crown.</summary>
    [Test]
    public async Task DefendersDontTakeTheCrownAsync()
    {
        await this.BeginAsync().ConfigureAwait(false);
        await this.FightAsync("Guard", Owner, FirstSwitchPlace).ConfigureAwait(false);
        await this.FightAsync("Guard2", Ally, SecondSwitchPlace).ConfigureAwait(false);
        var (_, views) = await this.FightAsync("Guard3", Owner, CrownPlace).ConfigureAwait(false);
        await this.TickAsync(3).ConfigureAwait(false);
        Assert.That(this.Battle.CrownTime, Is.EqualTo(TimeSpan.Zero));
        Assert.That(Lines(views), Has.None.StartsWith("crown Attempt"));
    }

    /// <summary>SMS-19: what a capture changes.</summary>
    [Test]
    public async Task CaptureAsync()
    {
        await this.StoreAsync((data, _) => (data.TaxChaos, data.TaxStore, data.TaxHunt, data.TributeMoney, data.IsHuntZoneEnabled) = (3, 2, 200_000, 45_000_000, true)).ConfigureAwait(false);
        var (first, _, master, views) = await this.HoldSwitchesAsync().ConfigureAwait(false);
        var (guard, guardViews) = await this.FightAsync("Guard", Owner, new(170, 230)).ConfigureAwait(false);
        var (bear, bearViews) = await this.FightAsync("Bear", Bears, new(171, 230)).ConfigureAwait(false);
        Assert.That(await this.Battle.SetUpLifeStoneAsync(guard).ConfigureAwait(false), Is.True);
        await this.TickAsync(29).ConfigureAwait(false);
        Assert.That(this.Battle.CrownTime.TotalSeconds, Is.EqualTo(29));
        foreach (var log in new[] { views, guardViews, bearViews })
        {
            log.TakeLog();
        }

        await this.TickAsync().ConfigureAwait(false);
        var ids = (First: this.Find<NonPlayerCharacter>(217).Id, Second: this.Find<NonPlayerCharacter>(218).Id);
        Assert.That(Lines(views), Is.EqualTo(new[] { "crown Success 30", "side Defense", $"switch {ids.First} False None", $"switch {ids.Second} False None", "crown False", "castle Wolves" }));
        Assert.That(Lines(guardViews), Does.Contain("castle Wolves").And.Contain("side Attack1"));
        Assert.That(Lines(bearViews), Does.Contain("castle Wolves").And.None.StartsWith("side"));
        Assert.That(this.Battle.CrownTime, Is.EqualTo(TimeSpan.Zero));
        Assert.That(this.Battle.Npcs.OfType<CastleSiegeLifeStone>(), Is.Empty);

        // The new owner doesn't get the time of the former one, and the defenders stay where they are.
        Assert.That((guard.Position, bear.Position, first.Position), Is.EqualTo((new Point(35, 11), new Point(35, 11), FirstSwitchPlace)));
        Assert.That((this.Battle.GetSide(master), this.Battle.GetSide(bear)), Is.EqualTo((CastleSiegeJoinSide.Defense, CastleSiegeJoinSide.Attack2)));
        Assert.That((master.HasEffect(14), master.HasEffect(15)), Is.EqualTo((true, false)));
        var data = await this.LoadAsync().ConfigureAwait(false);
        Assert.That(data.OwnerGuildId, Is.EqualTo(data.Guilds.Single(x => x.GuildName == "Wolves").GuildId));
        Assert.That((data.TaxChaos, data.TaxStore, data.TaxHunt, data.TributeMoney, data.IsHuntZoneEnabled), Is.EqualTo(((byte)0, (byte)0, 0, 0L, false)));
        Assert.That(data.Guilds.OrderBy(x => x.GuildName).Select(x => (x.GuildName, x.Side)), Is.EqualTo(new[]
        {
            ("Ally", CastleSiegeJoinSide.Attack1), ("Bears", CastleSiegeJoinSide.Attack2), ("Owner", CastleSiegeJoinSide.Attack1), ("Wolves", CastleSiegeJoinSide.Defense),
        }));
    }

    [Test]
    public async Task EndInterruptsAsync()
    {
        var (_, _, master, views) = await this.HoldSwitchesAsync().ConfigureAwait(false);
        await this.TickAsync(5).ConfigureAwait(false);
        views.TakeLog();
        await this.EndAsync().ConfigureAwait(false);
        Assert.That(Lines(views), Does.Contain("crown Fail 5").And.Contain("crown False").And.Contain("castle Owner"));
        Assert.That(this.Battle.CrownTime, Is.EqualTo(TimeSpan.Zero));
        Assert.That(master.HasEffect(15), Is.True);
        await this.GoToAsync(DayOfWeek.Saturday, "22:05").ConfigureAwait(false);
        Assert.That(master.HasEffect(15), Is.False);
    }

    private static List<string> Lines(PlayerViews views)
        => [.. views.TakeLog().Where(x => x.StartsWith("switch", StringComparison.Ordinal) || x.StartsWith("crown", StringComparison.Ordinal) || x.StartsWith("castle", StringComparison.Ordinal) || x.StartsWith("side", StringComparison.Ordinal))];

    private async Task<(Player First, Player Second, Player Master, PlayerViews MasterViews)> HoldSwitchesAsync(GuildPosition position = GuildPosition.GuildMaster)
    {
        await this.BeginAsync().ConfigureAwait(false);
        var (first, _) = await this.FightAsync("Wolf", Wolves, FirstSwitchPlace, GuildPosition.NormalMember).ConfigureAwait(false);
        var (master, views) = await this.FightAsync("Master", Wolves, CrownPlace, position).ConfigureAwait(false);
        await this.TickAsync().ConfigureAwait(false);
        Assert.That(Lines(views), Has.Count.EqualTo(1).And.None.StartsWith("crown"));
        var (second, _) = await this.FightAsync("Wolf2", Wolves, SecondSwitchPlace, GuildPosition.NormalMember).ConfigureAwait(false);
        await this.TickAsync().ConfigureAwait(false);
        return (first, second, master, views);
    }
}
