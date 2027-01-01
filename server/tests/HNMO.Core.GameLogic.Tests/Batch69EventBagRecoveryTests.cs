// <copyright file="Batch69EventBagRecoveryTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using HNMO.DataModel.Entities;
using HNMO.GameLogic.EventBag;
using HNMO.GameLogic.Limits;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.ItemMarket;
using HNMO.GameLogic.Seasons;
using HNMO.GameLogic.Tests.Actions;

/// <summary>Tests Batch #69 Critical #1: write-ahead intent and login recovery prevent loss or duplication on stop between stores.</summary>
[TestFixture]
internal sealed class Batch69EventBagRecoveryTests : ActionTestBase
{
    /// <summary>Pending deposit finalizes when item left the bag (committed) and rolls back when item is still in the bag.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task PendingDepositRecoversWithoutLossOrDuplicationAsync()
    {
        var store = new MemoryStore();
        var service = new EventBagService(store, new EventBagConfiguration { Enabled = true, RestrictToSeasonNine = false, FileName = "eb.json" });
        var serial = Guid.NewGuid();
        var bagKey = $"{SeasonRegistry.ToFeatureSeasonKey(this.World.Realm)}:{this.Player.SelectedCharacter!.Id:N}";
        var entry = new EventBagEntry
        {
            Slot = 0,
            OperationId = Guid.NewGuid(),
            ItemJson = System.Text.Json.JsonSerializer.Serialize(new MarketItemSnapshot { Group = 0, Number = 1, Durability = 10, Serial = serial }),
            SourceLabel = "inventory",
            StoredAtUtc = DateTime.UtcNow,
        };

        // Case A: stop after inventory save removed the item -> login recovery promotes entry into event bag.
        store.Update<EventBagState>("eb.json", EventBagService.SectionKey, _ => new EventBagState
        {
            PendingByCharacter = new()
            {
                [bagKey] = [new EventBagPendingOp { OperationId = entry.OperationId, Kind = "deposit", Slot = 0, ItemSerial = serial, Entry = entry, CreatedAtUtc = DateTime.UtcNow }],
            },
        });

        var resolvedA = await service.RecoverPendingOnLoginAsync(this.Player).ConfigureAwait(false);
        var stateAfterA = store.Read<EventBagState>("eb.json", EventBagService.SectionKey)!;
        var bagCountA = stateAfterA.BagsByCharacter[bagKey].Count;
        var pendingCountA = stateAfterA.PendingByCharacter[bagKey].Count;

        // Case B: withdraw pending, item NOT in inventory (save failed before stop) -> entry stays safely in event bag.
        var withdrawOpId = Guid.NewGuid();
        stateAfterA.PendingByCharacter[bagKey] =
        [
            new EventBagPendingOp { OperationId = withdrawOpId, Kind = "withdraw", Slot = 0, ItemSerial = serial, CreatedAtUtc = DateTime.UtcNow },
        ];
        store.Update<EventBagState>("eb.json", EventBagService.SectionKey, _ => stateAfterA);

        var resolvedB = await service.RecoverPendingOnLoginAsync(this.Player).ConfigureAwait(false);
        var stateAfterB = store.Read<EventBagState>("eb.json", EventBagService.SectionKey)!;
        var bagCountB = stateAfterB.BagsByCharacter[bagKey].Count;
        var pendingCountB = stateAfterB.PendingByCharacter[bagKey].Count;

        // Case C: withdraw pending, item IS in inventory (save committed before stop) -> entry removed so never doubled.
        var item = await this.AddAsync((byte)StorageLayout.Inventory.SingleSlotCount).ConfigureAwait(false);
        item.Serial = serial;
        stateAfterB.PendingByCharacter[bagKey] =
        [
            new EventBagPendingOp { OperationId = Guid.NewGuid(), Kind = "withdraw", Slot = 0, ItemSerial = serial, CreatedAtUtc = DateTime.UtcNow },
        ];
        store.Update<EventBagState>("eb.json", EventBagService.SectionKey, _ => stateAfterB);

        var resolvedC = await service.RecoverPendingOnLoginAsync(this.Player).ConfigureAwait(false);
        var stateAfterC = store.Read<EventBagState>("eb.json", EventBagService.SectionKey)!;

        Assert.Multiple(() =>
        {
            Assert.That((resolvedA, bagCountA, pendingCountA), Is.EqualTo((1, 1, 0)));
            Assert.That((resolvedB, bagCountB, pendingCountB), Is.EqualTo((1, 1, 0)));
            Assert.That((resolvedC, stateAfterC.BagsByCharacter[bagKey].Count, stateAfterC.PendingByCharacter[bagKey].Count), Is.EqualTo((1, 0, 0)));
        });
    }

    /// <summary>Pending operations with empty ItemSerial or empty OperationId never match empty identifiers in inventory or pending lists.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task EmptyGuidIdentifiersNeverMatchDuringRecoveryAsync()
    {
        var store = new MemoryStore();
        var receiptCalls = new List<Guid>();
        var service = new EventBagService(store, new EventBagConfiguration { Enabled = true, RestrictToSeasonNine = false, FileName = "eb-empty.json" })
        {
            VerifyReceiptFromFreshRead = (_, opId) =>
            {
                receiptCalls.Add(opId);
                return new ValueTask<EventBagSaveOutcome>(EventBagSaveOutcome.Unknown);
            },
        };

        var bagKey = $"{SeasonRegistry.ToFeatureSeasonKey(this.World.Realm)}:{this.Player.SelectedCharacter!.Id:N}";
        var item = await this.AddAsync((byte)StorageLayout.Inventory.SingleSlotCount).ConfigureAwait(false);
        item.Serial = Guid.Empty;

        var emptyDeposit = new EventBagPendingOp
        {
            OperationId = Guid.Empty,
            Kind = "deposit",
            Slot = 0,
            ItemSerial = Guid.Empty,
            Entry = new EventBagEntry
            {
                Slot = 0,
                OperationId = Guid.Empty,
                ItemJson = System.Text.Json.JsonSerializer.Serialize(new MarketItemSnapshot { Group = 0, Number = 1, Durability = 10, Serial = Guid.Empty }),
                SourceLabel = "inventory",
                StoredAtUtc = DateTime.UtcNow,
            },
            CreatedAtUtc = DateTime.UtcNow,
        };
        var emptyWithdraw = new EventBagPendingOp
        {
            OperationId = Guid.Empty,
            Kind = "withdraw",
            Slot = 1,
            ItemSerial = Guid.Empty,
            CreatedAtUtc = DateTime.UtcNow.AddSeconds(1),
        };
        var existingEntry = new EventBagEntry
        {
            Slot = 1,
            OperationId = Guid.NewGuid(),
            ItemJson = System.Text.Json.JsonSerializer.Serialize(new MarketItemSnapshot { Group = 0, Number = 2, Durability = 10, Serial = Guid.Empty }),
            SourceLabel = "inventory",
            StoredAtUtc = DateTime.UtcNow,
        };

        store.Update<EventBagState>("eb-empty.json", EventBagService.SectionKey, _ => new EventBagState
        {
            BagsByCharacter = new() { [bagKey] = [existingEntry] },
            PendingByCharacter = new() { [bagKey] = [emptyDeposit, emptyWithdraw] },
        });

        var resolved = await service.RecoverPendingOnLoginAsync(this.Player).ConfigureAwait(false);
        var state = store.Read<EventBagState>("eb-empty.json", EventBagService.SectionKey)!;

        Assert.Multiple(() =>
        {
            Assert.That(resolved, Is.Zero);
            Assert.That(receiptCalls, Is.Empty);
            Assert.That(state.BagsByCharacter[bagKey], Has.Count.EqualTo(1));
            Assert.That(state.BagsByCharacter[bagKey][0].Slot, Is.EqualTo(1));
            Assert.That(state.PendingByCharacter[bagKey], Has.Count.EqualTo(2));
        });
    }

    private sealed class MemoryStore : IHnmoStateStore
    {
        private readonly Dictionary<string, object?> _data = new(StringComparer.Ordinal);

        public T? Read<T>(string? fileName, string sectionKey)
            where T : class
            => this._data.TryGetValue($"{fileName}:{sectionKey}", out var v) ? v as T : null;

        public T Update<T>(string? fileName, string sectionKey, Func<T?, T> updater)
            where T : class
        {
            var key = $"{fileName}:{sectionKey}";
            var next = updater(this._data.TryGetValue(key, out var v) ? v as T : null);
            this._data[key] = next;
            return next;
        }
    }
}
