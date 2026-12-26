// <copyright file="HostFeatureRulesTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Reflection;
using HNMO.Integrity;

/// <summary>Tests for <see cref="HostFeatureRules"/>.</summary>
[TestFixture]
public class HostFeatureRulesTests
{
    private static readonly DateTimeOffset Now = new(2027, 1, 10, 12, 0, 0, TimeSpan.Zero);

    /// <summary>A linked host has every function and no limit of its own.</summary>
    [Test]
    public void LinkedHostHasEverything()
    {
        var rules = new HostFeatureRules(isLinked: true, noticeEndsUtc: null, Now);

        Assert.That(HostFeatureRules.All.Where(f => !rules.IsAllowed(f.Key)), Is.Empty);
        Assert.That(rules.PlayerLimit, Is.Null);
        Assert.That(rules.BotLimit, Is.Null);
    }

    /// <summary>A new host without a linked account has the agreed set.</summary>
    [Test]
    public void NewOfflineHostHasTheAgreedSet()
    {
        var rules = new HostFeatureRules(isLinked: false, noticeEndsUtc: null, Now);

        Assert.That(
            HostFeatureRules.All.Where(f => rules.IsAllowed(f.Key)).Select(f => f.Key),
            Is.EquivalentTo(new[] { "tailscale", "phone-play", "rates", "own-events", "gifts", "bots", "admin-team", "castle-siege", "guild-war" }));
        Assert.That(rules.PlayerLimit, Is.EqualTo(3));
        Assert.That(rules.BotLimit, Is.EqualTo(10));
    }

    /// <summary>A server which already existed keeps everything until the notice time is over, and not a moment longer.</summary>
    [Test]
    public void NoticeTimeKeepsEverythingUntilItEnds()
    {
        var before = new HostFeatureRules(false, Now.AddSeconds(1), Now);
        var after = new HostFeatureRules(false, Now, Now);

        Assert.That(before.IsNoticeTime, Is.True);
        Assert.That(before.IsAllowed(HostFeatureKeys.CashShop), Is.True);
        Assert.That(before.PlayerLimit, Is.Null);
        Assert.That(after.IsNoticeTime, Is.False);
        Assert.That(after.IsAllowed(HostFeatureKeys.CashShop), Is.False);
        Assert.That(after.PlayerLimit, Is.EqualTo(3));
    }

    /// <summary>The switch of the single host goes before the one of its kind, in both directions, also in the notice time.</summary>
    /// <param name="isLinked">Whether the host is linked.</param>
    /// <param name="forKind">The switch of the kind.</param>
    /// <param name="forHost">The switch of the host.</param>
    [Test]
    public void SwitchOfTheHostGoesFirst([Values] bool isLinked, [Values] bool forKind, [Values] bool forHost)
    {
        var kind = Switch(HostFeatureKeys.Vip, forKind) with { PlayerLimit = 5, BotLimit = 20 };
        var host = Switch(HostFeatureKeys.Vip, forHost) with { PlayerLimit = 0, BotLimit = 40 };

        Assert.That(new HostFeatureRules(isLinked, null, Now, kind).IsAllowed(HostFeatureKeys.Vip), Is.EqualTo(forKind));
        Assert.That(new HostFeatureRules(isLinked, null, Now, kind).PlayerLimit, Is.EqualTo(5));

        foreach (var end in new DateTimeOffset?[] { null, Now.AddDays(1) })
        {
            var rules = new HostFeatureRules(isLinked, end, Now, kind, host);
            Assert.That(rules.IsAllowed(HostFeatureKeys.Vip), Is.EqualTo(forHost));
            Assert.That(rules.PlayerLimit, Is.Zero);
            Assert.That(rules.BotLimit, Is.EqualTo(40));
        }
    }

    /// <summary>A key which isn't in the catalogue is an error of the program and neither opens nor locks anything.</summary>
    [Test]
    public void UnknownKeyThrows()
        => Assert.Throws<ArgumentException>(() => new HostFeatureRules(true, null, Now).IsAllowed("cashshop"));

    /// <summary>Every key is in the catalogue, once.</summary>
    [Test]
    public void EveryKeyIsInTheCatalogue()
    {
        var keys = typeof(HostFeatureKeys).GetFields(BindingFlags.Public | BindingFlags.Static).Select(f => (string)f.GetRawConstantValue()!);

        Assert.That(HostFeatureRules.All.Select(f => f.Key), Is.EquivalentTo(keys));
    }

    private static HostFeatureSwitches Switch(string key, bool isOn) => new(new Dictionary<string, bool> { [key] = isOn });
}
