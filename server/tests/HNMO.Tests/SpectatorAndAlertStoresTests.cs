// <copyright file="SpectatorAndAlertStoresTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HNMO.GameLogic.Offline;
using HNMO.GameLogic.PlugIns;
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
    public void AlertSubscriptionStore_EnforcesSsrfOwnershipAndAllEvents()
    {
        var store = new LiveAlertSubscriptionStore();
        var allEvents = Enum.GetNames<LiveAlertEventType>();
        var p256 = ValidP256dh();
        var auth = ValidAuth();
        Assert.That(allEvents, Has.Length.EqualTo(10));
        Assert.That(LiveAlertSubscriptionStore.AllowedEventNames, Is.EquivalentTo(allEvents));

        var badEndpoints = new[]
        {
            "http://fcm.googleapis.com/fcm/send/insecure",
            "https://127.0.0.1/push",
            "https://localhost/push",
            "https://evil.example/steal",
            "https://user:pass@fcm.googleapis.com/fcm/send/userinfo",
            "https://fcm.googleapis.com/fcm/send/" + new string('a', 1050),
        };
        foreach (var bad in badEndpoints)
        {
            var sub = new LiveAlertSubscription("alice", "s6", "Hero", bad, p256, auth, "en", allEvents, DateTimeOffset.UtcNow);
            Assert.That(store.TrySubscribe(sub, out var error), Is.False, $"Endpoint {bad} must be rejected.");
            Assert.That(error, Is.EqualTo(LiveErrorCodes.InvalidPushEndpoint));
        }

        const string validEndpoint = "https://fcm.googleapis.com/fcm/send/valid-token-123";
        var aliceSub = new LiveAlertSubscription("alice", "s6", "Hero", validEndpoint, p256, auth, "vi", allEvents, DateTimeOffset.UtcNow);
        Assert.That(store.TrySubscribe(aliceSub, out var okErr), Is.True);
        Assert.That(okErr, Is.Null);

        Assert.That(store.ListForAccount("alice", "Hero"), Has.Count.EqualTo(1));
        Assert.That(store.ListForAccount("alice", "Hero")[0].Language, Is.EqualTo("vi"));
        Assert.That(store.ListForAccount("alice", "Hero")[0].Events, Has.Count.EqualTo(10));

        // Account B cannot list or remove Account A's subscription.
        Assert.That(store.ListForAccount("bob"), Is.Empty);
        Assert.That(store.Unsubscribe("bob", validEndpoint), Is.EqualTo(0));
        Assert.That(store.ListForAccount("alice"), Has.Count.EqualTo(1));

        // Account A can unsubscribe cleanly.
        Assert.That(store.Unsubscribe("alice", validEndpoint, "Hero"), Is.EqualTo(1));
        Assert.That(store.ListForAccount("alice"), Is.Empty);
    }

    /// <summary>Verifies <see cref="LiveAlertSubscriptionStore"/> enforces Base64URL keys, event validation, per-account cap, TTL, and feature gate.</summary>
    [Test]
    public void AlertSubscriptionStore_ValidatesKeysEventsPerAccountCapTtlAndFeatureGate()
    {
        var p256 = ValidP256dh();
        var auth = ValidAuth();
        const string endpoint = "https://fcm.googleapis.com/fcm/send/tok-cap";

        var gatedStore = new LiveAlertSubscriptionStore(isFeatureAllowed: () => false);
        Assert.That(gatedStore.TrySubscribe(new LiveAlertSubscription("alice", "s6", "Hero", endpoint, p256, auth, "en", [], DateTimeOffset.UtcNow), out var gateErr), Is.False);
        Assert.That(gateErr, Is.EqualTo(LiveErrorCodes.FeatureNotLicensed));

        var store = new LiveAlertSubscriptionStore();
        Assert.That(store.TrySubscribe(new LiveAlertSubscription("alice", "s6", "Hero", endpoint, "bad+key=", auth, "en", [], DateTimeOffset.UtcNow), out var keyErr), Is.False);
        Assert.That(keyErr, Is.EqualTo(LiveErrorCodes.InvalidRequest));
        Assert.That(store.TrySubscribe(new LiveAlertSubscription("alice", "s6", "Hero", endpoint, p256, "short", "en", [], DateTimeOffset.UtcNow), out var authErr), Is.False);
        Assert.That(authErr, Is.EqualTo(LiveErrorCodes.InvalidRequest));
        Assert.That(store.TrySubscribe(new LiveAlertSubscription("alice", "s6", "Hero", endpoint, p256, auth, "en", ["NoSuchEvent"], DateTimeOffset.UtcNow), out var evtErr), Is.False);
        Assert.That(evtErr, Is.EqualTo(LiveErrorCodes.InvalidRequest));

        var start = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);
        Assert.That(store.TrySubscribe(new LiveAlertSubscription("bob", "s6", "BobHero", "https://fcm.googleapis.com/fcm/send/bob-0", p256, auth, "en", [], start), out _), Is.True);
        for (var i = 0; i < LiveAlertSubscriptionStore.MaxSubscriptionsPerAccount; i++)
        {
            Assert.That(store.TrySubscribe(new LiveAlertSubscription("alice", "s6", "Hero", $"https://fcm.googleapis.com/fcm/send/a-{i}", p256, auth, "en", ["Died"], start), out var err, start), Is.True, $"Expected slot {i} ok, got {err}");
        }

        Assert.That(store.TrySubscribe(new LiveAlertSubscription("alice", "s6", "Hero", "https://fcm.googleapis.com/fcm/send/a-over", p256, auth, "en", ["Died"], start), out var capErr, start), Is.False);
        Assert.That(capErr, Is.EqualTo(LiveErrorCodes.SubscriptionLimitReached));
        Assert.That(store.ListForAccount("bob", nowUtc: start), Has.Count.EqualTo(1));

        // TTL expiry prunes old subscriptions.
        Assert.That(store.ListForAccount("alice", nowUtc: start + LiveAlertSubscriptionStore.SubscriptionTtl + TimeSpan.FromDays(1)), Is.Empty);
    }

    /// <summary>Verifies <see cref="LiveAlertSubscriptionStore.ForRealm"/> persists across store instances via <see cref="HnmoStateStore"/>.</summary>
    [Test]
    public void AlertSubscriptionStore_ForRealm_PersistsToDiskAndRejectsInvalidRealm()
    {
        Assert.Throws<ArgumentException>(() => LiveAlertSubscriptionStore.ForRealm("invalid"));

        var tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-i311-persist-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        var basePath = Path.Combine(tempDir, HnmoStateStore.StateFileName);
        var prev = LiveAlertSubscriptionStore.DefaultStateFilePathProviderForTests;
        LiveAlertSubscriptionStore.DefaultStateFilePathProviderForTests = _ => basePath;
        try
        {
            var store = LiveAlertSubscriptionStore.ForRealm("arena");
            const string ep = "https://fcm.googleapis.com/fcm/send/persisted-arena";
            Assert.That(store.TrySubscribe(new LiveAlertSubscription("alice", "arena", "Hero", ep, ValidP256dh(), ValidAuth(), "en", ["Died"], DateTimeOffset.UtcNow), out var err), Is.True, err);

            var reloaded = new LiveAlertSubscriptionStore(stateStore: HnmoStateStore.OpenForRealm(basePath, "arena", LiveAlertSubscriptionStore.SectionKey));
            Assert.That(reloaded.ListForAccount("alice", "Hero"), Has.Count.EqualTo(1));
            Assert.That(store.Unsubscribe("alice", ep, "Hero"), Is.EqualTo(1));
        }
        finally
        {
            LiveAlertSubscriptionStore.DefaultStateFilePathProviderForTests = prev;
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    /// <summary>Verifies frame header validation rejects encrypted <c>0xC3</c>/<c>0xC4</c>, truncated, and coalesced frames, and filters <c>0x26</c> subcodes.</summary>
    [Test]
    public void SpectatorManager_RejectsEncryptedAndMalformedFramesAndFiltersSubcodes()
    {
        Assert.Multiple(() =>
        {
            Assert.That(SpectatorSessionManager.TryExtractPacketCode([0xC3, 0x05, 0x15, 0x01, 0x02], out _), Is.False);
            Assert.That(SpectatorSessionManager.TryExtractPacketCode([0xC4, 0x00, 0x05, 0x12, 0x01], out _), Is.False);
            Assert.That(SpectatorSessionManager.TryExtractPacketCode([0xC1, 0x06, 0x15, 0x01], out _), Is.False); // Truncated
            Assert.That(SpectatorSessionManager.TryExtractPacketCode([0xC1, 0x04, 0x15, 0x01, 0xC1, 0x03, 0x12], out _), Is.False); // Coalesced
            Assert.That(SpectatorSessionManager.TryExtractPacketCode([0xC1, 0x04, 0x15, 0x01], out var code), Is.True);
            Assert.That(code, Is.EqualTo(0x15));
        });

        var now = DateTimeOffset.UtcNow;
        var manager = new SpectatorSessionManager();
        var received = new List<byte[]>();
        var join = manager.TryJoin("s6", "acct1", "Hero", f => received.Add(f.ToArray()), nowUtc: now);
        Assert.That(join.Accepted, Is.True);

        byte[] classicWalk = [0xC1, 0x04, 0x10, 0x01];
        byte[] expGained = [0xC1, 0x05, 0x16, 0x01, 0x02];
        byte[] nonexistentD8 = [0xC1, 0x04, 0xD8, 0x01];
        byte[] hpCurrent = [0xC1, 0x06, 0x26, 0xFF, 0x00, 0x10];
        byte[] hpMax = [0xC1, 0x06, 0x26, 0xFE, 0x00, 0x20];
        byte[] consumeFail = [0xC1, 0x06, 0x26, 0xFD, 0x00, 0x00];

        Assert.Multiple(() =>
        {
            Assert.That(manager.BroadcastServerFrame("s6", "Hero", classicWalk, now), Is.EqualTo(1));
            Assert.That(manager.BroadcastServerFrame("s6", "Hero", expGained, now), Is.EqualTo(0));
            Assert.That(manager.BroadcastServerFrame("s6", "Hero", nonexistentD8, now), Is.EqualTo(0));
            Assert.That(manager.BroadcastServerFrame("s6", "Hero", hpCurrent, now), Is.EqualTo(1));
            Assert.That(manager.BroadcastServerFrame("s6", "Hero", hpMax, now), Is.EqualTo(1));
            Assert.That(manager.BroadcastServerFrame("s6", "Hero", consumeFail, now), Is.EqualTo(0));
            Assert.That(join.Session!.OutboundFrames.TryRead(out var queued), Is.True);
            Assert.That(queued.Span[2], Is.EqualTo(0x10));
        });
    }

    /// <summary>Verifies throwing sinks are isolated, feature gate blocks joins/sends, invalid realm is refused, and per-account cap is enforced.</summary>
    [Test]
    public void SpectatorManager_IsolatesFaultySinkAndEnforcesFeatureGateRealmAndAccountCap()
    {
        var now = DateTimeOffset.UtcNow;
        var gated = new SpectatorSessionManager(isFeatureAllowed: () => false);
        var gatedJoin = gated.TryJoin("s6", "acct1", "Hero", nowUtc: now);
        Assert.That(gatedJoin.Accepted, Is.False);
        Assert.That(gatedJoin.ErrorCode, Is.EqualTo(LiveErrorCodes.FeatureNotLicensed));

        var disabledMgr = new SpectatorSessionManager(configProvider: () => new LiveViewConfig { Enabled = false });
        var disabledJoin = disabledMgr.TryJoin("s6", "acct1", "Hero", nowUtc: now);
        Assert.That(disabledJoin.Accepted, Is.False);
        Assert.That(disabledJoin.ErrorCode, Is.EqualTo(LiveErrorCodes.LiveViewDisabled));

        var mgr = new SpectatorSessionManager();
        Assert.That(mgr.TryJoin("bogus", "acct1", "Hero", nowUtc: now).ErrorCode, Is.EqualTo(LiveErrorCodes.InvalidRequest));
        Assert.That(mgr.TryJoin("s6", "acct1", "Hero1", nowUtc: now).Accepted, Is.True);
        Assert.That(mgr.TryJoin("s6", "acct1", "Hero2", nowUtc: now).Accepted, Is.True);
        Assert.That(mgr.TryJoin("s6", "acct1", "Hero3", nowUtc: now).ErrorCode, Is.EqualTo(LiveErrorCodes.SpectatorLimitReached));

        var healthyCount = 0;
        var faulty = mgr.TryJoin("s6", "acct2", "Target", _ => throw new InvalidOperationException("boom"), nowUtc: now);
        var healthy = mgr.TryJoin("s6", "acct3", "Target", _ => healthyCount++, nowUtc: now);
        Assert.That(faulty.Accepted && healthy.Accepted, Is.True);

        byte[] moveFrame = [0xC1, 0x06, 0x15, 0x01, 0x02, 0x03];
        Assert.That(mgr.BroadcastServerFrame("s6", "Target", moveFrame, now), Is.EqualTo(1));
        Assert.That(healthyCount, Is.EqualTo(1));
        Assert.That(faulty.Session!.IsClosed, Is.True);
    }

    /// <summary>Verifies daily history prunes cleanly to 30 Sydney-calendar days, avoids delimiter collisions, and validates dates.</summary>
    [Test]
    public void DailyHistoryStore_PrunesToThirtyDays()
    {
        var store = new LiveDailyHistoryStore();
        var today = new DateOnly(2026, 12, 20);
        var startDay = today.AddDays(-34);

        for (var i = 0; i < 35; i++)
        {
            var day = startDay.AddDays(i).ToString("yyyy-MM-dd");
            store.Upsert("alice", "Hero", new LiveDailyHistoryEntry(day, 1000 + i, 500, 100, 10, 0, 1, 3600), todaySydney: today);
        }

        var history = store.Get("alice", "Hero", todaySydney: today);
        Assert.That(history, Has.Count.EqualTo(LiveCharacterSessionTracker.MaxDailyHistoryDays));
        Assert.That(history.Select(d => d.DateSydney), Does.Not.Contain(startDay.ToString("yyyy-MM-dd")));
        Assert.That(history.Select(d => d.DateSydney), Does.Contain(today.ToString("yyyy-MM-dd")));

        // Tuple keys prevent ':' delimiter collisions.
        store.Upsert("a:b", "c", new LiveDailyHistoryEntry(today.ToString("yyyy-MM-dd"), 10, 0, 0, 1, 0, 0, 60), todaySydney: today);
        store.Upsert("a", "b:c", new LiveDailyHistoryEntry(today.ToString("yyyy-MM-dd"), 99, 0, 0, 2, 0, 0, 60), todaySydney: today);
        Assert.That(store.Get("a:b", "c", todaySydney: today)[0].ExpGained, Is.EqualTo(10));
        Assert.That(store.Get("a", "b:c", todaySydney: today)[0].ExpGained, Is.EqualTo(99));

        Assert.Throws<ArgumentException>(() => store.Upsert("alice", "Hero", new LiveDailyHistoryEntry("bad-date", 1, 0, 0, 0, 0, 0, 0), todaySydney: today));

        var cfgStore = new LiveViewConfigStore();
        cfgStore.Save(new LiveViewConfig { StatsLootVipTier = -5, MaxSpectatorsPerCharacter = 99, MaxSpectatorsPerRealm = 9999, SpectatorMaxDurationSeconds = 5 });
        var saved = cfgStore.Get();
        Assert.Multiple(() =>
        {
            Assert.That(saved.StatsLootVipTier, Is.EqualTo(0));
            Assert.That(saved.MaxSpectatorsPerCharacter, Is.EqualTo(2));
            Assert.That(saved.MaxSpectatorsPerRealm, Is.EqualTo(LiveViewConfig.MaxAllowedSpectatorsPerRealm));
            Assert.That(saved.SpectatorMaxDurationSeconds, Is.EqualTo(LiveViewConfig.MinSpectatorDurationSeconds));
        });
    }

    private static string ValidP256dh()
    {
        var bytes = new byte[65];
        bytes[0] = 0x04;
        for (var i = 1; i < bytes.Length; i++) bytes[i] = 0x11;
        return Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    private static string ValidAuth()
    {
        var bytes = Enumerable.Repeat((byte)0x22, 16).ToArray();
        return Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }
}
