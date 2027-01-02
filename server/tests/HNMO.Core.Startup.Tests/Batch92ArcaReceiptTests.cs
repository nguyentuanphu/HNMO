// <copyright file="Batch92ArcaReceiptTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup.Tests;

using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.PlugIns;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>Tests Batch #92: reward saved with fixed delivery key, crash before status mark, reconciled to Granted on host startup.</summary>
[TestFixture]
internal sealed class Batch92ArcaReceiptTests
{
    /// <summary>
    /// End-to-end through RealmHost.RecoverArcaBattleRewardsOnStartup:
    /// reward saved with its DeliveryKey -> crash before reward record is marked -> host starts ->
    /// record is reconciled to Granted and player has exactly ONE reward.
    /// </summary>
    [Test]
    public void HostStartupReconcilesSavedReceiptToGrantedExactlyOnce()
    {
        var store = new SharedStore();
        var ledger = new StateStoreArcaBattleDeliveryLedger(store);
        var battleId = "b-92";
        var charName = "Hero92";
        var key = ArcaBattleSession.MakeDeliveryKey(battleId, charName);
        var rewardCount = 0;

        // Step 1: record is InProgress (crash will happen before status becomes Granted).
        store.Update<ArcaBattleRewardState>(ArcaBattleSession.DefaultStateFile, "rewards", _ => new ArcaBattleRewardState
        {
            Records =
            {
                [$"{battleId}|{charName}"] = new ArcaBattleRewardRecord
                {
                    BattleId = battleId,
                    CharacterName = charName,
                    GuildName = "Win",
                    DeliveryKey = key,
                    WinnerScore = 100,
                    Status = ArcaBattleRewardStatus.InProgress,
                    RecordedAtUtc = DateTime.UtcNow,
                },
            },
        });

        // Step 2: reward IS written together with its fixed DeliveryKey.
        var saved = ledger.SaveRewardWithKey(key, () =>
        {
            rewardCount++;
            return true;
        });
        Assert.Multiple(() =>
        {
            Assert.That(saved, Is.True);
            Assert.That(rewardCount, Is.EqualTo(1));
            Assert.That(ledger.ContainsKey(key), Is.True);
        });

        // Duplicate delivery with the same key (including different casing) is refused immediately by the ledger.
        Assert.That(ArcaBattleSession.MakeDeliveryKey("B-92", "HERO92"), Is.EqualTo(key));
        var savedAgain = ledger.SaveRewardWithKey(ArcaBattleSession.MakeDeliveryKey("B-92", "HERO92"), () =>
        {
            rewardCount++;
            return true;
        });
        Assert.Multiple(() =>
        {
            Assert.That(savedAgain, Is.False);
            Assert.That(rewardCount, Is.EqualTo(1));
        });

        // Step 3: simulated restart — host runs RecoverArcaBattleRewardsOnStartup BEFORE players can enter.
        var services = new ServiceCollection()
            .AddSingleton<IHnmoStateStore>(store)
            .BuildServiceProvider();
        var recovered = RealmHost.RecoverArcaBattleRewardsOnStartup(services, NullLogger.Instance);
        var record = new ArcaBattleSession(store).GetRewardRecord(battleId, charName)!;

        Assert.Multiple(() =>
        {
            Assert.That(recovered, Is.EqualTo(1));
            Assert.That(record.Status, Is.EqualTo(ArcaBattleRewardStatus.Granted));
            Assert.That(record.GrantedAtUtc, Is.Not.Null);
            Assert.That(rewardCount, Is.EqualTo(1));
        });

        // Second start is a no-op and reward count remains exactly 1.
        var secondStart = RealmHost.RecoverArcaBattleRewardsOnStartup(services, NullLogger.Instance);
        Assert.Multiple(() =>
        {
            Assert.That(secondStart, Is.Zero);
            Assert.That(rewardCount, Is.EqualTo(1));
        });
    }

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
