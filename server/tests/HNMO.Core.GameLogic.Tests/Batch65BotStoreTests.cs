// <copyright file="Batch65BotStoreTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.IO;
using System.Text.Json;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Bots;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Tests.Actions;

/// <summary>Tests for Topic 5 of Batch #65: bots' personal stores.</summary>
[TestFixture]
internal sealed class Batch65BotStoreTests : ActionTestBase
{
    /// <summary>Verifies role caps, timings, eligibility, pricing floor, surplus zen burn, and unused bilingual name selection.</summary>
    [Test]
    public void RulesCoverCapsTimingsEligibilityPricingSurplusAndNaming()
    {
        var cfg = new BotStoreConfiguration { MinBlessPrice = 500_000, TravelReserveZen = 100_000 };
        var blessDef = new ItemDefinition { Group = 14, Number = 13, IsActive = true };
        var bless = new TestItem { Definition = blessDef, Durability = 1 };
        var stackedBless = new TestItem { Definition = blessDef, Durability = 3 };
        var swordDef = new ItemDefinition { Group = 0, Number = 14, IsActive = true };
        var plus4 = new TestItem { Definition = swordDef, Level = 4 };
        var socketed = new TestItem { Definition = swordDef, Level = 3, SocketCount = 1 };
        var exc1 = new TestItem { Definition = swordDef, Level = 3 };
        exc1.ItemOptions.Add(new ItemOptionLink { ItemOption = new IncreasableItemOption { OptionType = ItemOptionTypes.Excellent } });

        Assert.Multiple(() =>
        {
            Assert.That(cfg.Enabled, Is.False);
            Assert.That((BotStoreRules.GetItemCap(BotStoreRole.Default), BotStoreRules.GetItemCap(BotStoreRole.Fighting), BotStoreRules.GetItemCap(BotStoreRole.Training)), Is.EqualTo((4, 3, 2)));
            Assert.That(BotStoreRules.GetTiming(BotStoreRole.Talking), Is.EqualTo((TimeSpan.FromMinutes(15), TimeSpan.FromMinutes(90))));
            Assert.That(BotStoreRules.GetTiming(BotStoreRole.Fighting), Is.EqualTo((TimeSpan.FromMinutes(8), TimeSpan.FromMinutes(150))));
            Assert.That(BotStoreRules.GetTiming(BotStoreRole.Training), Is.EqualTo((TimeSpan.FromMinutes(6), TimeSpan.FromMinutes(180))));
            Assert.That(BotStoreRules.IsEligibleWare(bless, droppedByMonster: true), Is.True);
            Assert.That(BotStoreRules.IsEligibleWare(bless, droppedByMonster: false), Is.False);
            Assert.That(BotStoreRules.IsEligibleWare(stackedBless, droppedByMonster: true), Is.False);
            Assert.That(BotStoreRules.IsEligibleWare(plus4, droppedByMonster: true), Is.False);
            Assert.That(BotStoreRules.IsEligibleWare(socketed, droppedByMonster: true), Is.False);
            Assert.That(BotStoreRules.IsEligibleWare(exc1, droppedByMonster: true), Is.True);
            Assert.That(BotStoreRules.ComputePrice(bless, 1000, 1000, cfg), Is.EqualTo(500_000));
            Assert.That(BotStoreRules.ComputePrice(exc1, 100, 1000, cfg), Is.EqualTo(1101));
            Assert.That(BotStoreRules.ComputePrice(exc1, (long)int.MaxValue + 1, 1, cfg), Is.Null);
            Assert.That(BotStoreRules.ComputeSurplusZenToRemove(250_000, cfg.TravelReserveZen), Is.EqualTo(150_000));
            Assert.That(BotStoreRules.PickShopName(cfg.ShopNames, [cfg.ShopNames[0]]), Is.EqualTo(cfg.ShopNames[1]));
        });
    }

    /// <summary>Verifies daily special-ware caps (1/day/account, 3/day/season), quota release on failure, and fail-closed storage errors.</summary>
    [Test]
    public void QuotasEnforceDailyCapsReleaseOnFailureAndFailClosed()
    {
        var store = new MemoryStateStore();
        var service = new BotStoreService(store, new BotStoreConfiguration { Enabled = true, TimeZoneId = "UTC", NormalDailyAccountCap = 5 });
        var now = this.World.Clock.UtcNow;

        Assert.Multiple(() =>
        {
            Assert.That(service.TryReserveQuota("a1", "s6", true, now, out var r1), Is.True);
            Assert.That(service.TryReserveQuota("a1", "s6", true, now, out _), Is.False);
            service.ReleaseQuota(r1);
            Assert.That(service.TryReserveQuota("a1", "s6", true, now, out _), Is.True);
            Assert.That(service.TryReserveQuota("a2", "s6", true, now, out _), Is.True);
            Assert.That(service.TryReserveQuota("a3", "s6", true, now, out _), Is.True);
            Assert.That(service.TryReserveQuota("a4", "s6", true, now, out _), Is.False);
        });

        var broken = new BotStoreService(new ThrowingStateStore(), new BotStoreConfiguration { Enabled = true });
        Assert.That(broken.TryReserveQuota("a1", "s6", false, now, out _), Is.False);
    }

    /// <summary>Verifies bot-sold marks fail closed when unreadable and cleanup cursor advances past 100 surviving marks.</summary>
    [Test]
    public void BotSoldMarksFailClosedAndCleanupCursorPreventsStarvation()
    {
        var store = new MemoryStateStore();
        var service = new BotStoreService(store, new BotStoreConfiguration { Enabled = true });
        var baseUtc = new DateTime(2027, 1, 1, 10, 0, 0, DateTimeKind.Utc);

        var survivors = new HashSet<Guid>();
        for (var i = 0; i < 100; i++)
        {
            var g = Guid.NewGuid();
            survivors.Add(g);
            service.MarkBotSold(g, baseUtc.AddSeconds(i));
        }

        var stale = Guid.NewGuid();
        service.MarkBotSold(stale, baseUtc.AddSeconds(200));

        // Pass 1 examines the oldest 100 (all survive) and advances the cursor.
        var deleted1 = service.CleanupBotSoldMarks(baseUtc.AddMinutes(20), survivors.Contains);
        // Pass 2 (10 minutes later) starts past the cursor and removes the stale mark!
        var deleted2 = service.CleanupBotSoldMarks(baseUtc.AddMinutes(31), survivors.Contains);

        Assert.Multiple(() =>
        {
            Assert.That(deleted1, Is.Zero);
            Assert.That(deleted2, Is.EqualTo(1));
            Assert.That(service.IsBotSold(stale), Is.False);
            Assert.That(new BotStoreService(new ThrowingStateStore()).IsBotSold(Guid.NewGuid()), Is.True);
        });
    }

    private sealed class TestItem : Item
    {
        public override ICollection<ItemOptionLink> ItemOptions { get; protected set; } = [];

        public override ICollection<ItemOfItemSet> ItemSetGroups { get; protected set; } = [];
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

    private sealed class ThrowingStateStore : IHnmoStateStore
    {
        public T? Read<T>(string? fileName, string sectionKey)
            where T : class => throw new IOException("Simulated store failure.");

        public T Update<T>(string? fileName, string sectionKey, Func<T?, T> update)
            where T : class => throw new IOException("Simulated store failure.");
    }
}
