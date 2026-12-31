// <copyright file="SmartBotsV2Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.GameLogic.Bots;
using HNMO.Integrity;
using HNMO.Security.Core;

/// <summary>
/// Deterministic tests for <c>SBOT-AE-01</c> (<see cref="SmartBotsV2Director"/>)
/// covering <c>SBOT-T01..T02</c>.
/// </summary>
[TestFixture]
public sealed class SmartBotsV2Tests
{
    private static EffectiveFeaturePolicyState EnabledPolicy() => new(
        FeaturePolicyStatus.Valid,
        IsVerified: true,
        EnforceFeatureGates: true,
        GlobalDisable: [],
        EnabledFeatures: [SmartBotsV2Director.FeatureSwitchKey],
        DisabledFeatures: [],
        Revision: 1,
        IssuedAt: DateTime.UtcNow.AddMinutes(-5),
        ExpiresAt: DateTime.UtcNow.AddDays(1),
        Message: "valid");

    private static EffectiveFeaturePolicyState DisabledPolicy() => new(
        FeaturePolicyStatus.Missing,
        IsVerified: false,
        EnforceFeatureGates: false,
        GlobalDisable: [],
        EnabledFeatures: [],
        DisabledFeatures: [],
        Revision: 0,
        IssuedAt: null,
        ExpiresAt: null,
        Message: "missing");

    /// <summary>SBOT-T01: Yield-to-Player waits out grace period then relocates bot to an unoccupied spot.</summary>
    [Test]
    public void SbotT01_YieldToPlayerGraceAndRelocate()
    {
        var now = new DateTimeOffset(2026, 12, 31, 2, 0, 0, TimeSpan.Zero);
        var director = new SmartBotsV2Director(EnabledPolicy, () => now);
        var policy = new SmartBotsV2Policy(Enabled: true, YieldRadiusTiles: 8, YieldGraceSeconds: 10);

        var bot = new SmartBotRuntimeState { BotId = "bot-1", MapId = 2, X = 100, Y = 100, Phase = BotActivityPhase.Hunting };
        var presences = new[]
        {
            new MapPresence("RealHero", IsBot: false, MapId: 2, X: 103, Y: 102),
        };
        var candidates = new[]
        {
            new SpotCoordinate(2, 102, 101), // occupied by RealHero
            new SpotCoordinate(2, 200, 200), // unoccupied
        };

        var first = director.EvaluateYieldToPlayer(bot, presences, candidates, policy);
        Assert.That(first.Outcome, Is.EqualTo(BotYieldOutcome.GraceCountdown));
        Assert.That(first.RelocateTarget, Is.Null);

        now = now.AddSeconds(11);
        var second = director.EvaluateYieldToPlayer(bot, presences, candidates, policy);
        Assert.Multiple(() =>
        {
            Assert.That(second.Outcome, Is.EqualTo(BotYieldOutcome.Relocate));
            Assert.That(second.RelocateTarget, Is.EqualTo(new SpotCoordinate(2, 200, 200)));
            Assert.That((bot.MapId, bot.X, bot.Y), Is.EqualTo((2, (byte)200, (byte)200)));
        });
    }

    /// <summary>SBOT-T02: Hub default OFF, dynamic population scales down as real players rise, and natural cycle transitions cleanly.</summary>
    [Test]
    public void SbotT02_DynamicPopulationAndNaturalCycle()
    {
        var disabledDirector = new SmartBotsV2Director(DisabledPolicy);
        var policy = new SmartBotsV2Policy(
            Enabled: true,
            IsClassicSeason: true,
            MinBots: 2,
            MaxBots: 20,
            MaxRealPlayersForZeroScale: 40,
            TownRestSeconds: 30,
            HuntCycleMinutes: 20);

        Assert.That(disabledDirector.IsEntitled(), Is.False);
        Assert.That(disabledDirector.ComputeTargetBotCount(0, policy), Is.EqualTo(0));

        var now = new DateTimeOffset(2026, 12, 31, 3, 0, 0, TimeSpan.Zero);
        var director = new SmartBotsV2Director(EnabledPolicy, () => now);

        var offPeakTarget = director.ComputeTargetBotCount(realPlayerCount: 0, policy);
        var midTarget = director.ComputeTargetBotCount(realPlayerCount: 20, policy);
        var peakTarget = director.ComputeTargetBotCount(realPlayerCount: 40, policy);

        Assert.Multiple(() =>
        {
            Assert.That(offPeakTarget, Is.EqualTo(20));
            Assert.That(midTarget, Is.EqualTo(11));
            Assert.That(peakTarget, Is.EqualTo(2));
            Assert.That(SmartBotsV2Director.IsWithinBounds(policy, mapId: 2, classNumber: 0), Is.True);
            Assert.That(SmartBotsV2Director.IsWithinBounds(policy, mapId: 33, classNumber: 64), Is.False);
        });

        var bot = new SmartBotRuntimeState { BotId = "bot-2", Phase = BotActivityPhase.TownRest, PhaseStartedUtc = now };
        now = now.AddSeconds(35);
        Assert.That(director.AdvanceNaturalCycle(bot, policy), Is.EqualTo(BotActivityPhase.TransitToHunt));

        now = now.AddSeconds(6);
        Assert.That(director.AdvanceNaturalCycle(bot, policy), Is.EqualTo(BotActivityPhase.Hunting));

        // Classic 0.97d ignores CC, joins BC
        Assert.That(director.AdvanceNaturalCycle(bot, policy, activeEventCode: "CC"), Is.EqualTo(BotActivityPhase.Hunting));
        Assert.That(director.AdvanceNaturalCycle(bot, policy, activeEventCode: "BC"), Is.EqualTo(BotActivityPhase.EventParticipation));
    }
}
