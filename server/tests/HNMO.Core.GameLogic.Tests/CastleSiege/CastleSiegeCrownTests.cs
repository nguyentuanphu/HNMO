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

    [Test]
    public async Task SwitchesAsync()
    {
        await this.BeginAsync().ConfigureAwait(false);
        var (wolf, wolfViews) = await this.FightAsync("Wolf", Wolves, FirstSwitchPlace, GuildPosition.NormalMember).ConfigureAwait(false);
        var (second, _) = await this.FightAsync("Wolf2", Wolves, SecondSwitchPlace, GuildPosition.NormalMember).ConfigureAwait(false);
        var (bear, _) = await this.FightAsync("Bear", Bears, SecondSwitchPlace).ConfigureAwait(false);
        var (guard, _) = await this.FightAsync("Guard", Owner, FirstSwitchPlace).ConfigureAwait(false);
        var (firstId, secondId) = (this.Find<NonPlayerCharacter>(217).Id, this.Find<NonPlayerCharacter>(218).Id);
        wolfViews.TakeLog();
        await this.TouchAsync(guard, 217).ConfigureAwait(false);
        Assert.That(wolfViews.TakeLog(), Is.Empty);
        await this.TouchAsync(wolf, 217).ConfigureAwait(false);
        Assert.That(wolf.PlayerState.CurrentState, Is.EqualTo(PlayerState.EnteredWorld));
        await this.TouchAsync(bear, 218).ConfigureAwait(false);
        Assert.That(Lines(wolfViews), Is.EqualTo(new[] { $"switch {firstId} True Attack1 Wolves Wolf", $"switch {secondId} True Attack2 Bears Bear" }));

        // The first one keeps it.
        await this.TouchAsync(second, 218).ConfigureAwait(false);
        Assert.That(Lines(wolfViews), Is.Empty);
        await bear.MoveAsync(new(170, 200)).ConfigureAwait(false);
        await this.TouchAsync(second, 218).ConfigureAwait(false);
        Assert.That(Lines(wolfViews), Is.EqualTo(new[] { $"switch {secondId} True Attack1 Wolves Wolf2", "crown True" }));
        await this.TickAsync(3).ConfigureAwait(false);
        Assert.That(Lines(wolfViews), Is.Empty);
        await second.MoveAsync(new(160, 204)).ConfigureAwait(false);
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
        await this.TouchAsync(wolf, 217).ConfigureAwait(false);
        Assert.That(Lines(views), Is.Empty);
        await this.BeginAsync().ConfigureAwait(false);
        views.TakeLog();
        await this.TouchAsync(wolf, 217).ConfigureAwait(false);
        Assert.That(Lines(views), Has.Count.EqualTo(1));
        await this.EndAsync().ConfigureAwait(false);
        Assert.That(Lines(views), Is.EqualTo(new[] { $"switch {this.Find<NonPlayerCharacter>(217).Id} False None" }));
    }

    [Test]
    public async Task CrownNeedsTheMasterAndBothSwitchesAsync()
    {
        var (first, second, master, views) = await this.HoldSwitchesAsync().ConfigureAwait(false);
        var (assistant, assistantViews) = await this.FightAsync("Assistant", Wolves, CrownPlace, GuildPosition.AssistantMaster).ConfigureAwait(false);
        var (bear, bearViews) = await this.FightAsync("Bear", Bears, CrownPlace).ConfigureAwait(false);
        foreach (var player in new[] { assistant, bear, first })
        {
            await this.TouchAsync(player, 216).ConfigureAwait(false);
        }

        Assert.That(Lines(assistantViews).Concat(Lines(bearViews)), Is.Empty);
        await this.TouchAsync(master, 216).ConfigureAwait(false);
        Assert.That(Lines(views), Is.EqualTo(new[] { "crown Attempt 0" }));
        await this.TouchAsync(master, 216).ConfigureAwait(false);
        Assert.That(Lines(views), Is.Empty);
        await this.TickAsync(10).ConfigureAwait(false);
        Assert.That((this.Battle.CrownTime.TotalSeconds, Lines(views).Count), Is.EqualTo((10d, 0)));
        await second.MoveAsync(new(170, 190)).ConfigureAwait(false);
        await this.TickAsync(3).ConfigureAwait(false);
        Assert.That(this.Battle.CrownTime.TotalSeconds, Is.EqualTo(10));
        Assert.That(Lines(views), Is.EqualTo(new[] { "crown Fail 10", $"switch {this.Find<NonPlayerCharacter>(218).Id} False None", "crown False" }));

        // The next attempt goes on, also one of another side.
        await second.MoveAsync(SecondSwitchPlace).ConfigureAwait(false);
        await this.TouchAsync(second, 218).ConfigureAwait(false);
        await this.TouchAsync(master, 216).ConfigureAwait(false);
        Assert.That(Lines(views)[^1], Is.EqualTo("crown Attempt 10"));
        await master.MoveAsync(new(180, 220)).ConfigureAwait(false);
        await this.TickAsync().ConfigureAwait(false);
        Assert.That(Lines(views), Is.EqualTo(new[] { "crown Fail 10" }));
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
        await this.TouchAsync(master, 216).ConfigureAwait(false);
        await this.TickAsync(29).ConfigureAwait(false);
        Assert.That(this.Battle.CrownTime.TotalSeconds, Is.EqualTo(29));
        foreach (var log in new[] { views, guardViews, bearViews })
        {
            log.TakeLog();
        }

        await this.TickAsync().ConfigureAwait(false);
        var ids = (First: this.Find<NonPlayerCharacter>(217).Id, Second: this.Find<NonPlayerCharacter>(218).Id);
        Assert.That(Lines(views), Is.EqualTo(new[] { "crown Success 30", $"switch {ids.First} False None", $"switch {ids.Second} False None", "crown False", "castle Wolves", "side Defense" }));
        Assert.That(Lines(guardViews), Does.Contain("castle Wolves").And.Contain("side Attack1"));
        Assert.That(Lines(bearViews), Does.Contain("castle Wolves").And.None.StartsWith("side"));
        Assert.That(this.Battle.CrownTime, Is.EqualTo(TimeSpan.Zero));
        Assert.That(this.Battle.Npcs.OfType<CastleSiegeLifeStone>(), Is.Empty);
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
        await this.TouchAsync(master, 216).ConfigureAwait(false);
        await this.TickAsync(5).ConfigureAwait(false);
        views.TakeLog();
        await this.EndAsync().ConfigureAwait(false);
        Assert.That(Lines(views), Does.Contain("crown Fail 5").And.Contain("crown False"));
        Assert.That(this.Battle.CrownTime, Is.EqualTo(TimeSpan.Zero));
        Assert.That(master.HasEffect(15), Is.False);
    }

    private static List<string> Lines(PlayerViews views)
        => [.. views.TakeLog().Where(x => x.StartsWith("switch", StringComparison.Ordinal) || x.StartsWith("crown", StringComparison.Ordinal) || x.StartsWith("castle", StringComparison.Ordinal) || x.StartsWith("side", StringComparison.Ordinal))];

    private async Task<(Player First, Player Second, Player Master, PlayerViews MasterViews)> HoldSwitchesAsync()
    {
        await this.BeginAsync().ConfigureAwait(false);
        var (first, _) = await this.FightAsync("Wolf", Wolves, FirstSwitchPlace, GuildPosition.NormalMember).ConfigureAwait(false);
        var (second, _) = await this.FightAsync("Wolf2", Wolves, SecondSwitchPlace, GuildPosition.NormalMember).ConfigureAwait(false);
        var (master, views) = await this.FightAsync("Master", Wolves, CrownPlace).ConfigureAwait(false);
        await this.TouchAsync(master, 216).ConfigureAwait(false);
        Assert.That(Lines(views), Is.Empty);
        await this.TouchAsync(first, 217).ConfigureAwait(false);
        await this.TouchAsync(second, 218).ConfigureAwait(false);
        Assert.That(Lines(views)[^1], Is.EqualTo("crown True"));
        return (first, second, master, views);
    }
}
