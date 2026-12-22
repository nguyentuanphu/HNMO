// <copyright file="PvpSituationTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using HNMO.DataModel.Entities;

/// <summary>
/// Tests which fights have no penalty and which give no right of self-defense.
/// </summary>
[TestFixture]
internal class PvpSituationTests
{
    private static readonly PvpParticipant Nobody = new();

    private static IEnumerable<TestCaseData> Situations()
    {
        var duel = new object();
        var duelist = Nobody with { Duel = duel };
        var plain = new PvpSituation(Nobody, Nobody);
        yield return new TestCaseData(plain, false, true).SetName("Open field");
        yield return new TestCaseData(plain with { IsMapWithoutPenalty = true }, true, false).SetName("Map without penalty");
        yield return new TestCaseData(plain with { AreArenaOpponents = true }, true, false).SetName("Arena battle");
        yield return new TestCaseData(plain with { AreRivalGuilds = true }, false, false).SetName("Rival guilds");
        yield return new TestCaseData(plain with { Aggressor = duelist, Victim = duelist }, true, false).SetName("Same duel");
        yield return new TestCaseData(plain with { Aggressor = duelist, Victim = Nobody with { Duel = new object() } }, false, true).SetName("Different duels");
        yield return new TestCaseData(plain with { Aggressor = duelist }, false, true).SetName("Duelist against another player");
        yield return new TestCaseData(plain with { Victim = duelist }, false, true).SetName("Another player against a duelist");
        yield return new TestCaseData(new PvpSituation(Nobody with { SiegeSide = 1 }, Nobody with { SiegeSide = 2 }), true, false).SetName("Siege, other side");
        yield return new TestCaseData(new PvpSituation(Nobody with { SiegeSide = 1 }, Nobody with { SiegeSide = 1 }), false, true).SetName("Siege, same side");
        yield return new TestCaseData(new PvpSituation(Nobody with { SiegeSide = 1 }, Nobody), false, true).SetName("Siege, one side only");
        yield return new TestCaseData(plain with { Aggressor = Nobody with { IsInPlayerKillingGame = true } }, true, false).SetName("Aggressor in a killing game");
        yield return new TestCaseData(plain with { Victim = Nobody with { IsInPlayerKillingGame = true } }, false, true).SetName("Only the victim in a killing game");
        var gens = new PvpSituation(Nobody with { Gens = 1 }, Nobody with { Gens = 2 });
        yield return new TestCaseData(gens, false, true).SetName("Gens outside of their zone");
        yield return new TestCaseData(gens with { IsGensBattleZone = true }, true, false).SetName("Gens in their zone");
        yield return new TestCaseData(gens with { IsGensBattleZone = true, Victim = Nobody with { Gens = 1 } }, false, true).SetName("Same gens in the zone");
        yield return new TestCaseData(gens with { IsGensBattleZone = true, Victim = Nobody }, false, true).SetName("No gens in the zone");
        foreach (var state in Enum.GetValues<HeroState>())
        {
            var isOutlaw = state is HeroState.PlayerKiller1stStage or HeroState.PlayerKiller2ndStage;
            yield return new TestCaseData(plain with { Victim = new PvpParticipant(state) }, false, !isOutlaw).SetName($"Victim is {state}");
            yield return new TestCaseData(plain with { Aggressor = new PvpParticipant(state) }, false, true).SetName($"Aggressor is {state}");
        }
    }

    [TestCaseSource(nameof(Situations))]
    public void Circumstances(PvpSituation situation, bool isExempt, bool allowsSelfDefense)
    {
        Assert.That(situation.IsExemptFromPenalty, Is.EqualTo(isExempt));
        Assert.That(situation.AllowsSelfDefense, Is.EqualTo(allowsSelfDefense));
    }

    /// <summary>The kills without penalty are those against which nobody may defend, and self-defense itself.</summary>
    [TestCaseSource(nameof(Situations))]
    public void Kills(PvpSituation situation, bool isExempt, bool allowsSelfDefense)
    {
        Assert.That(situation.IsKillWithoutPenalty(false), Is.EqualTo(!allowsSelfDefense));
        Assert.That(situation.IsKillWithoutPenalty(true), Is.True);
    }
}
