// <copyright file="Batch70EventBagSwitchesTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using HNMO.GameLogic.EventBag;
using HNMO.GameLogic.PlugIns;

/// <summary>Tests Batch #70 finish item 3: event bag host switches persist and survive restarts.</summary>
[TestFixture]
internal sealed class Batch70EventBagSwitchesTests
{
    /// <summary>Saving Enabled and RestrictToSeasonNine persists across a brand-new EventBagService instance without losing stored entries.</summary>
    [Test]
    public void HostSwitchesSurviveRestartWithoutLosingBagRows()
    {
        var store = new MemoryStore();
        var existingEntry = new EventBagEntry
        {
            Slot = 0,
            OperationId = Guid.NewGuid(),
            ItemJson = "{}",
            SourceLabel = "test",
            StoredAtUtc = DateTime.UtcNow,
        };
        store.Update<EventBagState>("../save/event-bag.json", EventBagService.SectionKey, _ => new EventBagState
        {
            BagsByCharacter =
            {
                ["s9:abc"] = [existingEntry],
            },
        });

        var service1 = new EventBagService(store);
        Assert.Multiple(() =>
        {
            Assert.That(service1.Configuration.Enabled, Is.False);
            Assert.That(service1.Configuration.RestrictToSeasonNine, Is.True);
        });

        service1.Configuration.Enabled = true;
        service1.Configuration.RestrictToSeasonNine = false;
        service1.SaveConfiguration();

        var service2 = new EventBagService(store);
        var stateAfter = store.Read<EventBagState>(service2.Configuration.FileName, EventBagService.SectionKey);
        Assert.Multiple(() =>
        {
            Assert.That(service2.Configuration.Enabled, Is.True);
            Assert.That(service2.Configuration.RestrictToSeasonNine, Is.False);
            Assert.That(stateAfter!.BagsByCharacter["s9:abc"], Has.Count.EqualTo(1));
            Assert.That(stateAfter.BagsByCharacter["s9:abc"][0].OperationId, Is.EqualTo(existingEntry.OperationId));
        });

        service2.Configuration.Enabled = false;
        service2.Configuration.RestrictToSeasonNine = true;
        service2.SaveConfiguration();

        var service3 = new EventBagService(store);
        Assert.Multiple(() =>
        {
            Assert.That(service3.Configuration.Enabled, Is.False);
            Assert.That(service3.Configuration.RestrictToSeasonNine, Is.True);
        });
    }

    private sealed class MemoryStore : IHnmoStateStore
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
