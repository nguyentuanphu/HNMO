// <copyright file="Batch82Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Tests.Actions;

/// <summary>Tests Batch #82: host damage modifiers for players and full end-to-end Arca Battle.</summary>
[TestFixture]
internal sealed class Batch82Tests : ActionTestBase
{
    /// <summary>Batch 82 #1: CombatDamageLimitsPlugIn applies host PvP reduction and max-damage cap to player hits.</summary>
    [Test]
    public void HostDamageModifiersApplyToPlayerAttacks()
    {
        this.World.PlugInManager.RegisterPlugIn<IFeaturePlugIn, CombatDamageLimitsPlugIn>();
        var registered = new FeaturePlugInContainer(this.World.PlugInManager).GetPlugIn<CombatDamageLimitsPlugIn>();
        Assert.That(registered, Is.Not.Null);
        registered!.Configuration = new CombatDamageLimitsConfiguration
        {
            Enabled = true,
            PvpDamageReductionPercent = 50,
            MaxDamagePerHit = 120,
        };

        var adjustments = CombatDamageLimitsPlugIn.GetAdjustments(this.World, this.Player);
        Assert.That(adjustments, Has.Count.EqualTo(1));

        // 500 PvP damage -> 50% reduction (250) -> capped at 120.
        var adjusted = adjustments[0].Adjust(
            500,
            new Attack(RealmKind.SeasonSix, this.Player, this.Player, null));
        Assert.That(adjusted, Is.EqualTo(120));
    }

    /// <summary>Batch 82 #2: full Arca Battle runs from registration through captures, kills, hold ticks, end, and winner.</summary>
    [Test]
    public void ArcaBattleRunsFromStartToWinner()
    {
        var engine = new ArcaBattleEngine();
        var t0 = new DateTime(2027, 1, 2, 16, 0, 0, DateTimeKind.Utc);

        engine.OpenRegistration(TimeSpan.FromMinutes(10));
        Assert.That(engine.Phase, Is.EqualTo(ArcaBattlePhase.Registration));

        Assert.Multiple(() =>
        {
            Assert.That(engine.TryRegister("Dragon", "Alice"), Is.True);
            Assert.That(engine.TryRegister("Dragon", "Bob"), Is.True);
            Assert.That(engine.TryRegister("Phoenix", "Carol"), Is.True);
            Assert.That(engine.TryRegister("Phoenix", "Dave"), Is.True);
        });

        Assert.That(engine.TryStartBattle(t0), Is.True);
        Assert.That(engine.Phase, Is.EqualTo(ArcaBattlePhase.Battle));
        Assert.That(engine.TryRegister("Dragon", "LateJoin"), Is.False);

        // Unregistered guild cannot score or capture.
        Assert.That(engine.TryCaptureObelisk(1, "Ghost"), Is.False);
        Assert.That(engine.RecordKill("Dragon", "Dragon"), Is.False);

        // Capture obelisk 1 for Dragon (+50), kill for Phoenix (+5), capture obelisk 2 for Phoenix (+50).
        Assert.Multiple(() =>
        {
            Assert.That(engine.TryCaptureObelisk(1, "Dragon"), Is.True);
            Assert.That(engine.RecordKill("Phoenix", "Dragon"), Is.True);
            Assert.That(engine.TryCaptureObelisk(2, "Phoenix"), Is.True);
        });

        // One mid-battle tick (+10 hold points each -> Dragon 60, Phoenix 65).
        Assert.That(engine.Tick(t0.AddMinutes(5)), Is.Null);
        Assert.Multiple(() =>
        {
            Assert.That(engine.Scoreboard.GetScore("Dragon"), Is.EqualTo(60));
            Assert.That(engine.Scoreboard.GetScore("Phoenix"), Is.EqualTo(65));
        });

        // Final tick at expiry awards hold points (+10 each -> Dragon 70, Phoenix 75) and ends the battle.
        var result = engine.Tick(t0.AddMinutes(10));
        Assert.That(result, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(engine.Phase, Is.EqualTo(ArcaBattlePhase.Ended));
            Assert.That(result!.WinnerGuild, Is.EqualTo("Phoenix"));
            Assert.That(result.WinnerScore, Is.EqualTo(75));
            Assert.That(result.RegisteredGuilds, Is.EqualTo(2));
            Assert.That(result.RegisteredMembers, Is.EqualTo(4));
            Assert.That(result.Standings[0].Key, Is.EqualTo("Phoenix"));
            Assert.That(result.Standings[1].Key, Is.EqualTo("Dragon"));
            Assert.That(engine.LastResult, Is.EqualTo(result));
        });

        // Further ticks after end return null.
        Assert.That(engine.Tick(t0.AddMinutes(15)), Is.Null);

        engine.Reset();
        Assert.Multiple(() =>
        {
            Assert.That(engine.Phase, Is.EqualTo(ArcaBattlePhase.Idle));
            Assert.That(engine.LastResult, Is.Null);
            Assert.That(engine.Roster.GuildCount, Is.Zero);
        });
    }
}
