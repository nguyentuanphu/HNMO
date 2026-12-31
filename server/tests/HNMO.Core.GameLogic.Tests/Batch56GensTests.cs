// <copyright file="Batch56GensTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using HNMO.DataModel.Entities;
using HNMO.GameLogic.Gens;
using HNMO.GameLogic.Tests.Gens;

/// <summary>Regression tests proving Gens monthly prize, repeat-kill limit, and minimum victim contribution rules.</summary>
[TestFixture]
internal sealed class Batch56GensTests : GensTestBase
{
    [Test]
    public async Task LeaveAndRejoinDoesNotGrantMonthlyPrizeTwiceAsync()
    {
        var rewardTime = new DateTime(2026, 3, 2, 12, 0, 0, DateTimeKind.Utc);
        this.World.Clock.Advance((rewardTime - this.World.Clock.UtcNow).TotalMilliseconds);
        var kind = this.Kind();
        (kind.Group, kind.Number, kind.Durability, kind.IsActive) = (14, 144, 5, true);
        this.World.Configuration.Items.Add(kind);

        await this.SetMemberAsync(this.Player, GensType.Duprian, 10_000, 8).ConfigureAwait(false);
        await this.TalkToAsync(543).ConfigureAwait(false);
        await this.Actions.RequestRewardAsync(this.Player, GensType.Duprian).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(this.Views.TakeLog(), Does.Contain("reward: Success"));
            Assert.That(this.Player.Inventory!.Items.Count(x => x.Definition is { Group: 14, Number: 144 }), Is.EqualTo(3));
        });

        await this.Actions.LeaveAsync(this.Player).ConfigureAwait(false);
        Assert.That(this.Views.TakeLog(), Does.Contain("leave: Success"));

        await this.TalkToAsync(544).ConfigureAwait(false);
        await this.Actions.JoinAsync(this.Player, GensType.Vanert).ConfigureAwait(false);
        Assert.That(this.Views.TakeLog(), Does.Contain("join Vanert: Success"));

        this.Player.GensMember!.Rank = 8;
        await this.Actions.RequestRewardAsync(this.Player, GensType.Vanert).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(this.Views.TakeLog(), Does.Contain("reward: AlreadyClaimed"));
            Assert.That(this.Player.Inventory!.Items.Count(x => x.Definition is { Group: 14, Number: 144 }), Is.EqualTo(3));
        });
    }

    [Test]
    public async Task RepeatKillAtAbuseLimitChangesNeitherSideAsync()
    {
        this.Settings.AbuseLimitKillCount = 3;
        await this.SetMemberAsync(this.Player, GensType.Duprian, 100).ConfigureAwait(false);
        var (victim, _) = await this.EnterMemberAsync(GensType.Vanert, 100).ConfigureAwait(false);

        await GensRegister.CountKillAsync(this.Player, victim).ConfigureAwait(false);
        await GensRegister.CountKillAsync(this.Player, victim).ConfigureAwait(false);
        var killerBefore = this.Player.GensMember!.Contribution;
        var victimBefore = victim.GensMember!.Contribution;
        this.Views.TakeLog();

        // 3rd kill hits AbuseLimitKillCount -> neither side changes.
        await GensRegister.CountKillAsync(this.Player, victim).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(this.Player.GensMember.Contribution, Is.EqualTo(killerBefore));
            Assert.That(victim.GensMember.Contribution, Is.EqualTo(victimBefore));
            Assert.That(this.Views.TakeLog(), Has.Some.Contains("too often recently"));
        });
    }

    [Test]
    public async Task BelowMinimumVictimContributionGivesWinnerNothingWhileLoserStillLosesAsync()
    {
        this.Settings.MinimumVictimContribution = 5;
        await this.SetMemberAsync(this.Player, GensType.Duprian, 100).ConfigureAwait(false);
        var (victim, _) = await this.EnterMemberAsync(GensType.Vanert, 4).ConfigureAwait(false);

        await GensRegister.CountKillAsync(this.Player, victim).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(this.Player.GensMember!.Contribution, Is.EqualTo(100));
            Assert.That(victim.GensMember!.Contribution, Is.EqualTo(1));
        });
    }
}
