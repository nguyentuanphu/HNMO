// <copyright file="GameplayFixes110Wave2Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.ItemCrafting;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions.Craftings;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Views.NPC;
using HNMO.Interfaces;
using HNMO.Pathfinding;
using BasicModel = HNMO.Persistence.BasicModel;

/// <summary>
/// Regression tests for the 1.1.0 Wave 2 gameplay fixes (GAME-110-ITEMS-DROPS-FIXES).
/// </summary>
[TestFixture]
[NonParallelizable]
public class GameplayFixes110Wave2Tests
{
    /// <summary>Starts each test with a clean gift registry.</summary>
    [SetUp]
    public void SetUp() => GiftItemRegistry.ResetForTests();

    /// <summary>
    /// Fix 1: <see cref="GuardianOptionCrafting"/> rejects crafting when 0 Level-380 items are provided.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task GuardianOptionCraftingRejectsZeroTargetItemsAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var jewelDef = new BasicModel.ItemDefinition { Group = 14, Number = 31, Name = "Jewel of Guardian", Durability = 1 };
        var targetDef = new BasicModel.ItemDefinition { Group = 0, Number = 22, Name = "Bone Blade", Durability = 100 };
        var optionDef = new BasicModel.ItemOptionDefinition();
        optionDef.PossibleOptions.Add(new BasicModel.IncreasableItemOption { OptionType = ItemOptionTypes.GuardianOption });
        targetDef.PossibleItemOptions.Add(optionDef);

        var settings = new BasicModel.SimpleCraftingSettings
        {
            Money = 10_000_000,
            SuccessPercent = 80,
        };
        settings.RequiredItems.Add(new BasicModel.ItemCraftingRequiredItem
        {
            Reference = GuardianOptionCrafting.ItemReference,
            MinimumAmount = 0,
            MaximumAmount = 1,
        });
        settings.RequiredItems.Add(new BasicModel.ItemCraftingRequiredItem
        {
            Reference = 0,
            MinimumAmount = 1,
            MaximumAmount = 1,
            PossibleItems = { jewelDef },
        });

        var handler = new GuardianOptionCrafting(settings);

        var jewel = player.PersistenceContext.CreateNew<Item>();
        jewel.Definition = jewelDef;
        jewel.Durability = 1;
        Assert.That(await player.TemporaryStorage!.AddItemAsync(0, jewel).ConfigureAwait(false), Is.True);

        // 0 target items -> rejected.
        var zeroResult = handler.TryGetRequiredItems(player, out _, out _);
        Assert.That(zeroResult, Is.EqualTo(CraftingResult.LackingMixItems));

        // 1 target item -> accepted.
        var item1 = player.PersistenceContext.CreateNew<Item>();
        item1.Definition = targetDef;
        item1.Durability = 100;
        Assert.That(await player.TemporaryStorage.AddItemAsync(1, item1).ConfigureAwait(false), Is.True);
        Assert.That(handler.TryGetRequiredItems(player, out _, out _), Is.Null);

        // 2 target items -> rejected as TooManyItems.
        var item2 = player.PersistenceContext.CreateNew<Item>();
        item2.Definition = targetDef;
        item2.Durability = 100;
        Assert.That(await player.TemporaryStorage.AddItemAsync(2, item2).ConfigureAwait(false), Is.True);
        Assert.That(handler.TryGetRequiredItems(player, out _, out _), Is.EqualTo(CraftingResult.TooManyItems));
    }

    /// <summary>
    /// Fix 2: <see cref="DefaultDropGenerator.GenerateItemDropsAsync(MonsterDefinition, int, Player, GameMapDefinition?)"/>
    /// uses the captured kill map even if the killer warps to another map or disconnects.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task DefaultDropGeneratorUsesCapturedMapWhenKillerWarpsOrDisconnectsAsync()
    {
        var gameContext = GameContextTestHelper.CreateGameContext();
        var player = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);

        var dropItemDef = new BasicModel.ItemDefinition { Group = 14, Number = 13, Name = "Jewel of Bless", Durability = 1, DropsFromMonsters = true };
        var mapADropGroup = new BasicModel.DropItemGroup { Chance = 1.0, MinimumMonsterLevel = 1, MaximumMonsterLevel = 100, Description = "MapA Only" };
        mapADropGroup.PossibleItems.Add(dropItemDef);

        var mapADef = new BasicModel.GameMapDefinition { Number = 1, Name = "MapA", TerrainData = new byte[ushort.MaxValue + 3] };
        mapADef.DropItemGroups.Add(mapADropGroup);

        var mapBDef = new BasicModel.GameMapDefinition { Number = 2, Name = "MapB", TerrainData = new byte[ushort.MaxValue + 3] };
        gameContext.Configuration.Maps.Add(mapADef);
        gameContext.Configuration.Maps.Add(mapBDef);

        var monster = new BasicModel.MonsterDefinition { Id = Guid.NewGuid(), NumberOfMaximumItemDrops = 1 };
        monster.Attributes.Add(new BasicModel.MonsterAttribute { AttributeDefinition = Stats.Level, Value = 10 });

        var randomizer = new Mock<IRandomizer>();
        randomizer.Setup(r => r.NextDouble()).Returns(0.0);
        randomizer.Setup(r => r.NextInt(It.IsAny<int>(), It.IsAny<int>())).Returns<int, int>((min, _) => min);
        var generator = new DefaultDropGenerator(gameContext.Configuration, randomizer.Object);

        // Simulate killer warped to MapB while kill happened on MapA.
        var mapB = new GameMap(mapBDef, TimeSpan.FromSeconds(60), 1);
        player.CurrentMap = mapB;

        var (itemsWarped, _) = await generator.GenerateItemDropsAsync(monster, 0, player, mapADef).ConfigureAwait(false);
        Assert.That(itemsWarped.Select(i => i.Definition), Is.EqualTo(new[] { dropItemDef }));

        // Simulate killer disconnected (CurrentMap == null, SelectedCharacter == null).
        player.CurrentMap = null;
        await player.SetSelectedCharacterAsync(null).ConfigureAwait(false);

        var (itemsDisconnected, _) = await generator.GenerateItemDropsAsync(monster, 0, player, mapADef).ConfigureAwait(false);
        Assert.That(itemsDisconnected.Select(i => i.Definition), Is.EqualTo(new[] { dropItemDef }));
    }

    /// <summary>
    /// Fix 2 (end-to-end): <see cref="Monster"/> delayed drop lands on the death map even if the killer warps away within 1 second.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MonsterDelayedDropLandsOnDeathMapAfterKillerWarpsAsync()
    {
        var rewardDef = new BasicModel.ItemDefinition { Group = 14, Number = 14, Name = "Jewel of Soul", Durability = 1 };
        var dropGenerator = new Mock<IDropGenerator>();
        dropGenerator.Setup(g => g.GenerateItemDropsAsync(It.IsAny<MonsterDefinition>(), It.IsAny<int>(), It.IsAny<Player>()))
            .ReturnsAsync(([new BasicModel.Item { Definition = rewardDef, Durability = 1 }], (uint?)null));

        var gameContext = GameContextTestHelper.CreateGameContext(dropGenerator: dropGenerator.Object);
        var killer = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        var deathMap = killer.CurrentMap!;

        var otherMapDef = new BasicModel.GameMapDefinition { Number = 9, Name = "OtherMap", TerrainData = new byte[ushort.MaxValue + 3] };
        var otherMap = new GameMap(otherMapDef, TimeSpan.FromSeconds(60), 1);

        var monsterDef = new BasicModel.MonsterDefinition { Id = Guid.NewGuid(), Designation = "Test Goblin", ObjectKind = NpcObjectKind.Monster };
        monsterDef.Attributes.Add(new BasicModel.MonsterAttribute { AttributeDefinition = Stats.MaximumHealth, Value = 10 });
        monsterDef.Attributes.Add(new BasicModel.MonsterAttribute { AttributeDefinition = Stats.Level, Value = 1 });
        var spawnArea = new BasicModel.MonsterSpawnArea { MonsterDefinition = monsterDef, GameMap = deathMap.Definition, Quantity = 1, X1 = 10, X2 = 10, Y1 = 10, Y2 = 10 };
        var monster = new Monster(spawnArea, monsterDef, deathMap, dropGenerator.Object, new Mock<INpcIntelligence>().Object, gameContext.PlugInManager, gameContext.PathFinderPool);
        monster.Initialize();
        await deathMap.AddAsync(monster).ConfigureAwait(false);

        await monster.ReflectDamageAsync(killer, 1_000_000).ConfigureAwait(false);

        // Killer warps to another map immediately after killing the monster.
        killer.CurrentMap = otherMap;

        await Task.Delay(1250).ConfigureAwait(false);

        var dropsOnDeathMap = deathMap.GetDropsInRange(new Point(10, 10), 10).OfType<DroppedItem>().ToList();
        var dropsOnOtherMap = otherMap.GetDropsInRange(new Point(10, 10), 10).OfType<DroppedItem>().ToList();
        Assert.That(dropsOnDeathMap, Has.Count.EqualTo(1));
        Assert.That(dropsOnDeathMap[0].Item.Definition, Is.EqualTo(rewardDef));
        Assert.That(dropsOnOtherMap, Is.Empty);
    }

    /// <summary>
    /// Fix 3: Opening a bound box via <see cref="ItemBoxDroppedPlugIn"/> binds the dropped reward and restricts pickup to the opener.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task BoundItemBoxBindsRewardAndPreventsPartyPickupAsync()
    {
        var reward = new BasicModel.Item { Definition = new BasicModel.ItemDefinition { Name = "Dragon Armor", Durability = 1 }, Durability = 1 };
        var dropGenerator = new Mock<IDropGenerator>();
        dropGenerator.Setup(g => g.GenerateItemDrop(It.IsAny<IEnumerable<DropItemGroup>>()))
            .Returns((reward, (uint?)null, ItemDropEffect.Undefined));

        var gameContext = GameContextTestHelper.CreateGameContext(dropGenerator: dropGenerator.Object);
        var opener = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        var partyMember = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        var party = new Party(new PartyManager(5, new NullLogger<Party>()), 5, new NullLogger<Party>());
        await party.AddAsync(opener).ConfigureAwait(false);
        await party.AddAsync(partyMember).ConfigureAwait(false);

        var box = new BasicModel.Item { Definition = new BasicModel.ItemDefinition { Name = "Box of Kundun" }, Level = 0, Serial = Guid.NewGuid() };
        box.Definition!.DropItems.Add(new BasicModel.ItemDropItemGroup { SourceItemLevel = 0 });
        var giftTime = new DateTimeOffset(2026, 5, 1, 0, 0, 0, TimeSpan.Zero);
        var giftGuid = Guid.NewGuid();
        GiftItemRegistry.Register(new GiftItemTag(box.Serial!.Value, IsGift: true, IsBound: true, GiftId: giftGuid, Source: "AdminGrant", GrantedBy: "Admin", Reason: "Test", CreatedAtUtc: giftTime));

        var dropArgs = new IItemDropPlugIn.ItemDropArguments();
        await new ItemBoxDroppedPlugIn().HandleItemDropAsync(opener, box, opener.Position, dropArgs).ConfigureAwait(false);

        Assert.That(dropArgs.WasHandled, Is.True);
        Assert.That(dropArgs.Success, Is.True);
        var droppedItem = opener.CurrentMap!.GetDropsInRange(opener.Position, 5).OfType<DroppedItem>().Single();

        Assert.That(GiftItemRegistry.IsBound(droppedItem.Item.Serial), Is.True);
        var rewardTag = GiftItemRegistry.GetTag(droppedItem.Item.Serial);
        Assert.That(rewardTag, Is.Not.Null);
        Assert.That(rewardTag!.GiftId, Is.EqualTo(giftGuid));
        Assert.That(rewardTag.CreatedAtUtc, Is.EqualTo(giftTime));

        Assert.That(droppedItem.IsPlayerAnOwner(opener), Is.True);
        Assert.That(droppedItem.IsPlayerAnOwner(partyMember), Is.False);
        var (memberPickedUp, _) = await droppedItem.TryPickUpByAsync(partyMember).ConfigureAwait(false);
        Assert.That(memberPickedUp, Is.False);
    }

    /// <summary>
    /// Fix 4: <see cref="FenrirUpgradeCrafting"/> rejects a Fenrir that already has a Black, Blue, or Gold option.
    /// </summary>
    /// <param name="optionName">The existing Fenrir option name.</param>
    /// <returns>The task.</returns>
    [TestCase("BlackFenrir")]
    [TestCase("BlueFenrir")]
    [TestCase("GoldFenrir")]
    public async Task FenrirUpgradeCraftingRejectsAlreadyUpgradedFenrirAsync(string optionName)
    {
        var resolvedType = optionName switch
        {
            "BlackFenrir" => ItemOptionTypes.BlackFenrir,
            "BlueFenrir" => ItemOptionTypes.BlueFenrir,
            _ => ItemOptionTypes.GoldFenrir,
        };

        await AssertFenrirUpgradeRejectsOptionAsync(resolvedType).ConfigureAwait(false);
    }

    /// <summary>
    /// Fix 5: <see cref="DroppedItem"/> snapshots its owners so concurrent mutations to the source collection never throw.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task DroppedItemSnapshotsOwnersAgainstConcurrentMutationAsync()
    {
        var gameContext = GameContextTestHelper.CreateGameContext();
        var owner = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        var outsider = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        var ownersList = new List<object> { owner };

        var item = new BasicModel.Item { Definition = new BasicModel.ItemDefinition { Name = "Test" }, Durability = 1 };
        var droppedItem = new DroppedItem(item, owner.Position, owner.CurrentMap!, null, ownersList);

        // Mutate the original list after DroppedItem creation.
        ownersList.Clear();
        ownersList.Add(outsider);

        Assert.That(droppedItem.IsPlayerAnOwner(owner), Is.True);
        Assert.That(droppedItem.IsPlayerAnOwner(outsider), Is.False);
    }

    private static async Task AssertFenrirUpgradeRejectsOptionAsync(ItemOptionType existingOptionType)
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var fenrirDef = new BasicModel.ItemDefinition { Group = 13, Number = 37, Name = "Horn of Fenrir", Durability = 255 };
        var chaosDef = new BasicModel.ItemDefinition { Group = 12, Number = 15, Name = "Jewel of Chaos", Durability = 1 };
        var lifeDef = new BasicModel.ItemDefinition { Group = 14, Number = 16, Name = "Jewel of Life", Durability = 1 };
        var weaponDef = new BasicModel.ItemDefinition { Group = 0, Number = 0, Name = "Kris", Width = 1, Height = 2, Durability = 20 };
        weaponDef.ItemSlot = new BasicModel.ItemSlotType { ItemSlots = { 0 } };
        weaponDef.BasePowerUpAttributes.Add(new BasicModel.ItemBasePowerUpDefinition { TargetAttribute = Stats.AttackSpeedByWeapon });

        var fenrir = player.PersistenceContext.CreateNew<Item>();
        fenrir.Definition = fenrirDef;
        fenrir.Durability = 255;
        fenrir.ItemOptions.Add(new BasicModel.ItemOptionLink
        {
            ItemOption = new BasicModel.IncreasableItemOption { OptionType = existingOptionType },
        });
        Assert.That(await player.TemporaryStorage!.AddItemAsync(0, fenrir).ConfigureAwait(false), Is.True);

        var chaos = player.PersistenceContext.CreateNew<Item>();
        chaos.Definition = chaosDef;
        chaos.Durability = 1;
        Assert.That(await player.TemporaryStorage.AddItemAsync(1, chaos).ConfigureAwait(false), Is.True);

        for (byte i = 0; i < 5; i++)
        {
            var life = player.PersistenceContext.CreateNew<Item>();
            life.Definition = lifeDef;
            life.Durability = 1;
            Assert.That(await player.TemporaryStorage.AddItemAsync((byte)(2 + i), life).ConfigureAwait(false), Is.True);
        }

        var weapon = player.PersistenceContext.CreateNew<Item>();
        weapon.Definition = weaponDef;
        weapon.Level = 9;
        weapon.Durability = 20;
        weapon.ItemOptions.Add(new BasicModel.ItemOptionLink
        {
            ItemOption = new BasicModel.IncreasableItemOption { OptionType = ItemOptionTypes.Option },
            Level = 1,
        });
        Assert.That(await player.TemporaryStorage.AddItemAsync(10, weapon).ConfigureAwait(false), Is.True);

        var handler = new FenrirUpgradeCrafting();
        var result = handler.TryGetRequiredItems(player, out _, out _);

        Assert.That(result, Is.EqualTo(CraftingResult.IncorrectMixItems));
    }
}
