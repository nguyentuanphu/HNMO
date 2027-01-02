// <copyright file="LiveEventStreamRow80Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlugIns.LiveEventStream;
using NUnit.Framework;

/// <summary>
/// Unit tests for Row 80 live event stream coverage (all seven mini-game event types and target classification).
/// </summary>
[TestFixture]
public sealed class LiveEventStreamRow80Tests
{
    [TestCase(MiniGameType.BloodCastle)]
    [TestCase(MiniGameType.DevilSquare)]
    [TestCase(MiniGameType.ChaosCastle)]
    [TestCase(MiniGameType.IllusionTemple)]
    [TestCase(MiniGameType.Doppelganger)]
    [TestCase(MiniGameType.Kanturu)]
    [TestCase(MiniGameType.ImperialGuardian)]
    public void IsEventTypeAllowed_AllowsAllSevenMiniGameEventsByDefault(MiniGameType type)
    {
        var config = new LiveEventStreamConfiguration { Enabled = true };
        Assert.That(LiveEventStreamService.IsEventTypeAllowed(type, config), Is.True);
    }

    [Test]
    public void IsEventTypeAllowed_RespectsPerEventSwitchesAndRejectsUndefined()
    {
        var config = new LiveEventStreamConfiguration
        {
            Enabled = true,
            AllowChaosCastle = false,
            AllowIllusionTemple = false,
            AllowDoppelganger = false,
            AllowKanturu = false,
            AllowImperialGuardian = false,
        };

        Assert.Multiple(() =>
        {
            Assert.That(LiveEventStreamService.IsEventTypeAllowed(MiniGameType.BloodCastle, config), Is.True);
            Assert.That(LiveEventStreamService.IsEventTypeAllowed(MiniGameType.DevilSquare, config), Is.True);
            Assert.That(LiveEventStreamService.IsEventTypeAllowed(MiniGameType.ChaosCastle, config), Is.False);
            Assert.That(LiveEventStreamService.IsEventTypeAllowed(MiniGameType.IllusionTemple, config), Is.False);
            Assert.That(LiveEventStreamService.IsEventTypeAllowed(MiniGameType.Doppelganger, config), Is.False);
            Assert.That(LiveEventStreamService.IsEventTypeAllowed(MiniGameType.Kanturu, config), Is.False);
            Assert.That(LiveEventStreamService.IsEventTypeAllowed(MiniGameType.ImperialGuardian, config), Is.False);
            Assert.That(LiveEventStreamService.IsEventTypeAllowed(MiniGameType.Undefined, config), Is.False);
        });
    }

    [Test]
    public void ClassifyTargetKind_DistinguishesGatesAndStatues()
    {
        Assert.Multiple(() =>
        {
            Assert.That(LiveEventStreamService.ClassifyTargetKind(131), Is.EqualTo("gate"));
            Assert.That(LiveEventStreamService.ClassifyTargetKind(132), Is.EqualTo("statue"));
            Assert.That(LiveEventStreamService.ClassifyTargetKind(380), Is.EqualTo("statue"));
            Assert.That(LiveEventStreamService.ClassifyTargetKind(524), Is.EqualTo("gate"));
        });
    }
}
