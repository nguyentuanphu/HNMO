// <copyright file="SkillDelayAgilityTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlayerActions.Skills;
using HNMO.GameLogic.PlugIns;
using NUnit.Framework;

/// <summary>
/// Verifies Row 20: single-skill waiting time scales smoothly with Agility on non-Classic realms
/// (bounded to a 50% floor), while Classic keeps fixed base delays.
/// </summary>
[TestFixture]
public sealed class SkillDelayAgilityTests
{
    [Test]
    public void NoDelaySkill_AlwaysReturnsZero()
    {
        Assert.Multiple(() =>
        {
            Assert.That(SkillDelays.GetDelayForAgility(1, agility: 0, isClassic: false), Is.EqualTo(TimeSpan.Zero));
            Assert.That(SkillDelays.GetDelayForAgility(1, agility: 5000, isClassic: false), Is.EqualTo(TimeSpan.Zero));
            Assert.That(SkillDelays.GetDelayForAgility(1, agility: 5000, isClassic: true), Is.EqualTo(TimeSpan.Zero));
        });
    }

    [Test]
    public void Classic_IgnoresAgilityAndUsesFixedDelay()
    {
        const short earthshake = 62; // 10_000 ms
        var baseDelay = SkillDelays.GetDelay(earthshake);
        Assert.Multiple(() =>
        {
            Assert.That(SkillDelays.GetDelayForAgility(earthshake, agility: 0, isClassic: true), Is.EqualTo(baseDelay));
            Assert.That(SkillDelays.GetDelayForAgility(earthshake, agility: 3000, isClassic: true), Is.EqualTo(baseDelay));
            Assert.That(SkillDelays.GetDelayForAgility(earthshake, agility: 20_000, isClassic: true), Is.EqualTo(baseDelay));
        });
    }

    [Test]
    public void NonClassic_HighAgilityReducesDelayWithFloor()
    {
        const short earthshake = 62; // 10_000 ms
        var atZero = SkillDelays.GetDelayForAgility(earthshake, agility: 0, isClassic: false);
        var at2500 = SkillDelays.GetDelayForAgility(earthshake, agility: 2500, isClassic: false);
        var at5000 = SkillDelays.GetDelayForAgility(earthshake, agility: 5000, isClassic: false);
        var atMax = SkillDelays.GetDelayForAgility(earthshake, agility: 50_000, isClassic: false);

        Assert.Multiple(() =>
        {
            Assert.That(atZero.TotalMilliseconds, Is.EqualTo(10_000));
            Assert.That(at2500.TotalMilliseconds, Is.EqualTo(7_500));
            Assert.That(at5000.TotalMilliseconds, Is.EqualTo(5_000));
            Assert.That(atMax.TotalMilliseconds, Is.EqualTo(5_000));
        });
    }

    [Test]
    public async ValueTask RealmSkillCooldowns_RespectsAgilityAndClassicAsync()
    {
        const short earthshake = 62; // 10_000 ms base
        var context = GameContextTestHelper.CreateGameContext();
        var player = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
        player.SelectedCharacter!.Id = Guid.NewGuid();
        player.Attributes![Stats.TotalAgility] = 5000;

        var now = new DateTime(2027, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        var lastUses = RealmSkillCooldowns.GetLastUsesDictionary(context, player.SelectedCharacter);
        lastUses[earthshake] = now;

        var wasClassic = ClassicRules.Active;
        try
        {
            ClassicRules.Active = false;
            var activeNonClassic = RealmSkillCooldowns.GetActiveCooldowns(player, now.AddMilliseconds(4500));
            Assert.That(activeNonClassic, Has.Count.EqualTo(1));
            Assert.That(activeNonClassic[0].TotalMs, Is.EqualTo(5_000));
            Assert.That(RealmSkillCooldowns.IsCoolingDown(player, earthshake, now.AddMilliseconds(4500)), Is.False);

            ClassicRules.Active = true;
            var activeClassic = RealmSkillCooldowns.GetActiveCooldowns(player, now.AddMilliseconds(4500));
            Assert.That(activeClassic, Has.Count.EqualTo(1));
            Assert.That(activeClassic[0].TotalMs, Is.EqualTo(10_000));
            Assert.That(RealmSkillCooldowns.IsCoolingDown(player, earthshake, now.AddMilliseconds(4500)), Is.True);
        }
        finally
        {
            ClassicRules.Active = wasClassic;
        }
    }
}
