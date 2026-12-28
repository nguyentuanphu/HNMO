// <copyright file="Coverage256To270Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using System.Net;
using HNMO.GameLogic.Bots;
using HNMO.GameLogic.Offline;
using HNMO.Interfaces;
using HNMO.Persistence;
using NUnit.Framework;

/// <summary>
/// Unit tests for server coverage rows 258, 260, and 270 in <see cref="HNMO.Tests"/>.
/// </summary>
[TestFixture]
public sealed class Coverage256To270Tests
{
    /// <summary>Row 258: <see cref="BotReplies.GetAnswers"/> returns distinct EN and VI replies per topic.</summary>
    [Test]
    public void BotRepliesGetAnswersReturnsEnglishAndVietnamesePerTopic()
    {
        var viGreeting = BotReplies.GetAnswers(BotReplies.Topic.Greeting, vietnamese: true);
        var enGreeting = BotReplies.GetAnswers(BotReplies.Topic.Greeting, vietnamese: false);
        Assert.That(viGreeting, Does.Contain("chào bạn"));
        Assert.That(enGreeting, Does.Contain("hello :)"));

        var viBot = BotReplies.GetAnswers(BotReplies.Topic.AreYouABot, vietnamese: true);
        var enBot = BotReplies.GetAnswers(BotReplies.Topic.AreYouABot, vietnamese: false);
        Assert.That(viBot, Is.Not.Empty);
        Assert.That(enBot, Does.Contain("what a question :)"));

        var fallback = BotReplies.GetAnswers((BotReplies.Topic)999, vietnamese: false);
        Assert.That(fallback, Does.Contain("what do you mean?"));
    }

    /// <summary>Row 260: <see cref="HostSettingsValidator.TryParsePrivateNetwork"/> validates private/loopback IPs and CIDRs and rejects public/overbroad ranges.</summary>
    [Test]
    public void HostSettingsValidatorTryParsePrivateNetworkValidatesCidrsAndSingleIps()
    {
        Assert.That(HostSettingsValidator.TryParsePrivateNetwork("10.0.0.0/8", out var v4Cidr), Is.True);
        Assert.That(v4Cidr.PrefixLength, Is.EqualTo(8));

        Assert.That(HostSettingsValidator.TryParsePrivateNetwork("::1", out var v6Loopback), Is.True);
        Assert.That(v6Loopback.PrefixLength, Is.EqualTo(128));

        Assert.That(HostSettingsValidator.TryParsePrivateNetwork("::ffff:192.168.1.0/120", out var mapped), Is.True);
        Assert.That(mapped.BaseAddress.ToString(), Is.EqualTo("192.168.1.0"));
        Assert.That(mapped.PrefixLength, Is.EqualTo(24));

        Assert.That(HostSettingsValidator.TryParsePrivateNetwork("198.51.100.1", out _), Is.False);
        Assert.That(HostSettingsValidator.TryParsePrivateNetwork("10.0.0.0/7", out _), Is.False);
        Assert.That(HostSettingsValidator.TryParsePrivateNetwork("fc00::/6", out _), Is.False);
        Assert.That(HostSettingsValidator.TryParsePrivateNetwork(null, out _), Is.False);
    }

    /// <summary>Row 270: <see cref="LiveDailyHistoryStore.Upsert"/> validates arguments, skips stale dates, and updates matching days.</summary>
    [Test]
    public void LiveDailyHistoryStoreUpsertValidatesPrunesAndReplacesByDate()
    {
        var store = new LiveDailyHistoryStore(new InMemoryHnmoPlayerStateRowBackend());
        var today = new DateOnly(2026, 12, 28);

        Assert.Throws<ArgumentException>(() =>
            store.Upsert(string.Empty, "Hero", new LiveDailyHistoryEntry("2026-12-28", 0, 0, 0, 0, 0, 0, 0), today));
        Assert.Throws<ArgumentException>(() =>
            store.Upsert("alice", "Hero", new LiveDailyHistoryEntry("not-a-date", 0, 0, 0, 0, 0, 0, 0), today));

        // Too old -> ignored.
        var stale = today.AddDays(-LiveCharacterSessionTracker.MaxDailyHistoryDays).ToString("yyyy-MM-dd");
        store.Upsert("alice", "Hero", new LiveDailyHistoryEntry(stale, 0, 0, 0, 0, 0, 0, 0) with { ActiveSeconds = 100 }, today);
        Assert.That(store.Get("alice", "Hero", today), Is.Empty);

        // Insert and update same day.
        store.Upsert("alice", "Hero", new LiveDailyHistoryEntry("2026-12-28", 0, 0, 0, 0, 0, 0, 0) with { ActiveSeconds = 120 }, today);
        store.Upsert("alice", "Hero", new LiveDailyHistoryEntry("2026-12-28", 0, 0, 0, 0, 0, 0, 0) with { ActiveSeconds = 360 }, today);

        var items = store.Get("alice", "Hero", today);
        Assert.That(items, Has.Count.EqualTo(1));
        Assert.That(items[0].ActiveSeconds, Is.EqualTo(360));
    }
}
