// <copyright file="MiniGameProgressTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.World;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.NPC;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests which kills bring the next change of a mini game.</summary>
[TestFixture]
internal class MiniGameProgressTests : GameContextTestBase
{
    /// <summary>In the Blood Castle the kills are multiplied by the players at the beginning (SMS-08).</summary>
    [Test]
    public void BloodCastle()
    {
        var (gate, sorcerer) = (Npc(131), Npc(124));
        var progress = new MiniGameProgress(
            [
                Change(3, 2, KillTarget.Specific, sorcerer, true),
                Change(2, 1, KillTarget.Specific, gate, false),
                Change(1, 40, KillTarget.AnyMonster, null, true),
                Change(0, 0, KillTarget.AnyObject, null, false),
            ],
            4);
        Assert.That(progress.Begin().Single().Index, Is.EqualTo(0));
        Assert.That(this.Kill(progress, sorcerer, 159), Is.Empty);
        Assert.That(progress.MissingKills, Is.EqualTo(1));
        Assert.That(this.Kill(progress, sorcerer, 1), Is.EqualTo(new[] { 1 }));
        Assert.That(this.Kill(progress, sorcerer, 5), Is.Empty);
        Assert.That(this.Kill(progress, gate, 1), Is.EqualTo(new[] { 2 }));
        Assert.That(this.Kill(progress, sorcerer, 7), Is.Empty);
        Assert.That(this.Kill(progress, sorcerer, 1), Is.EqualTo(new[] { 3 }));
        Assert.That((progress.Next, progress.MissingKills, this.Kill(progress, sorcerer, 1).Length), Is.EqualTo(((MiniGameChangeEvent?)null, 0, 0)));
    }

    /// <summary>Changes which need no kills come together with the one before.</summary>
    [Test]
    public void WithoutKills()
    {
        var progress = new MiniGameProgress([Change(0, 1, KillTarget.AnyObject, null, false), Change(1, 0, KillTarget.AnyObject, null, false), Change(2, 1, KillTarget.AnyObject, null, false)], 1);
        Assert.That(progress.Begin(), Is.Empty);
        Assert.That(this.Kill(progress, Npc(1), 1), Is.EqualTo(new[] { 0, 1 }));
        Assert.That(progress.MissingKills, Is.EqualTo(1));
    }

    /// <summary>Players count only for any object, and a level can be necessary.</summary>
    [Test]
    public async Task TargetsAsync()
    {
        var player = await this.EnterAsync().ConfigureAwait(false);
        Assert.That(new MiniGameProgress([Change(0, 1, KillTarget.AnyObject, null, false)], 1).Count(player), Has.Count.EqualTo(1));
        Assert.That(new MiniGameProgress([Change(0, 1, KillTarget.AnyMonster, null, false)], 1).Count(player), Is.Empty);
        Assert.That(new MiniGameProgress([Change(0, 1, KillTarget.Specific, null, false)], 1).Count(player), Is.Empty);
        var change = Change(0, 1, KillTarget.AnyMonster, null, false);
        change.MinimumTargetLevel = 50;
        foreach (var (level, isCounted) in new[] { (49, false), (50, true) })
        {
            Assert.That(this.Kill(new([change], 1), Npc(1, (Stats.Level, level)), 1), Has.Length.EqualTo(isCounted ? 1 : 0));
        }
    }

    /// <summary>Summoned monsters count like all others.</summary>
    [TestCase(KillTarget.AnyObject)]
    [TestCase(KillTarget.AnyMonster)]
    public async Task SummonedAsync(KillTarget target)
    {
        var owner = await this.EnterAsync().ConfigureAwait(false);
        await owner.SummonAsync(Npc(1)).ConfigureAwait(false);
        Assert.That(new MiniGameProgress([Change(0, 1, target, null, false)], 1).Count(owner.Summon!), Has.Count.EqualTo(1));
    }

    private static Model.MiniGameChangeEvent Change(int index, short kills, KillTarget target, MonsterDefinition? definition, bool isMultiplied)
        => new() { Id = Guid.NewGuid(), Index = index, NumberOfKills = kills, Target = target, TargetDefinition = definition, MultiplyKillsByPlayers = isMultiplied };

    private int[] Kill(MiniGameProgress progress, Model.MonsterDefinition definition, int count)
    {
        var monster = new Monster(new Model.MonsterSpawnArea { X1 = 20, X2 = 20, Y1 = 20, Y2 = 20 }, definition, this.World.FirstMap, RealmKind.SeasonSix, clock: this.World.Clock);
        return [.. Enumerable.Range(0, count).SelectMany(_ => progress.Count(monster)).Select(x => x.Index)];
    }
}
