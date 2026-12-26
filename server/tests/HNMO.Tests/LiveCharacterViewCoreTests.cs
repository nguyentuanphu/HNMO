// <copyright file="LiveCharacterViewCoreTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Offline;
using HNMO.Interfaces;

/// <summary>
/// Unit tests verifying live character view contracts, per-part VIP gating, loot ring buffer,
/// Zen runway alerts, and real-artwork item snapshot serialization across all 4 realms.
/// </summary>
[TestFixture]
public sealed class LiveCharacterViewCoreTests
{
    /// <summary>Verifies default VIP tier is 1 for every part, 0 makes a part free, and feature catalog includes <c>ultimate-autoplay:live-view</c>.</summary>
    [Test]
    public void VipGateRules_AndFeatureCatalog_MatchApprovedDefaults()
    {
        var cfg = new LiveViewConfig();
        Assert.Multiple(() =>
        {
            Assert.That(FeatureGateCatalog.AllSubFeatureIds, Does.Contain("ultimate-autoplay:live-view"));
            Assert.That(cfg.RequiredVipTierFor(LiveViewParts.StatsLoot), Is.EqualTo(1));
            Assert.That(cfg.RequiredVipTierFor(LiveViewParts.Minimap), Is.EqualTo(1));
            Assert.That(cfg.RequiredVipTierFor(LiveViewParts.WatchLive), Is.EqualTo(1));
            Assert.That(cfg.RequiredVipTierFor(LiveViewParts.Controls), Is.EqualTo(1));
            Assert.That(cfg.RequiredVipTierFor(LiveViewParts.Push), Is.EqualTo(1));
            Assert.That(cfg.MaxSpectatorsPerCharacter, Is.EqualTo(2));
            Assert.That(cfg.MaxSpectatorsPerRealm, Is.EqualTo(50));
            Assert.That(cfg.SpectatorMaxDurationSeconds, Is.EqualTo(600));

            Assert.That(LiveVipGateRules.IsPartAllowed(vipLevel: 0, requiredTier: 0), Is.True);
            Assert.That(LiveVipGateRules.IsPartAllowed(vipLevel: 0, requiredTier: 1), Is.False);
            Assert.That(LiveVipGateRules.IsPartAllowed(vipLevel: 1, requiredTier: 1), Is.True);
            Assert.That(LiveVipGateRules.IsPartAllowed(vipLevel: 1, requiredTier: 2), Is.False);
            Assert.That(LiveVipGateRules.IsPartAllowed(vipLevel: 3, requiredTier: 2), Is.True);
        });
    }

    /// <summary>Verifies 200-entry loot ring buffer bound and rare/excellent/ancient/jewels filters.</summary>
    [Test]
    public void SessionTracker_LootRingBufferBoundsAt200AndFiltersCorrectly()
    {
        var tracker = new LiveCharacterSessionTracker(new DateTimeOffset(2026, 12, 20, 0, 0, 0, TimeSpan.Zero));

        static LiveItemSnapshot MakeSnap(string name, int exc = 0, string? ancient = null, bool jewel = false, string rarity = "normal")
            => new(12, 0, 0, 1, 1, 14, 13, 0, 1, 1, false, false, 0, exc, ancient, ancient is null ? 0 : 1, null, 0, [], jewel, rarity, name, name, [], null, "s6");

        tracker.RecordLoot(MakeSnap("Jewel of Bless", jewel: true, rarity: "jewel"));
        tracker.RecordLoot(MakeSnap("Exc Dragon Sword", exc: 1, rarity: "excellent"));
        tracker.RecordLoot(MakeSnap("Hyon Dragon Helm", ancient: "Hyon", rarity: "ancient"));
        for (var i = 0; i < 205; i++)
        {
            tracker.RecordLoot(MakeSnap($"Normal Item {i}"));
        }

        Assert.Multiple(() =>
        {
            Assert.That(tracker.GetLoot("all"), Has.Count.EqualTo(200));
            Assert.That(tracker.GetLoot("jewels"), Is.Empty); // pushed out past 200
            Assert.That(tracker.GetLoot("rare"), Is.Empty);
        });

        tracker.RecordLoot(MakeSnap("Jewel of Soul", jewel: true, rarity: "jewel"));
        tracker.RecordLoot(MakeSnap("Exc Shield", exc: 2, rarity: "excellent"));
        tracker.RecordLoot(MakeSnap("Vicious Plate", ancient: "Vicious", rarity: "ancient"));

        Assert.Multiple(() =>
        {
            Assert.That(tracker.GetLoot("all"), Has.Count.EqualTo(200));
            Assert.That(tracker.GetLoot("jewels"), Has.Count.EqualTo(1));
            Assert.That(tracker.GetLoot("excellent"), Has.Count.EqualTo(1));
            Assert.That(tracker.GetLoot("ancient"), Has.Count.EqualTo(1));
            Assert.That(tracker.GetLoot("rare"), Has.Count.EqualTo(3));
        });
    }

    /// <summary>Verifies Zen runway estimation and <c>offline_time_ending</c> threshold (&lt; 1800s).</summary>
    [Test]
    public void SessionTracker_ZenRunwayAndOfflineTimeEndingThreshold()
    {
        var ending = LiveCharacterSessionTracker.ComputeZenRunwaySeconds(currentZen: 5000, zenPerInterval: 1000, TimeSpan.FromMinutes(5));
        var healthy = LiveCharacterSessionTracker.ComputeZenRunwaySeconds(currentZen: 10000, zenPerInterval: 1000, TimeSpan.FromMinutes(5));
        var free = LiveCharacterSessionTracker.ComputeZenRunwaySeconds(currentZen: 0, zenPerInterval: 0, TimeSpan.FromMinutes(5));

        Assert.Multiple(() =>
        {
            Assert.That(ending, Is.EqualTo(1500));
            Assert.That(LiveCharacterSessionTracker.IsOfflineTimeEnding(ending), Is.True);
            Assert.That(healthy, Is.EqualTo(3000));
            Assert.That(LiveCharacterSessionTracker.IsOfflineTimeEnding(healthy), Is.False);
            Assert.That(free, Is.Null);
            Assert.That(LiveCharacterSessionTracker.IsOfflineTimeEnding(free), Is.False);
        });
    }

    /// <summary>Verifies item snapshot grid math (2x4 sword, 2x2 armor), flags, rarity, and <c>dataPack</c> across all 4 realms.</summary>
    [TestCase("s6")]
    [TestCase("s9")]
    [TestCase("arena")]
    [TestCase("classic")]
    public void ItemSnapshotBuilder_MapsGridDimensionsFlagsAndDataPack(string realm)
    {
        var swordDef = new ItemDefinition
        {
            Group = 0,
            Number = 19,
            Width = 2,
            Height = 4,
            Durability = 90,
            Name = "Divine Sword of Archangel",
            ItemSlot = new HNMO.Persistence.BasicModel.ItemSlotType(),
        };
        var sword = new HNMO.Persistence.BasicModel.Item
        {
            Definition = swordDef,
            ItemSlot = 12 + 2 + (8 * 1), // (2, 1)
            Level = 13,
            Durability = 85,
            HasSkill = true,
        };
        sword.ItemOptions.Add(new HNMO.Persistence.BasicModel.ItemOptionLink
        {
            ItemOption = new HNMO.Persistence.BasicModel.IncreasableItemOption { OptionType = ItemOptionTypes.Luck },
        });
        sword.ItemOptions.Add(new HNMO.Persistence.BasicModel.ItemOptionLink
        {
            ItemOption = new HNMO.Persistence.BasicModel.IncreasableItemOption { OptionType = ItemOptionTypes.Excellent, Number = 2 },
        });

        var snap = LiveItemSnapshotBuilder.FromItem(sword, realm);
        Assert.Multiple(() =>
        {
            Assert.That(snap.GridX, Is.EqualTo(2));
            Assert.That(snap.GridY, Is.EqualTo(1));
            Assert.That(snap.Width, Is.EqualTo(2));
            Assert.That(snap.Height, Is.EqualTo(4));
            Assert.That(snap.Group, Is.EqualTo(0));
            Assert.That(snap.Index, Is.EqualTo(19));
            Assert.That(snap.Level, Is.EqualTo(13));
            Assert.That(snap.HasSkill, Is.True);
            Assert.That(snap.HasLuck, Is.True);
            Assert.That(snap.ExcellentFlags, Is.EqualTo(1 << 2));
            Assert.That(snap.Rarity, Is.EqualTo("excellent"));
            Assert.That(snap.DataPack, Is.EqualTo(realm));
            Assert.That(snap.IsStackable, Is.False, "it has a durability");
        });

        var potions = new Item { Definition = new ItemDefinition { Group = 14, Number = 3, Width = 1, Height = 1, Durability = 255 }, Durability = 7, ItemSlot = 12 };
        var potionSnapshot = LiveItemSnapshotBuilder.FromItem(potions, realm);
        Assert.That((potionSnapshot.IsStackable, potionSnapshot.Durability), Is.EqualTo((true, 7)), "pieces");

        var armor = new Item
        {
            Definition = new ItemDefinition { Group = 8, Number = 1, Width = 2, Height = 2, Durability = 60, Name = "Dragon Armor" },
            ItemSlot = 12,
        };
        var bag = LiveItemSnapshotBuilder.BuildBagSnapshot([sword, armor], realm);
        Assert.Multiple(() =>
        {
            Assert.That(bag.Cols, Is.EqualTo(8));
            Assert.That(bag.Rows, Is.EqualTo(8));
            Assert.That(bag.TotalSlots, Is.EqualTo(64));
            Assert.That(bag.UsedSlots, Is.EqualTo(12)); // 2*4 + 2*2
            Assert.That(bag.Full, Is.False);
            Assert.That(bag.Items, Has.Count.EqualTo(2));
        });
    }
}
