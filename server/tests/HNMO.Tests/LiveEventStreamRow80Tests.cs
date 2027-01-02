// <copyright file="LiveEventStreamRow80Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Globalization;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlugIns.LiveEventStream;
using HNMO.Interfaces;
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

    [Test]
    public void FormatMapName_StripsLocalizationMarkersAndFollowsReaderCulture()
    {
        var raw = new LocalizedString("Blood Castle 1||vi=Huyết Lâu 1||@src=MapNames/BloodCastle1||@stamp=dd5c69df");

        var neutral = LiveEventStreamService.FormatMapName(raw);
        var english = LiveEventStreamService.FormatMapName(raw, CultureInfo.GetCultureInfo("en"));
        var vietnamese = LiveEventStreamService.FormatMapName(raw, CultureInfo.GetCultureInfo("vi"));
        var vietnameseRegion = LiveEventStreamService.FormatMapName(raw, CultureInfo.GetCultureInfo("vi-VN"));

        Assert.Multiple(() =>
        {
            Assert.That(neutral, Is.EqualTo("Blood Castle 1"));
            Assert.That(english, Is.EqualTo("Blood Castle 1"));
            Assert.That(vietnamese, Is.EqualTo("Huyết Lâu 1"));
            Assert.That(vietnameseRegion, Is.EqualTo("Huyết Lâu 1"));
            Assert.That(neutral, Does.Not.Contain("||").And.Not.Contain("@src=").And.Not.Contain("@stamp="));
            Assert.That(vietnamese, Does.Not.Contain("||").And.Not.Contain("@src=").And.Not.Contain("@stamp="));
        });
    }
}
