// <copyright file="Batch95ArcaBattleEndTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup.Tests;

using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.PlugIns;

/// <summary>Tests Batch #95: real battle-end payout (full bag, lost connection, same end twice, two players at once).</summary>
[TestFixture]
internal sealed class Batch95ArcaBattleEndTests
{
    /// <summary>Full bag leaves winner Pending; retry when room opens grants exactly once.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task FullBagStaysPendingThenPaysOnceAsync()
    {
        var store = new SharedStore();
        var session = new ArcaBattleSession(store);
        var now = DateTime.UtcNow;
        session.OpenRegistration(TimeSpan.FromMinutes(10), "b95-fullbag");
        session.TryRegisterCharacter("HeroBag", "Win");
        session.TryStartBattle(now);
        session.Engine.TryCaptureObelisk(1, "Win");

        var attempts = 0;
        var paid1 = await session.CompleteBattleAndPayWinnersAsync((_, _, _, _) =>
        {
            attempts++;
            return Task.FromResult(false);
        }).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(paid1, Is.Zero);
            Assert.That(attempts, Is.EqualTo(1));
            Assert.That(session.GetRewardRecord("b95-fullbag", "HeroBag")!.Status, Is.EqualTo(ArcaBattleRewardStatus.Pending));
        });

        var paid2 = await session.CompleteBattleAndPayWinnersAsync((_, _, _, _) =>
        {
            attempts++;
            return Task.FromResult(true);
        }).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(paid2, Is.EqualTo(1));
            Assert.That(attempts, Is.EqualTo(2));
            Assert.That(session.GetRewardRecord("b95-fullbag", "HeroBag")!.Status, Is.EqualTo(ArcaBattleRewardStatus.Granted));
        });
    }

    /// <summary>Lost connection before commit moves record to Unknown (never retried blindly).</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task LostConnectionBeforeCommitBecomesUnknownAsync()
    {
        var store = new SharedStore();
        var session = new ArcaBattleSession(store);
        var now = DateTime.UtcNow;
        session.OpenRegistration(TimeSpan.FromMinutes(10), "b95-lost");
        session.TryRegisterCharacter("HeroLost", "Win");
        session.TryStartBattle(now);
        session.Engine.TryCaptureObelisk(1, "Win");

        var attempts = 0;
        var paid1 = await session.CompleteBattleAndPayWinnersAsync((_, _, _, _) =>
        {
            attempts++;
            throw new IOException("connection lost before commit");
        }).ConfigureAwait(false);

        var paid2 = await session.CompleteBattleAndPayWinnersAsync((_, _, _, _) =>
        {
            attempts++;
            return Task.FromResult(true);
        }).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(paid1, Is.Zero);
            Assert.That(paid2, Is.Zero);
            Assert.That(attempts, Is.EqualTo(1));
            Assert.That(session.GetRewardRecord("b95-lost", "HeroLost")!.Status, Is.EqualTo(ArcaBattleRewardStatus.Unknown));
        });
    }

    /// <summary>Calling the same battle end twice grants winners strictly once.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SameBattleEndTwiceGrantsOnceAsync()
    {
        var store = new SharedStore();
        var session = new ArcaBattleSession(store);
        var now = DateTime.UtcNow;
        session.OpenRegistration(TimeSpan.FromMinutes(10), "b95-twice");
        session.TryRegisterCharacter("HeroOnce", "Win");
        session.TryStartBattle(now);
        session.Engine.TryCaptureObelisk(1, "Win");

        var calls = 0;
        var first = await session.CompleteBattleAndPayWinnersAsync((_, _, _, _) =>
        {
            calls++;
            return Task.FromResult(true);
        }).ConfigureAwait(false);
        var second = await session.CompleteBattleAndPayWinnersAsync((_, _, _, _) =>
        {
            calls++;
            return Task.FromResult(true);
        }).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(first, Is.EqualTo(1));
            Assert.That(second, Is.Zero);
            Assert.That(calls, Is.EqualTo(1));
        });
    }

    /// <summary>Two winning players are both paid once with distinct keys, even when triggered concurrently.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TwoPlayersAtOnceAreEachPaidExactlyOnceAsync()
    {
        var store = new SharedStore();
        var session = new ArcaBattleSession(store);
        var now = DateTime.UtcNow;
        session.OpenRegistration(TimeSpan.FromMinutes(10), "b95-two");
        session.TryRegisterCharacter("HeroOne", "Win");
        session.TryRegisterCharacter("HeroTwo", "Win");
        session.TryStartBattle(now);
        session.Engine.TryCaptureObelisk(1, "Win");

        var paidKeys = new System.Collections.Concurrent.ConcurrentDictionary<string, int>(StringComparer.Ordinal);
        var results = await Task.WhenAll(
            session.CompleteBattleAndPayWinnersAsync((b, c, _, _) =>
            {
                paidKeys.AddOrUpdate(ArcaBattleSession.MakeDeliveryKey(b, c), 1, (_, v) => v + 1);
                return Task.FromResult(true);
            }).AsTask(),
            session.CompleteBattleAndPayWinnersAsync((b, c, _, _) =>
            {
                paidKeys.AddOrUpdate(ArcaBattleSession.MakeDeliveryKey(b, c), 1, (_, v) => v + 1);
                return Task.FromResult(true);
            }).AsTask()).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(results.Sum(), Is.EqualTo(2));
            Assert.That(paidKeys, Has.Count.EqualTo(2));
            Assert.That(paidKeys.Values, Is.All.EqualTo(1));
            Assert.That(session.GetRewardRecord("b95-two", "HeroOne")!.Status, Is.EqualTo(ArcaBattleRewardStatus.Granted));
            Assert.That(session.GetRewardRecord("b95-two", "HeroTwo")!.Status, Is.EqualTo(ArcaBattleRewardStatus.Granted));
        });
    }

    private sealed class SharedStore : IHnmoStateStore
    {
        private readonly Lock _lock = new();
        private readonly Dictionary<string, object?> _items = new(StringComparer.Ordinal);

        public T? Read<T>(string? fileName, string sectionKey)
            where T : class
        {
            lock (this._lock)
            {
                return this._items.TryGetValue($"{fileName}:{sectionKey}", out var v) ? v as T : null;
            }
        }

        public T Update<T>(string? fileName, string sectionKey, Func<T?, T> updater)
            where T : class
        {
            lock (this._lock)
            {
                var key = $"{fileName}:{sectionKey}";
                var next = updater(this._items.TryGetValue(key, out var v) ? v as T : null);
                this._items[key] = next;
                return next;
            }
        }
    }
}
