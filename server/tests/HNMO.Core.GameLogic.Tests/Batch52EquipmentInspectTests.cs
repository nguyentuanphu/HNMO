// <copyright file="Batch52EquipmentInspectTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using HNMO.AttributeSystem;
using HNMO.DataModel;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.EquipmentInspect;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.Players;
using HNMO.Interfaces;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Unit tests for Batch #52 character equipment inspect and server-enforced privacy.</summary>
[TestFixture]
internal sealed class Batch52EquipmentInspectTests
{
    /// <summary>
    /// Nearby same-map target at the exact 16-tile Chebyshev boundary with privacy off returns all 12 equipped slots
    /// (<c>0..11</c>), all option metadata, character summary (class/level/master level/resets/guild), and ignores bag slots.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task InspectWithin16TilesReturnsAll12SlotsAndMetadataAsync()
    {
        var world = new PlayerWorld { Realm = RealmKind.SeasonSix };
        world.Class.Name = "Dark Knight";
        world.Servers.Answers[nameof(IGuildServer.GetGuildAsync)] = _ => new HNMO.Interfaces.Guild { Name = "IronWolf" };

        var targetChar = CreateCharacter(world, "Hero", 116, 116, level: 385, masterLevel: 72, resets: 14);
        PopulateAll12SlotsWithRichOptions(targetChar);
        targetChar.Inventory!.Items.Add(CreateItem(12, 14, 13, "Jewel of Bless", 0));
        var (viewer, _) = await world.EnterAsync(CreateCharacter(world, "Viewer", 100, 100)).ConfigureAwait(false);
        var (target, _) = await world.EnterAsync(targetChar).ConfigureAwait(false);
        target.GuildStatus = new GuildMemberStatus(42, GuildPosition.GuildMaster);

        await using var dv = viewer.ConfigureAwait(false);
        await using var dt = target.ConfigureAwait(false);

        var service = new EquipmentInspectService();
        var result = await service.InspectAsync(viewer, target).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(result.Status, Is.EqualTo(EquipmentInspectStatus.Ok));
            Assert.That(result.StatusCode, Is.EqualTo("ok"));
            Assert.That(result.ClassicStripped, Is.False);
            Assert.That(result.Slots, Has.Count.EqualTo(12));
            Assert.That(result.Slots.Select(s => s.Slot), Is.EqualTo(Enumerable.Range(0, 12).Select(i => (byte)i)));

            Assert.That(result.Target, Is.Not.Null);
            Assert.That(result.Target!.Name, Is.EqualTo("Hero"));
            Assert.That(result.Target.Level, Is.EqualTo(385));
            Assert.That(result.Target.MasterLevel, Is.EqualTo(72));
            Assert.That(result.Target.Resets, Is.EqualTo(14));
            Assert.That(result.Target.GuildId, Is.EqualTo(42u));
            Assert.That(result.Target.GuildName, Is.EqualTo("IronWolf"));
            Assert.That(result.Target.GuildPosition, Is.EqualTo(GuildPosition.GuildMaster));
            Assert.That(result.Target.ClassNumber, Is.EqualTo(world.Class.Number));
            Assert.That(result.Target.ClassName, Is.EqualTo(world.Class.Name.ToString()));

            var weapon = result.Slots[0];
            Assert.That(weapon.ItemGroup, Is.EqualTo(0));
            Assert.That(weapon.ItemNumber, Is.EqualTo(19));
            Assert.That(weapon.Name, Is.EqualTo("Divine Sword"));
            Assert.That(weapon.Level, Is.EqualTo(13));
            Assert.That(weapon.HasSkill, Is.True);
            Assert.That(weapon.HasLuck, Is.True);
            Assert.That(weapon.OptionLevel, Is.EqualTo(4));
            Assert.That(weapon.IsExcellent, Is.True);
            Assert.That(weapon.ExcellentOptions, Has.Count.EqualTo(1));
            Assert.That(weapon.IsAncient, Is.True);
            Assert.That(weapon.AncientSetName, Is.EqualTo("Hyon"));
            Assert.That(weapon.AncientSetDiscriminator, Is.EqualTo(1));
            Assert.That(weapon.AncientOptions, Has.Count.EqualTo(1));
            Assert.That(weapon.HasHarmonyOption, Is.True);
            Assert.That(weapon.HarmonyOptions, Has.Count.EqualTo(1));
            Assert.That(weapon.HasGuardianOption, Is.True);
            Assert.That(weapon.GuardianOptions, Has.Count.EqualTo(1));
            Assert.That(weapon.SocketCount, Is.EqualTo(3));
            Assert.That(weapon.SocketOptions, Has.Count.EqualTo(2));
        });
    }

    /// <summary>Target with <c>hideEquipment</c> enabled returns <c>hidden_by_player</c> with empty slots and zero leaked data, while self-inspect remains allowed.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task HiddenTargetReturnsHiddenByPlayerWithoutLeakingItemDataAsync()
    {
        var world = new PlayerWorld { Realm = RealmKind.SeasonNine };
        var targetChar = CreateCharacter(world, "PrivateHero", 102, 102);
        PopulateAll12SlotsWithRichOptions(targetChar);
        var (viewer, _) = await world.EnterAsync(CreateCharacter(world, "Viewer", 100, 100)).ConfigureAwait(false);
        var (target, _) = await world.EnterAsync(targetChar).ConfigureAwait(false);

        await using var dv = viewer.ConfigureAwait(false);
        await using var dt = target.ConfigureAwait(false);

        var store = new InMemoryStateStore();
        var service = new EquipmentInspectService(store);
        service.SetHideEquipment(target, true);

        var reloadedService = new EquipmentInspectService(store);
        var otherResult = await reloadedService.InspectAsync(viewer, target).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(reloadedService.IsEquipmentHidden(target), Is.True);
            Assert.That(otherResult.Status, Is.EqualTo(EquipmentInspectStatus.HiddenByPlayer));
            Assert.That(otherResult.StatusCode, Is.EqualTo("hidden_by_player"));
            Assert.That(otherResult.Slots, Is.Empty);
            Assert.That(otherResult.Target, Is.Null);
        });

        var selfResult = await reloadedService.InspectAsync(target, target).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(selfResult.Status, Is.EqualTo(EquipmentInspectStatus.Ok));
            Assert.That(selfResult.Slots, Has.Count.EqualTo(12));
        });

        reloadedService.SetHideEquipment(target, false);
        world.Clock.Advance(2000);
        var unhiddenResult = await reloadedService.InspectAsync(viewer, target).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(unhiddenResult.Status, Is.EqualTo(EquipmentInspectStatus.Ok));
            Assert.That(unhiddenResult.Slots, Has.Count.EqualTo(12));
        });
    }

    /// <summary>Out-of-range (&gt;16 tiles), different-map, missing/offline, and cross-realm targets are refused with empty slots.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OutOfRangeDifferentMapOfflineAndCrossRealmAreRejectedCleanlyAsync()
    {
        var world = new PlayerWorld { Realm = RealmKind.SeasonSix };
        var otherRealm = new PlayerWorld { Realm = RealmKind.SeasonSix };

        var farChar = CreateCharacter(world, "Far", 117, 100);
        var otherMapChar = CreateCharacter(world, "OtherMap", 100, 100, world.SecondMap.Definition);
        var crossRealmChar = CreateCharacter(otherRealm, "OtherRealm", 100, 100);
        PopulateAll12SlotsWithRichOptions(farChar);
        PopulateAll12SlotsWithRichOptions(otherMapChar);
        PopulateAll12SlotsWithRichOptions(crossRealmChar);

        var (viewer, _) = await world.EnterAsync(CreateCharacter(world, "Viewer", 100, 100)).ConfigureAwait(false);
        var (farTarget, _) = await world.EnterAsync(farChar).ConfigureAwait(false);
        var (otherMapTarget, _) = await world.EnterAsync(otherMapChar).ConfigureAwait(false);
        var (crossRealmTarget, _) = await otherRealm.EnterAsync(crossRealmChar).ConfigureAwait(false);

        await using var dv = viewer.ConfigureAwait(false);
        await using var df = farTarget.ConfigureAwait(false);
        await using var doMap = otherMapTarget.ConfigureAwait(false);
        await using var dc = crossRealmTarget.ConfigureAwait(false);

        var service = new EquipmentInspectService();

        var farResult = await service.InspectAsync(viewer, farTarget).ConfigureAwait(false);
        world.Clock.Advance(2000);
        var mapResult = await service.InspectAsync(viewer, otherMapTarget).ConfigureAwait(false);
        world.Clock.Advance(2000);
        var missingResult = await service.InspectAsync(viewer, (Player?)null).ConfigureAwait(false);
        world.Clock.Advance(2000);
        var offlineNameResult = await service.InspectAsync(viewer, "DoesNotExist").ConfigureAwait(false);
        world.Clock.Advance(2000);
        var realmResult = await service.InspectAsync(viewer, crossRealmTarget).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(farResult.Status, Is.EqualTo(EquipmentInspectStatus.OutOfRange));
            Assert.That(farResult.StatusCode, Is.EqualTo("out_of_range"));
            Assert.That(farResult.Slots, Is.Empty);
            Assert.That(farResult.Target, Is.Null);

            Assert.That(mapResult.Status, Is.EqualTo(EquipmentInspectStatus.DifferentMap));
            Assert.That(mapResult.StatusCode, Is.EqualTo("different_map"));
            Assert.That(mapResult.Slots, Is.Empty);
            Assert.That(mapResult.Target, Is.Null);

            Assert.That(missingResult.Status, Is.EqualTo(EquipmentInspectStatus.TargetNotFound));
            Assert.That(missingResult.StatusCode, Is.EqualTo("target_not_found"));
            Assert.That(missingResult.Slots, Is.Empty);

            Assert.That(offlineNameResult.Status, Is.EqualTo(EquipmentInspectStatus.TargetNotFound));
            Assert.That(offlineNameResult.Slots, Is.Empty);

            Assert.That(realmResult.Status, Is.EqualTo(EquipmentInspectStatus.TargetNotFound));
            Assert.That(realmResult.Slots, Is.Empty);
        });
    }

    /// <summary>Rate limiting allows at most one request every 2 seconds per viewer using the deterministic game clock.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task RateLimitEnforcesOneRequestPerTwoSecondsAsync()
    {
        var world = new PlayerWorld { Realm = RealmKind.SeasonSix };
        var targetChar = CreateCharacter(world, "Target", 105, 105);
        PopulateAll12SlotsWithRichOptions(targetChar);
        var (viewer, _) = await world.EnterAsync(CreateCharacter(world, "Viewer", 100, 100)).ConfigureAwait(false);
        var (target, _) = await world.EnterAsync(targetChar).ConfigureAwait(false);

        await using var dv = viewer.ConfigureAwait(false);
        await using var dt = target.ConfigureAwait(false);

        var service = new EquipmentInspectService();

        var first = await service.InspectAsync(viewer, target).ConfigureAwait(false);
        world.Clock.Advance(1999);
        var second = await service.InspectAsync(viewer, target).ConfigureAwait(false);
        world.Clock.Advance(1);
        var third = await service.InspectAsync(viewer, target).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(first.Status, Is.EqualTo(EquipmentInspectStatus.Ok));

            Assert.That(second.Status, Is.EqualTo(EquipmentInspectStatus.RateLimited));
            Assert.That(second.StatusCode, Is.EqualTo("rate_limited"));
            Assert.That(second.RetryAfterMilliseconds, Is.EqualTo(1));
            Assert.That(second.Slots, Is.Empty);
            Assert.That(second.Target, Is.Null);

            Assert.That(third.Status, Is.EqualTo(EquipmentInspectStatus.Ok));
            Assert.That(third.Slots, Has.Count.EqualTo(12));
        });
    }

    /// <summary>Classic 0.97d strips harmony, guardian/380, socket, and ancient fields while S6.3 and S9 retain them.</summary>
    /// <param name="realm">The realm kind to test.</param>
    /// <param name="expectStripped">Whether post-0.97d fields must be stripped.</param>
    /// <returns>The task.</returns>
    [TestCase(RealmKind.Classic, true)]
    [TestCase(RealmKind.SeasonSix, false)]
    [TestCase(RealmKind.SeasonNine, false)]
    public async Task ClassicStripsPost097dFieldsWhileModernSeasonsRetainThemAsync(RealmKind realm, bool expectStripped)
    {
        var world = new PlayerWorld { Realm = realm };
        var targetChar = CreateCharacter(world, "Target", 101, 101);
        PopulateAll12SlotsWithRichOptions(targetChar);
        var (viewer, _) = await world.EnterAsync(CreateCharacter(world, "Viewer", 100, 100)).ConfigureAwait(false);
        var (target, _) = await world.EnterAsync(targetChar).ConfigureAwait(false);

        await using var dv = viewer.ConfigureAwait(false);
        await using var dt = target.ConfigureAwait(false);

        var service = new EquipmentInspectService();
        var result = await service.InspectAsync(viewer, target).ConfigureAwait(false);

        Assert.That(result.Status, Is.EqualTo(EquipmentInspectStatus.Ok));
        Assert.That(result.ClassicStripped, Is.EqualTo(expectStripped));

        var weapon = result.Slots[0];
        Assert.Multiple(() =>
        {
            Assert.That(weapon.HasSkill, Is.True);
            Assert.That(weapon.HasLuck, Is.True);
            Assert.That(weapon.OptionLevel, Is.EqualTo(4));
            Assert.That(weapon.IsExcellent, Is.True);

            if (expectStripped)
            {
                Assert.That(weapon.HasHarmonyOption, Is.False);
                Assert.That(weapon.HarmonyOptions, Is.Empty);
                Assert.That(weapon.HasGuardianOption, Is.False);
                Assert.That(weapon.GuardianOptions, Is.Empty);
                Assert.That(weapon.SocketCount, Is.EqualTo(0));
                Assert.That(weapon.SocketOptions, Is.Empty);
                Assert.That(weapon.IsAncient, Is.False);
                Assert.That(weapon.AncientSetName, Is.Null);
                Assert.That(weapon.AncientSetDiscriminator, Is.EqualTo(0));
                Assert.That(weapon.AncientOptions, Is.Empty);
            }
            else
            {
                Assert.That(weapon.HasHarmonyOption, Is.True);
                Assert.That(weapon.HarmonyOptions, Has.Count.EqualTo(1));
                Assert.That(weapon.HasGuardianOption, Is.True);
                Assert.That(weapon.GuardianOptions, Has.Count.EqualTo(1));
                Assert.That(weapon.SocketCount, Is.EqualTo(3));
                Assert.That(weapon.SocketOptions, Has.Count.EqualTo(2));
                Assert.That(weapon.IsAncient, Is.True);
                Assert.That(weapon.AncientSetName, Is.EqualTo("Hyon"));
                Assert.That(weapon.AncientSetDiscriminator, Is.EqualTo(1));
                Assert.That(weapon.AncientOptions, Has.Count.EqualTo(1));
            }
        });
    }

    /// <summary>A viewer who has not entered the world receives <c>invalid_viewer</c> with empty slots.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ViewerOutsideWorldIsRejectedAsync()
    {
        var world = new PlayerWorld { Realm = RealmKind.SeasonSix };
        var (viewer, _) = await world.LogInAsync(PlayerState.CharacterSelection).ConfigureAwait(false);
        var (target, _) = await world.EnterAsync(CreateCharacter(world, "Target", 100, 100)).ConfigureAwait(false);

        await using var dv = viewer.ConfigureAwait(false);
        await using var dt = target.ConfigureAwait(false);

        var service = new EquipmentInspectService();
        var result = await service.InspectAsync(viewer, target).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(result.Status, Is.EqualTo(EquipmentInspectStatus.InvalidViewer));
            Assert.That(result.StatusCode, Is.EqualTo("invalid_viewer"));
            Assert.That(result.Slots, Is.Empty);
            Assert.That(result.Target, Is.Null);
        });
    }

    private static Character CreateCharacter(
        PlayerWorld world,
        string name,
        byte x,
        byte y,
        GameMapDefinition? map = null,
        int level = 100,
        int masterLevel = 0,
        int resets = 0)
    {
        var character = world.Character(x, y);
        character.Name = name;
        character.CurrentMap = map ?? world.FirstMap.Definition;
        character.Attributes.Add(new Model.StatAttribute(ModelBuilder.Stored(Stats.Level), level) { Id = Guid.NewGuid() });
        if (masterLevel > 0)
        {
            character.Attributes.Add(new Model.StatAttribute(ModelBuilder.Stored(Stats.MasterLevel), masterLevel) { Id = Guid.NewGuid() });
        }

        if (resets > 0)
        {
            character.Attributes.Add(new Model.StatAttribute(ModelBuilder.Stored(Stats.Resets), resets) { Id = Guid.NewGuid() });
        }

        return character;
    }

    private static void PopulateAll12SlotsWithRichOptions(Character target)
    {
        var items = target.Inventory!.Items;
        var weapon = CreateItem(0, 0, 19, "Divine Sword", 13, hasSkill: true, socketCount: 3);
        AddOption(weapon, ItemOptionTypes.Luck, number: 0, level: 1, index: 0, Stats.CriticalDamageChance, 0.05f);
        AddOption(weapon, ItemOptionTypes.Option, number: 1, level: 4, index: 1, Stats.MaximumPhysBaseDmg, 16f);
        AddOption(weapon, ItemOptionTypes.Excellent, number: 2, level: 1, index: 2, Stats.ExcellentDamageChance, 0.1f);
        AddOption(weapon, ItemOptionTypes.AncientBonus, number: 3, level: 1, index: 3, Stats.TotalStrength, 10f);
        AddOption(weapon, ItemOptionTypes.HarmonyOption, number: 4, level: 2, index: 4, Stats.MaximumPhysBaseDmg, 20f);
        AddOption(weapon, ItemOptionTypes.GuardianOption, number: 5, level: 1, index: 5, Stats.FinalDamageBonus, 200f);
        AddOption(weapon, ItemOptionTypes.SocketOption, number: 6, level: 1, index: 6, Stats.MaximumPhysBaseDmg, 30f);
        AddOption(weapon, ItemOptionTypes.SocketBonusOption, number: 7, level: 1, index: 7, Stats.FinalDamageBonus, 11f);
        weapon.ItemSetGroups.Add(new Model.ItemOfItemSet
        {
            AncientSetDiscriminator = 1,
            ItemSetGroup = new Model.ItemSetGroup { Name = "Hyon" },
        });
        items.Add(weapon);

        for (byte slot = 1; slot <= InventoryConstants.LastEquippableItemSlotIndex; slot++)
        {
            items.Add(CreateItem(slot, slot, slot, $"Gear-{slot}", slot));
        }
    }

    private static Model.Item CreateItem(
        byte slot,
        byte group,
        short number,
        string name,
        byte level,
        bool hasSkill = false,
        int socketCount = 0) => new()
        {
            Id = Guid.NewGuid(),
            ItemSlot = slot,
            Level = level,
            Durability = 100,
            HasSkill = hasSkill,
            SocketCount = socketCount,
            Definition = new Model.ItemDefinition
            {
                Id = Guid.NewGuid(),
                Group = group,
                Number = number,
                Name = name,
                Durability = 100,
                Width = 1,
                Height = 1,
            },
        };

    private static void AddOption(
        Model.Item item,
        ItemOptionType type,
        int number,
        int level,
        int index,
        AttributeDefinition targetAttribute,
        float value)
    {
        var boost = new Model.PowerUpDefinitionValue { Id = Guid.NewGuid() };
        boost.ConstantValue.Value = value;
        var powerUp = new Model.PowerUpDefinition
        {
            TargetAttribute = targetAttribute,
            Boost = boost,
        };
        item.ItemOptions.Add(new Model.ItemOptionLink
        {
            Id = Guid.NewGuid(),
            Level = level,
            Index = index,
            ItemOption = new Model.IncreasableItemOption
            {
                Id = Guid.NewGuid(),
                Number = number,
                OptionType = type,
                PowerUpDefinition = powerUp,
            },
        });
    }

    private sealed class InMemoryStateStore : IHnmoStateStore
    {
        private readonly Dictionary<string, object> _sections = new(StringComparer.OrdinalIgnoreCase);

        public T? Read<T>(string? fileName, string sectionKey)
            where T : class
            => this._sections.TryGetValue($"{fileName}::{sectionKey}", out var value) ? value as T : null;

        public T Update<T>(string? fileName, string sectionKey, Func<T?, T> update)
            where T : class
        {
            var key = $"{fileName}::{sectionKey}";
            var current = this._sections.TryGetValue(key, out var existing) ? existing as T : null;
            var next = update(current);
            this._sections[key] = next;
            return next;
        }
    }
}
