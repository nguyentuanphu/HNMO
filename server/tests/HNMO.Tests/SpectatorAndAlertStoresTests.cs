// <copyright file="SpectatorAndAlertStoresTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using System.Collections.Generic;
using System.Linq;
using HNMO.GameLogic.Offline;
using HNMO.GameServer;
using HNMO.Interfaces;
using NUnit.Framework;

/// <summary>
/// Focused tests for <see cref="SpectatorSessionManager"/>, <see cref="LiveAlertSubscriptionStore"/>,
/// and <see cref="LiveDailyHistoryStore"/>.
/// </summary>
[TestFixture]
public sealed class SpectatorAndAlertStoresTests
{
    /// <summary>Verifies per-character cap (2) and freeing on dispose across all 4 realms.</summary>
    /// <param name="realm">Realm key.</param>
    [TestCase("s6")]
    [TestCase("s9")]
    [TestCase("arena")]
    [TestCase("classic")]
    public void SpectatorManager_EnforcesPerCharacterCapAndFreesOnDispose(string realm)
    {
        var manager = new SpectatorSessionManager(maxPerCharacter: 2, maxPerRealm: 50, maxDuration: TimeSpan.FromMinutes(10));
        var now = new DateTimeOffset(2026, 12, 20, 0, 0, 0, TimeSpan.Zero);

        var j1 = manager.TryJoin(realm, "acct1", "Hero", nowUtc: now);
        var j2 = manager.TryJoin(realm, "acct2", "Hero", nowUtc: now);
        var j3 = manager.TryJoin(realm, "acct3", "Hero", nowUtc: now);

        Assert.That(j1.Accepted, Is.True);
        Assert.That(j2.Accepted, Is.True);
        Assert.That(j3.Accepted, Is.False);
        Assert.That(j3.ErrorCode, Is.EqualTo(LiveErrorCodes.SpectatorLimitReached));
        Assert.That(manager.CountForCharacter(realm, "Hero", now), Is.EqualTo(2));

        j1.Session!.Dispose();
        var j4 = manager.TryJoin(realm, "acct4", "Hero", nowUtc: now);
        Assert.That(j4.Accepted, Is.True);
        Assert.That(manager.CountForCharacter(realm, "Hero", now), Is.EqualTo(2));
    }

    /// <summary>Verifies per-realm cap (50) refuses the 51st viewer.</summary>
    [Test]
    public void SpectatorManager_EnforcesPerRealmCap()
    {
        var manager = new SpectatorSessionManager(maxPerCharacter: 2, maxPerRealm: 50, maxDuration: TimeSpan.FromMinutes(10));
        var now = DateTimeOffset.UtcNow;

        for (var i = 0; i < 50; i++)
        {
            var res = manager.TryJoin("s6", $"acct{i}", $"Hero{i}", nowUtc: now);
            Assert.That(res.Accepted, Is.True, $"Expected viewer {i + 1} to be accepted.");
        }

        var overflow = manager.TryJoin("s6", "acct50", "Hero50", nowUtc: now);
        Assert.That(overflow.Accepted, Is.False);
        Assert.That(overflow.ErrorCode, Is.EqualTo(LiveErrorCodes.SpectatorLimitReached));
        Assert.That(manager.CountForRealm("s6", now), Is.EqualTo(50));
    }

    /// <summary>Verifies 10-minute session expiration prunes stale spectators and blocks frame sends.</summary>
    [Test]
    public void SpectatorManager_ExpiresAfterMaxDuration()
    {
        var manager = new SpectatorSessionManager(maxPerCharacter: 2, maxPerRealm: 50, maxDuration: TimeSpan.FromMinutes(10));
        var start = new DateTimeOffset(2026, 12, 20, 1, 0, 0, TimeSpan.Zero);
        var received = 0;
        var join = manager.TryJoin("s9", "acct1", "Mage", _ => received++, nowUtc: start);
        Assert.That(join.Accepted, Is.True);

        byte[] moveFrame = [0xC1, 0x06, 0x15, 0x01, 0x02, 0x03]; // ObjectMoved (allowlisted)
        Assert.That(manager.BroadcastServerFrame("s9", "Mage", moveFrame, start.AddMinutes(5)), Is.EqualTo(1));
        Assert.That(received, Is.EqualTo(1));

        Assert.That(manager.BroadcastServerFrame("s9", "Mage", moveFrame, start.AddMinutes(10)), Is.EqualTo(0));
        Assert.That(received, Is.EqualTo(1));
        Assert.That(manager.CountForRealm("s9", start.AddMinutes(10)), Is.EqualTo(0));
    }

    /// <summary>Verifies allowlist forwards world/movement frames and blocks chat/vault/trade/auth/inventory frames.</summary>
    [Test]
    public void SpectatorManager_FiltersFramesThroughAllowlist()
    {
        var manager = new SpectatorSessionManager();
        var now = DateTimeOffset.UtcNow;
        var received = new List<byte[]>();
        var join = manager.TryJoin("classic", "acct1", "Elf", f => received.Add(f.ToArray()), nowUtc: now);
        Assert.That(join.Accepted, Is.True);

        byte[] c1Move = [0xC1, 0x06, 0x15, 0x01, 0x02, 0x03];
        byte[] c2Scope = [0xC2, 0x00, 0x06, 0x12, 0x01, 0x00];
        Assert.That(manager.BroadcastServerFrame("classic", "Elf", c1Move, now), Is.EqualTo(1));
        Assert.That(manager.BroadcastServerFrame("classic", "Elf", c2Scope, now), Is.EqualTo(1));

        byte[] blockedCodes = [0x00, 0x02, 0x0D, 0x30, 0x31, 0x36, 0x37, 0x3F, 0x41, 0x51, 0xF1, 0xF3, 0xF4];
        foreach (var code in blockedCodes)
        {
            byte[] frame = [0xC1, 0x05, code, 0xAA, 0xBB];
            Assert.That(manager.BroadcastServerFrame("classic", "Elf", frame, now), Is.EqualTo(0), $"Opcode 0x{code:X2} must be blocked.");
        }

        Assert.That(received, Has.Count.EqualTo(2));
    }

    /// <summary>Verifies alert subscription SSRF filtering, account ownership isolation, and all 8 event types.</summary>
    [Test]
    public void AlertSubscriptionStore_EnforcesSsrfOwnershipAndEightEvents()
    {
        var store = new LiveAlertSubscriptionStore();
        var allEight = Enum.GetNames<LiveAlertEventType>();
        Assert.That(allEight, Has.Length.EqualTo(8));
        Assert.That(LiveAlertSubscriptionStore.AllowedEventNames, Is.EquivalentTo(allEight));

        var badEndpoints = new[]
        {
            "http://fcm.googleapis.com/fcm/send/insecure",
            "https://127.0.0.1/push",
            "https://localhost/push",
            "https://evil.example/steal",
        };
        foreach (var bad in badEndpoints)
        {
            var sub = new LiveAlertSubscription("alice", "s6", "Hero", bad, "p256", "auth", "en", allEight, DateTimeOffset.UtcNow);
            Assert.That(store.TrySubscribe(sub, out var error), Is.False, $"Endpoint {bad} must be rejected.");
            Assert.That(error, Is.EqualTo("invalid_push_endpoint"));
        }

        const string validEndpoint = "https://fcm.googleapis.com/fcm/send/valid-token-123";
        var aliceSub = new LiveAlertSubscription("alice", "s6", "Hero", validEndpoint, "p256key", "authkey", "vi", allEight, DateTimeOffset.UtcNow);
        Assert.That(store.TrySubscribe(aliceSub, out var okErr), Is.True);
        Assert.That(okErr, Is.Null);

        Assert.That(store.ListForAccount("alice", "Hero"), Has.Count.EqualTo(1));
        Assert.That(store.ListForAccount("alice", "Hero")[0].Language, Is.EqualTo("vi"));
        Assert.That(store.ListForAccount("alice", "Hero")[0].Events, Has.Count.EqualTo(8));

        // Account B cannot list or remove Account A's subscription.
        Assert.That(store.ListForAccount("bob"), Is.Empty);
        Assert.That(store.Unsubscribe("bob", validEndpoint), Is.EqualTo(0));
        Assert.That(store.ListForAccount("alice"), Has.Count.EqualTo(1));

        // Account A can unsubscribe cleanly.
        Assert.That(store.Unsubscribe("alice", validEndpoint, "Hero"), Is.EqualTo(1));
        Assert.That(store.ListForAccount("alice"), Is.Empty);
    }

    /// <summary>Verifies daily history prunes cleanly to 30 Sydney-calendar days.</summary>
    [Test]
    public void DailyHistoryStore_PrunesToThirtyDays()
    {
        var store = new LiveDailyHistoryStore();
        var startDay = new DateOnly(2026, 11, 1);

        for (var i = 0; i < 35; i++)
        {
            var day = startDay.AddDays(i).ToString("yyyy-MM-dd");
            store.Upsert("alice", "Hero", new LiveDailyHistoryEntry(day, 1000 + i, 500, 100, 10, 0, 1, 3600));
        }

        var history = store.Get("alice", "Hero");
        Assert.That(history, Has.Count.EqualTo(LiveCharacterSessionTracker.MaxDailyHistoryDays));
        Assert.That(history.Select(d => d.DateSydney), Does.Not.Contain("2026-11-01"));
        Assert.That(history.Select(d => d.DateSydney), Does.Contain(startDay.AddDays(34).ToString("yyyy-MM-dd")));
    }
}
