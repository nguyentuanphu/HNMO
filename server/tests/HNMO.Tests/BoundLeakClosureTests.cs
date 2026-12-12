// <copyright file="BoundLeakClosureTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using Moq;
using HNMO.DataModel;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Configuration.Quests;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions.ItemConsumeActions;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.PlayerActions.Items.ItemRegistration;
using HNMO.GameLogic.PlayerActions.Quests;
using HNMO.GameLogic.PlugIns.ItemRegistration;
using HNMO.Interfaces;
using BasicModel = HNMO.Persistence.BasicModel;

/// <summary>
/// K3 leak closure (#569 part 1): paths where a bound item went into something that came out unbound. Every case has
/// a control where the same input is not bound and the output stays free.
/// </summary>
[TestFixture]
[NonParallelizable]
public class BoundLeakClosureTests
{
    private const byte JewelSlot = 12;
    private const byte TargetSlot = 14;

    /// <summary>Starts every test with an empty tag registry.</summary>
    [SetUp]
    public void SetUp() => GiftItemRegistry.ResetForTests();

    /// <summary>Leaves an empty tag registry for the next fixture.</summary>
    [TearDown]
    public void TearDown() => GiftItemRegistry.ResetForTests();

    /// <summary>A bound Jewel of Bless makes the item it upgrades bound; an unbound jewel leaves it free.</summary>
    /// <param name="jewelBound">Whether the jewel is bound.</param>
    [TestCase(true)]
    [TestCase(false)]
    public async ValueTask ABoundJewelBindsTheItemItUpgradesAsync(bool jewelBound)
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var target = CreateUpgradeableItem();
        await player.Inventory!.AddItemAsync(TargetSlot, target).ConfigureAwait(false);
        var bless = new BasicModel.Item { Definition = new BasicModel.ItemDefinition { Width = 1, Height = 1, Group = 14, Number = 13 }, Durability = 1, Serial = Guid.NewGuid() };
        await player.Inventory.AddItemAsync(JewelSlot, bless).ConfigureAwait(false);
        if (jewelBound)
        {
            Bind(bless);
        }

        var consumed = await new BlessJewelConsumeHandlerPlugIn().ConsumeItemAsync(player, bless, target, FruitUsage.Undefined).ConfigureAwait(false);

        Assert.That(consumed, Is.True);
        Assert.That(target.Level, Is.EqualTo(1));
        Assert.That(GiftItemRegistry.IsBound(target.Serial), Is.EqualTo(jewelBound));
    }

    /// <summary>An unbound jewel on a bound item never makes it free.</summary>
    [Test]
    public async ValueTask AnUnboundJewelKeepsABoundItemBoundAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var target = CreateUpgradeableItem();
        Bind(target);
        await player.Inventory!.AddItemAsync(TargetSlot, target).ConfigureAwait(false);
        var bless = new BasicModel.Item { Definition = new BasicModel.ItemDefinition { Width = 1, Height = 1, Group = 14, Number = 13 }, Durability = 1, Serial = Guid.NewGuid() };
        await player.Inventory.AddItemAsync(JewelSlot, bless).ConfigureAwait(false);

        await new BlessJewelConsumeHandlerPlugIn().ConsumeItemAsync(player, bless, target, FruitUsage.Undefined).ConfigureAwait(false);

        Assert.That(GiftItemRegistry.IsBound(target.Serial), Is.True);
    }

    /// <summary>A bound item handed in for a quest makes the quest's item reward bound.</summary>
    /// <param name="handInBound">Whether the handed-in item is bound.</param>
    [TestCase(true)]
    [TestCase(false)]
    public async ValueTask AQuestRewardFromABoundHandInIsBoundAsync(bool handInBound)
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var questItemDefinition = new BasicModel.ItemDefinition { Name = "Scroll of Emperor", Group = 14, Number = 17, Width = 1, Height = 1 };
        var rewardDefinition = new BasicModel.ItemDefinition { Name = "Reward Box", Group = 14, Number = 32, Width = 1, Height = 1 };
        var questNpcDef = new BasicModel.MonsterDefinition { Number = 257, Designation = "Quest NPC" };
        var quest = new BasicModel.QuestDefinition { Group = 18, Number = 1, QuestGiver = questNpcDef };
        quest.RequiredItems.Add(new BasicModel.QuestItemRequirement { Item = questItemDefinition, MinimumNumber = 1 });
        quest.Rewards.Add(new BasicModel.QuestReward { RewardType = QuestRewardType.Item, Value = 1, ItemReward = new BasicModel.Item { Definition = rewardDefinition, Durability = 1 } });
        questNpcDef.Quests.Add(quest);
        var state = new BasicModel.CharacterQuestState { Group = 18, ActiveQuest = quest };
        Mock.Get(player.SelectedCharacter!).Setup(c => c.QuestStates).Returns(new List<CharacterQuestState> { state });
        player.OpenedNpc = new NonPlayerCharacter(new BasicModel.MonsterSpawnArea(), questNpcDef, player.CurrentMap!);
        var handIn = new BasicModel.Item { Definition = questItemDefinition, Durability = 1, Serial = Guid.NewGuid() };
        await player.Inventory!.AddItemAsync(JewelSlot, handIn).ConfigureAwait(false);
        if (handInBound)
        {
            Bind(handIn);
        }

        await new QuestCompletionAction().CompleteQuestAsync(player, 18, 1).ConfigureAwait(false);

        var reward = player.Inventory.Items.Single(i => i.Definition == rewardDefinition);
        Assert.That(player.Inventory.Items, Does.Not.Contain(handIn));
        Assert.That(GiftItemRegistry.IsBound(reward.Serial), Is.EqualTo(handInBound));
    }

    /// <summary>
    /// A bound Rena registered before the last (unbound) one still makes the registration reward bound, and the reward
    /// on the ground is only for the registering player. After the reward the marker is spent: the next round of
    /// unbound Renas gives a free reward.
    /// </summary>
    /// <param name="firstBound">Whether the first of the two Renas is bound.</param>
    [TestCase(true)]
    [TestCase(false)]
    public async ValueTask ARegistrationRewardRemembersABoundRenaAsync(bool firstBound)
    {
        var rewardDefinition = new BasicModel.ItemDefinition { Name = "Reward Jewel", Group = 14, Number = 14, Width = 1, Height = 1, Durability = 1 };
        var dropGroup = new BasicModel.DropItemGroup { Chance = 1.0 };
        dropGroup.PossibleItems.Add(rewardDefinition);
        var player = await CreateRegistrationPlayerAsync(dropGroup).ConfigureAwait(false);
        var other = await PlayerTestHelper.CreatePlayerAsync(player.GameContext).ConfigureAwait(false);

        var first = await this.RegisterRenaAsync(player, firstBound).ConfigureAwait(false);
        var second = await this.RegisterRenaAsync(player, false).ConfigureAwait(false);

        Assert.That(first && second, Is.True);
        Assert.That(player.Money, Is.GreaterThan(0), "reward given");
        var drop = player.CurrentMap!.GetDropsInRange(player.Position, 5).OfType<DroppedItem>().Single();
        Assert.That(GiftItemRegistry.IsBound(drop.Item.Serial), Is.EqualTo(firstBound));
        if (firstBound)
        {
            var (pickedByOther, _) = await drop.TryPickUpByAsync(other).ConfigureAwait(false);
            Assert.That(pickedByOther, Is.False, "a bound reward on the ground is not for another player");
        }

        await player.CurrentMap.RemoveAsync(drop).ConfigureAwait(false);
        await this.RegisterRenaAsync(player, false).ConfigureAwait(false);
        await this.RegisterRenaAsync(player, false).ConfigureAwait(false);
        var nextDrop = player.CurrentMap.GetDropsInRange(player.Position, 5).OfType<DroppedItem>().Single();
        Assert.That(GiftItemRegistry.IsBound(nextDrop.Item.Serial), Is.False, "the marker is spent with the first reward");
    }

    /// <summary>A bound item on the ground with a named owner can't be taken by someone else; the owner can.</summary>
    /// <param name="bound">Whether the dropped item is bound.</param>
    [TestCase(true)]
    [TestCase(false)]
    public async ValueTask ABoundDropIsOnlyForItsOwnerAsync(bool bound)
    {
        // The test configuration has no drop time: a drop's remove timer would fire at once, and a removed drop has no
        // owners any more, so the result would depend on the timing (it failed in CI). The map gets a drop time first.
        var context = GameContextTestHelper.CreateGameContext([]);
        context.Configuration.ItemDropDuration = TimeSpan.FromMinutes(5);
        var owner = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
        var other = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
        var item = new BasicModel.Item { Definition = new BasicModel.ItemDefinition { Name = "Box", Width = 1, Height = 1, Durability = 1 }, Durability = 1, Serial = Guid.NewGuid() };
        if (bound)
        {
            Bind(item);
        }

        // No owner time to wait out: the drop is old enough for anyone, so only the bound rule can refuse.
        var drop = new DroppedItem(item, other.Position, other.CurrentMap!, owner, [owner]);
        typeof(DroppedItem).GetField("_dropTimestamp", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .SetValue(drop, DateTime.UtcNow.AddHours(-1));

        var (picked, _) = await drop.TryPickUpByAsync(other).ConfigureAwait(false);

        Assert.That(picked, Is.EqualTo(!bound));
    }

    /// <summary>
    /// K3: a bound drop whose owner list was cleared (the drop is disposed: removed from the map while someone picks it
    /// up) is still only for its named owners. Before, the bound check read the cleared list and let anyone take it.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async ValueTask ABoundDropKeepsItsOwnersAfterTheListIsClearedAsync()
    {
        var context = GameContextTestHelper.CreateGameContext([]);
        context.Configuration.ItemDropDuration = TimeSpan.FromMinutes(5);
        var owner = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
        var other = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
        var item = new BasicModel.Item { Definition = new BasicModel.ItemDefinition { Name = "Box", Width = 1, Height = 1, Durability = 1 }, Durability = 1, Serial = Guid.NewGuid() };
        Bind(item);
        var drop = new DroppedItem(item, other.Position, other.CurrentMap!, owner, [owner]);
        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        typeof(DroppedItem).GetField("_dropTimestamp", flags)!.SetValue(drop, DateTime.UtcNow.AddHours(-1));
        typeof(DroppedItem).GetField("_owners", flags)!.SetValue(drop, null);

        Assert.That((await drop.TryPickUpByAsync(other).ConfigureAwait(false)).Success, Is.False);
    }

    /// <summary>
    /// K3: a registration count reset (a new round, or a crash before the reward) leaves no stale bound marker: the next
    /// round of free Renas gives a free reward. Before, the marker of a bound Rena from the old round bound it.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async ValueTask AResetRegistrationRoundForgetsAnOldBoundRenaAsync()
    {
        var rewardDefinition = new BasicModel.ItemDefinition { Name = "Reward Jewel", Group = 14, Number = 14, Width = 1, Height = 1, Durability = 1 };
        var dropGroup = new BasicModel.DropItemGroup { Chance = 1.0 };
        dropGroup.PossibleItems.Add(rewardDefinition);
        var player = await CreateRegistrationPlayerAsync(dropGroup).ConfigureAwait(false);

        Assert.That(await this.RegisterRenaAsync(player, true).ConfigureAwait(false), Is.True);
        foreach (var stat in player.SelectedCharacter!.Attributes.Where(a => a.Definition == HNMO.GameLogic.Attributes.Stats.RegisteredRenas))
        {
            stat.Value = 0; // the count was reset; the marker of the bound Rena is still there
        }

        await this.RegisterRenaAsync(player, false).ConfigureAwait(false);
        await this.RegisterRenaAsync(player, false).ConfigureAwait(false);

        var drop = player.CurrentMap!.GetDropsInRange(player.Position, 5).OfType<DroppedItem>().Single();
        Assert.That(GiftItemRegistry.IsBound(drop.Item.Serial), Is.False);
    }

    /// <summary>
    /// K3: an item a player loses in a mini-game (Blood Castle's quest item, Illusion Temple's relic at death) is, when
    /// bound, only for that player, even after the owner time; a free one is for anyone.
    /// </summary>
    /// <param name="bound">Whether the lost item is bound.</param>
    /// <returns>A task.</returns>
    [TestCase(true)]
    [TestCase(false)]
    public async ValueTask ABoundItemLostInAMiniGameIsOnlyForItsOwnerAsync(bool bound)
    {
        var context = GameContextTestHelper.CreateGameContext([]);
        context.Configuration.ItemDropDuration = TimeSpan.FromMinutes(5);
        var owner = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
        var other = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
        var item = new BasicModel.Item { Definition = new BasicModel.ItemDefinition { Name = "Relic", Width = 1, Height = 1, Durability = 1 }, Durability = 1, Serial = Guid.NewGuid() };
        if (bound)
        {
            Bind(item);
        }

        var drop = DroppedItem.LostBy(item, other.Position, other.CurrentMap!, owner);
        typeof(DroppedItem).GetField("_dropTimestamp", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .SetValue(drop, DateTime.UtcNow.AddHours(-1));

        Assert.That((await drop.TryPickUpByAsync(other).ConfigureAwait(false)).Success, Is.EqualTo(!bound));
        if (bound)
        {
            Assert.That((await drop.TryPickUpByAsync(owner).ConfigureAwait(false)).Success, Is.True, "its owner gets it back");
        }
    }

    private static async ValueTask<Player> CreateRegistrationPlayerAsync(DropItemGroup dropGroup)
    {
        var drops = new Mock<IDropGenerator>();
        drops.Setup(d => d.GenerateItemDrop(dropGroup)).Returns(() => new BasicModel.Item { Definition = dropGroup.PossibleItems.First(), Durability = 1 });
        var context = GameContextTestHelper.CreateGameContext(
            [
                new HNMO.PlugIns.PlugInConfiguration { TypeId = typeof(GoldenArcherRegistrationStrategy).GUID, IsActive = true },
                new HNMO.PlugIns.PlugInConfiguration { TypeId = typeof(ItemRegistrationFeaturePlugIn).GUID, IsActive = true },
            ],
            dropGenerator: drops.Object);

        // A drop time, so the reward drop isn't removed (and loses its owners) while the test looks at it.
        context.Configuration.ItemDropDuration = TimeSpan.FromMinutes(5);
        var player = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
        player.GameContext.Configuration.MaximumInventoryMoney = int.MaxValue;
        var config = new ItemRegistrationConfiguration
        {
            Rules = new List<NpcItemRegistrationRule>
            {
                new() { NpcNumber = 236, AcceptedItemGroup = 14, AcceptedItemNumber = 21, RequiredItemsCount = 2, RewardZen = 1, RewardDropItemGroup = dropGroup },
            },
        };
        if (player.GameContext.FeaturePlugIns.GetPlugIn<ItemRegistrationFeaturePlugIn>() is { } feature)
        {
            feature.Configuration = config;
        }
        else
        {
            player.GameContext.FeaturePlugIns.AddPlugIn(new ItemRegistrationFeaturePlugIn { Configuration = config }, true);
        }

        player.GameContext.PlugInManager.RegisterPlugIn<IItemRegistrationStrategy, GoldenArcherRegistrationStrategy>();
        player.OpenedNpc = new Mock<NonPlayerCharacter>(new BasicModel.MonsterSpawnArea(), new BasicModel.MonsterDefinition { Number = 236 }, player.CurrentMap!).Object;
        return player;
    }

    private static Item CreateUpgradeableItem()
    {
        var item = new Mock<Item>();
        item.SetupAllProperties();
        item.Setup(i => i.ItemOptions).Returns(new List<ItemOptionLink>());
        item.Setup(i => i.ItemSetGroups).Returns(new List<ItemOfItemSet>());
        var definition = new Mock<ItemDefinition>();
        definition.SetupAllProperties();
        definition.Setup(d => d.PossibleItemOptions).Returns(new List<ItemOptionDefinition>());
        definition.Setup(d => d.BasePowerUpAttributes).Returns(new List<ItemBasePowerUpDefinition>());
        definition.Object.MaximumItemLevel = 15;
        var itemSlot = new Mock<ItemSlotType>();
        itemSlot.Setup(s => s.ItemSlots).Returns(new List<int> { InventoryConstants.LeftHandSlot });
        definition.Setup(d => d.ItemSlot).Returns(itemSlot.Object);
        definition.Object.Width = 1;
        definition.Object.Height = 2;
        item.Object.Definition = definition.Object;
        item.Object.Durability = 1;
        item.Object.Serial = Guid.NewGuid();
        return item.Object;
    }

    private static void Bind(Item item)
        => GiftItemRegistry.Register(new GiftItemTag(item.EnsureSerial(), IsGift: true, IsBound: true, GiftId: Guid.NewGuid(), Source: "GiftBox", GrantedBy: "host", Reason: "test", CreatedAtUtc: DateTimeOffset.UtcNow));

    private async ValueTask<bool> RegisterRenaAsync(Player player, bool bound)
    {
        var rena = new BasicModel.Item { Definition = new BasicModel.ItemDefinition { Group = 14, Number = 21, Width = 1, Height = 1 }, Durability = 1, Serial = Guid.NewGuid() };
        if (bound)
        {
            Bind(rena);
        }

        await player.Inventory!.AddItemAsync(JewelSlot, rena).ConfigureAwait(false);
        return await new ItemRegistrationAction().RegisterAsync(player).ConfigureAwait(false);
    }
}
