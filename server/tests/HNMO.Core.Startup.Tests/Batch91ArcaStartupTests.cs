// <copyright file="Batch91ArcaStartupTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup.Tests;

using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.PlugIns;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>Tests Batch #91: host startup recovery and fixed-key reconciliation for Arca Battle rewards.</summary>
[TestFixture]
internal sealed class Batch91ArcaStartupTests
{
    /// <summary>Crash before save: InProgress -> Unknown -> lookup false -> Pending.</summary>
    [Test]
    public void CrashBeforeSaveReconcilesToPending()
    {
        var store = new SharedStore();
        var battleId = "b-before";
        var charName = "HeroA";
        var key = ArcaBattleSession.MakeDeliveryKey(battleId, charName);
        SeedInProgress(store, battleId, charName, key);

        var session = new ArcaBattleSession(store);
        var (recovered, reconciled) = session.RecoverAndReconcileOnStartup(lookup => lookup == key ? false : null);
        Assert.Multiple(() =>
        {
            Assert.That(recovered, Is.EqualTo(1));
            Assert.That(reconciled, Is.EqualTo(1));
            Assert.That(session.GetRewardRecord(battleId, charName)!.Status, Is.EqualTo(ArcaBattleRewardStatus.Pending));
        });
    }

    /// <summary>Crash after save: InProgress -> Unknown -> lookup true -> Granted (never paid twice).</summary>
    [Test]
    public void CrashAfterSaveReconcilesToGranted()
    {
        var store = new SharedStore();
        var battleId = "b-after";
        var charName = "HeroB";
        var key = ArcaBattleSession.MakeDeliveryKey(battleId, charName);
        SeedInProgress(store, battleId, charName, key);

        var session = new ArcaBattleSession(store);
        var (recovered, reconciled) = session.RecoverAndReconcileOnStartup(lookup => lookup == key ? true : false);
        Assert.Multiple(() =>
        {
            Assert.That(recovered, Is.EqualTo(1));
            Assert.That(reconciled, Is.EqualTo(1));
            Assert.That(session.GetRewardRecord(battleId, charName)!.Status, Is.EqualTo(ArcaBattleRewardStatus.Granted));
            Assert.That(session.GetRewardRecord(battleId, charName)!.GrantedAtUtc, Is.Not.Null);
        });
    }

    /// <summary>Lookup fails (throws or returns null): record remains Unknown.</summary>
    [Test]
    public void LookupFailureKeepsRecordUnknown()
    {
        var store = new SharedStore();
        var battleId = "b-fail";
        var charName = "HeroC";
        var key = ArcaBattleSession.MakeDeliveryKey(battleId, charName);
        SeedInProgress(store, battleId, charName, key);

        var session = new ArcaBattleSession(store);
        var (recovered, reconciled1) = session.RecoverAndReconcileOnStartup(_ => throw new InvalidOperationException("db down"));
        var reconciled2 = session.ReconcileUnknownRewards(_ => null);
        Assert.Multiple(() =>
        {
            Assert.That(recovered, Is.EqualTo(1));
            Assert.That(reconciled1, Is.Zero);
            Assert.That(reconciled2, Is.Zero);
            Assert.That(session.GetRewardRecord(battleId, charName)!.Status, Is.EqualTo(ArcaBattleRewardStatus.Unknown));
        });
    }

    /// <summary>Two host starts in a row through RealmHost.RecoverArcaBattleRewardsOnStartup are idempotent.</summary>
    [Test]
    public void TwoHostStartsInARowAreIdempotent()
    {
        var store = new SharedStore();
        var battleId = "b-two";
        var charName = "HeroD";
        var key = ArcaBattleSession.MakeDeliveryKey(battleId, charName);
        SeedInProgress(store, battleId, charName, key);

        var services = new ServiceCollection()
            .AddSingleton<IHnmoStateStore>(store)
            .BuildServiceProvider();

        var firstStart = RealmHost.RecoverArcaBattleRewardsOnStartup(services, NullLogger.Instance);
        var secondStart = RealmHost.RecoverArcaBattleRewardsOnStartup(services, NullLogger.Instance);
        var status = new ArcaBattleSession(store).GetRewardRecord(battleId, charName)!.Status;
        Assert.Multiple(() =>
        {
            Assert.That(firstStart, Is.EqualTo(1));
            Assert.That(secondStart, Is.Zero);
            Assert.That(status, Is.EqualTo(ArcaBattleRewardStatus.Unknown));
        });
    }

    private static void SeedInProgress(SharedStore store, string battleId, string charName, string deliveryKey)
        => store.Update<ArcaBattleRewardState>(ArcaBattleSession.DefaultStateFile, "rewards", _ => new ArcaBattleRewardState
        {
            Records =
            {
                [$"{battleId}|{charName}"] = new ArcaBattleRewardRecord
                {
                    BattleId = battleId,
                    CharacterName = charName,
                    GuildName = "Win",
                    DeliveryKey = deliveryKey,
                    WinnerScore = 100,
                    Status = ArcaBattleRewardStatus.InProgress,
                    RecordedAtUtc = DateTime.UtcNow,
                },
            },
        });

    private sealed class SharedStore : IHnmoStateStore
    {
        private readonly Dictionary<string, object?> _items = new(StringComparer.Ordinal);

        public T? Read<T>(string? fileName, string sectionKey)
            where T : class
            => this._items.TryGetValue($"{fileName}:{sectionKey}", out var v) ? v as T : null;

        public T Update<T>(string? fileName, string sectionKey, Func<T?, T> updater)
            where T : class
        {
            var key = $"{fileName}:{sectionKey}";
            var next = updater(this._items.TryGetValue(key, out var v) ? v as T : null);
            this._items[key] = next;
            return next;
        }
    }
}
