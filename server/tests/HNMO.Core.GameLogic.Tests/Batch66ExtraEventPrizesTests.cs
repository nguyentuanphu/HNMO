// <copyright file="Batch66ExtraEventPrizesTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.Text.Json;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.ExtraEventPrizes;
using HNMO.GameLogic.Tests.Actions;

/// <summary>Tests for Topic 3 of Batch #66: extra event prize gap fixes.</summary>
[TestFixture]
internal sealed class Batch66ExtraEventPrizesTests : ActionTestBase
{
    /// <summary>RollItemsOnce ignores zero/negative/non-finite chances and clamps count (1–20) and level (0–15).</summary>
    [Test]
    public void RollItemsOnceRespectsChanceBoundsAndClamps()
    {
        ExtraEventPrizeRollItem[] entries =
        [
            new() { Group = 14, Number = 13, Count = 99, Level = 20, ChancePercent = 100 },
            new() { Group = 14, Number = 14, Count = 0, Level = -3, ChancePercent = 0 },
            new() { Group = 12, Number = 15, ChancePercent = double.NaN },
            new() { Group = 12, Number = 15, ChancePercent = double.PositiveInfinity },
        ];

        var winners = ExtraEventPrizesPlugIn.RollItemsOnce(entries, () => 0.0);
        Assert.Multiple(() =>
        {
            Assert.That(winners, Has.Count.EqualTo(1));
            Assert.That((winners[0].Group, winners[0].Number, winners[0].Count, winners[0].Level), Is.EqualTo(((byte)14, (short)13, 20, (byte)15)));
        });
    }

    /// <summary>Re-queuing the same identifier matches semantically (ignoring timestamp) and rejects conflicting owner/payload.</summary>
    [Test]
    public void QueuePendingAcceptsIdempotentAndRejectsConflicts()
    {
        var store = new MemoryStateStore();
        ExtraEventPrizesPlugIn.ConfigureForContext(this.World, store, "ep.json");
        var charId = Guid.NewGuid();
        var original = new PendingExtraEventPrize
        {
            GrantReference = "ep:run1:c1",
            CharacterId = charId,
            AccountLogin = "acc1",
            Kind = ExtraEventPrizeKind.BloodCastle,
            Zen = 10_000,
            CreatedAtUtc = new DateTime(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc),
        };
        var sameDifferentTime = new PendingExtraEventPrize
        {
            GrantReference = "ep:run1:c1",
            CharacterId = charId,
            AccountLogin = "acc1",
            Kind = ExtraEventPrizeKind.BloodCastle,
            Zen = 10_000,
            CreatedAtUtc = new DateTime(2027, 1, 2, 0, 0, 0, DateTimeKind.Utc),
        };
        var conflictingZen = new PendingExtraEventPrize
        {
            GrantReference = "ep:run1:c1",
            CharacterId = charId,
            AccountLogin = "acc1",
            Kind = ExtraEventPrizeKind.BloodCastle,
            Zen = 99_999,
        };
        var conflictingOwner = new PendingExtraEventPrize
        {
            GrantReference = "ep:run1:c1",
            CharacterId = charId,
            AccountLogin = "acc2",
            Kind = ExtraEventPrizeKind.BloodCastle,
            Zen = 10_000,
        };

        Assert.Multiple(() =>
        {
            Assert.That(ExtraEventPrizesPlugIn.TryQueuePendingPrize(this.World, original), Is.True);
            Assert.That(ExtraEventPrizesPlugIn.TryQueuePendingPrize(this.World, sameDifferentTime), Is.True);
            Assert.That(ExtraEventPrizesPlugIn.TryQueuePendingPrize(this.World, conflictingZen), Is.False);
            Assert.That(ExtraEventPrizesPlugIn.TryQueuePendingPrize(this.World, conflictingOwner), Is.False);
            Assert.That(ExtraEventPrizesPlugIn.GetPendingForCharacter(this.World, charId).Single().Zen, Is.EqualTo(10_000));
        });
        Assert.That(this.World.Logger.Errors, Has.Count.EqualTo(2));
        this.World.Logger.Errors.Clear();
    }

    /// <summary>Arena mode skips extra prize awards completely.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ArenaModeSkipsExtraEventPrizesAsync()
    {
        var store = new MemoryStateStore();
        var plugIn = new ExtraEventPrizesPlugIn
        {
            StateStore = store,
            StateFileName = "ep-arena.json",
            Configuration = new ExtraEventPrizesConfiguration
            {
                Enabled = true,
                BloodCastle = new HnmoRewardConfig { Zen = 50_000 },
            },
        };
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(plugIn);
        var prevRealm = this.World.Realm;
        this.World.Realm = RealmKind.Arena;
        try
        {
            Assert.That(await ExtraEventPrizesPlugIn.TryAwardAsync(this.Player, ExtraEventPrizeKind.BloodCastle, "arena:ref").ConfigureAwait(false), Is.False);
            Assert.That(await ExtraEventPrizesPlugIn.DeliverPendingOnLoginAsync(this.Player).ConfigureAwait(false), Is.Zero);
        }
        finally
        {
            this.World.Realm = prevRealm;
        }
    }

    private sealed class MemoryStateStore : IHnmoStateStore
    {
        private readonly Dictionary<string, string> _sections = new(StringComparer.OrdinalIgnoreCase);

        public T? Read<T>(string? fileName, string sectionKey)
            where T : class
            => this._sections.TryGetValue($"{fileName}|{sectionKey}", out var json) ? JsonSerializer.Deserialize<T>(json) : null;

        public T Update<T>(string? fileName, string sectionKey, Func<T?, T> update)
            where T : class
        {
            var next = update(this.Read<T>(fileName, sectionKey));
            this._sections[$"{fileName}|{sectionKey}"] = JsonSerializer.Serialize(next);
            return next;
        }
    }
}
