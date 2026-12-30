// <copyright file="Batch43GiftItemRegistryTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using HNMO.GameLogic.Administration;
using HNMO.GameLogic.PlugIns;

/// <summary>Unit tests for Batch #43 <see cref="GiftItemRegistry.MarkBoundRange"/>.</summary>
[TestFixture]
internal sealed class Batch43GiftItemRegistryTests
{
    /// <summary>MarkBoundRange adds non-empty unique serials, persists once to giftBoundItems, and skips writes when nothing is new.</summary>
    [Test]
    public void MarkBoundRangeDeduplicatesPersistsOnceAndSkipsNoOpWrites()
    {
        var store = new SpyStateStore();
        var registry = new GiftItemRegistry(store, "state.json");
        var s1 = Guid.NewGuid();
        var s2 = Guid.NewGuid();
        var s3 = Guid.NewGuid();

        Assert.That(registry.MarkBoundRange([]), Is.Zero);
        Assert.That(registry.MarkBoundRange([Guid.Empty]), Is.Zero);
        Assert.That(store.UpdateCalls, Is.Zero);

        var added1 = registry.MarkBoundRange([s1, Guid.Empty, s2, s1]);
        Assert.Multiple(() =>
        {
            Assert.That(added1, Is.EqualTo(2));
            Assert.That(store.UpdateCalls, Is.EqualTo(1));
            Assert.That(store.LastSection, Is.EqualTo(GiftItemRegistry.SectionKey));
            Assert.That(registry.IsBound(s1), Is.True);
            Assert.That(registry.IsBound(s2), Is.True);
        });

        var addedDup = registry.MarkBoundRange([s1, s2, Guid.Empty]);
        Assert.Multiple(() =>
        {
            Assert.That(addedDup, Is.Zero);
            Assert.That(store.UpdateCalls, Is.EqualTo(1));
        });

        var addedMore = registry.MarkBoundRange([s2, s3]);
        Assert.Multiple(() =>
        {
            Assert.That(addedMore, Is.EqualTo(1));
            Assert.That(store.UpdateCalls, Is.EqualTo(2));
            Assert.That(registry.IsBound(s3), Is.True);
        });
    }

    private sealed class SpyStateStore : IHnmoStateStore
    {
        private readonly Dictionary<(string File, string Section), object> _data = [];

        public int UpdateCalls { get; private set; }

        public string? LastSection { get; private set; }

        public T? Read<T>(string? fileName, string sectionKey)
            where T : class
            => this._data.TryGetValue((fileName ?? string.Empty, sectionKey), out var value) ? (T)value : null;

        public T Update<T>(string? fileName, string sectionKey, Func<T?, T> update)
            where T : class
        {
            this.UpdateCalls++;
            this.LastSection = sectionKey;
            var current = this.Read<T>(fileName, sectionKey);
            var next = update(current);
            this._data[(fileName ?? string.Empty, sectionKey)] = next;
            return next;
        }
    }
}
