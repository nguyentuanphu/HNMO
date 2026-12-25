// <copyright file="ItemCostsTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using System.Text.Json;
using Moq;
using HNMO.DataModel.Configuration.Quests;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.PlayerActions.Items.ItemRegistration;
using HNMO.GameLogic.PlayerActions.Quests;
using HNMO.GameLogic.PlugIns.AccountSafety;
using HNMO.GameLogic.PlugIns.ChatCommands;
using HNMO.GameLogic.PlugIns.ItemMarket;
using HNMO.GameLogic.PlugIns.ItemRegistration;
using HNMO.GameLogic.PlugIns.ResetOptions;
using HNMO.GameLogic.PlugIns.S6Events;
using HNMO.GameLogic.Resets;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.Inventory;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.PlugIns;
using BasicModel = HNMO.Persistence.BasicModel;

/// <summary>
/// A cost which is paid with items (<see cref="ItemCosts"/>) takes only the needed pieces from the bag: no worn items and
/// no items which are locked by the account safety. Clearing the inventory keeps protected items.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class ItemCostsTest
{
    private const byte WornSlot = 0;
    private const byte FirstBagSlot = 12;
    private const byte SecondBagSlot = 13;
    private const string Login = "owner";

    private readonly BasicModel.ItemDefinition _definition = new() { Name = "Token", Group = 14, Number = 500, Width = 1, Height = 1, Durability = 10 };

    private string _file = null!;

    /// <summary>Uses an own state file.</summary>
    [SetUp]
    public void SetUp()
    {
        GiftItemRegistry.ResetForTests();
        this._file = Path.Combine(Path.GetTempPath(), $"hnmo-item-costs-test-{Guid.NewGuid():N}.json");
    }

    /// <summary>Deletes the state file.</summary>
    [TearDown]
    public void TearDown()
    {
        GiftItemRegistry.ResetForTests();
        File.Delete(this._file);
    }

    /// <summary>A reset takes its pieces from a stack in the bag; the worn item and the rest of the stack stay.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AResetTakesOnlyItsPiecesFromTheBagAsync()
    {
        var player = await this.CreatePlayerAsync().ConfigureAwait(false);
        this.EnableReset(player, 2);
        var worn = await this.AddAsync(player, WornSlot, 1).ConfigureAwait(false);
        var stack = await this.AddAsync(player, FirstBagSlot, 5).ConfigureAwait(false);

        await new ResetCharacterAction(player).ResetCharacterAsync().ConfigureAwait(false);

        Assert.That((int)player.Attributes![Stats.Resets], Is.EqualTo(1));
        Assert.That(player.Inventory!.GetItem(WornSlot), Is.SameAs(worn));
        Assert.That(player.Inventory.GetItem(FirstBagSlot), Is.SameAs(stack));
        Assert.That(stack.Durability, Is.EqualTo(3));
    }

    /// <summary>A locked item doesn't pay for a reset; after the lock is gone, it does.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ALockedItemDoesNotPayForAResetAsync()
    {
        var player = await this.CreatePlayerAsync().ConfigureAwait(false);
        this.EnableReset(player, 1);
        var item = await this.AddAsync(player, FirstBagSlot, 1).ConfigureAwait(false);
        Lock(player, item);

        await new ResetCharacterAction(player).ResetCharacterAsync().ConfigureAwait(false);
        Assert.That((int)player.Attributes![Stats.Resets], Is.EqualTo(0));
        Assert.That(player.Inventory!.Items, Does.Contain(item));

        AccountSafetyPlugIn.Get(player.GameContext)!.GetEngine().RemoveLock(Login, item.GetId());
        await new ResetCharacterAction(player).ResetCharacterAsync().ConfigureAwait(false);
        Assert.That((int)player.Attributes[Stats.Resets], Is.EqualTo(1));
        Assert.That(player.Inventory.Items, Does.Not.Contain(item));
    }

    /// <summary>A stat reset takes one piece of the first item in the bag which is neither worn nor locked.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AStatResetTakesOneFreePieceAsync()
    {
        var player = await this.CreatePlayerAsync().ConfigureAwait(false);
        player.GameContext.FeaturePlugIns.AddPlugIn(new StatResetFeaturePlugIn(), true);
        player.GameContext.FeaturePlugIns.GetPlugIn<StatResetFeaturePlugIn>()!.Configuration = new StatResetConfiguration { RequiredLevel = 1, RequiredMoney = 0, RequiredResetItem = this._definition, MoveHome = false, LogOut = false };
        var worn = await this.AddAsync(player, WornSlot, 1).ConfigureAwait(false);
        var locked = await this.AddAsync(player, FirstBagSlot, 4).ConfigureAwait(false);
        Lock(player, locked);
        player.Attributes![Stats.BaseStrength] = 100;

        await new ResetStatsAction(player).ResetStatsAsync().ConfigureAwait(false);
        Assert.That((int)player.Attributes[Stats.BaseStrength], Is.EqualTo(100), "nothing can pay for it");

        var stack = await this.AddAsync(player, SecondBagSlot, 3).ConfigureAwait(false);
        await new ResetStatsAction(player).ResetStatsAsync().ConfigureAwait(false);

        Assert.That((int)player.Attributes[Stats.BaseStrength], Is.EqualTo(28));
        Assert.That(player.Inventory!.Items, Is.EquivalentTo(new[] { worn, locked, stack }));
        Assert.That((locked.Durability, stack.Durability), Is.EqualTo((4d, 2d)));
    }

    /// <summary>The reset options count and take the pieces of stacks, without the locked ones.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TheResetOptionsCountPiecesAsync()
    {
        var player = await this.CreatePlayerAsync().ConfigureAwait(false);
        player.SelectedCharacter!.Id = Guid.NewGuid();
        var plugIn = new ResetOptionsPlugIn
        {
            Configuration = new ResetOptionsConfiguration
            {
                FileName = string.Empty,
                MoveHome = false,
                LogOut = false,
                Tiers = [new ResetTier { FromResets = 0, ToResets = -1, RequiredLevel = 400, LevelAfterReset = 1, Zen = 0, Points = 100, Items = [new ResetItemCost { Group = 14, Number = 500, Count = 3 }] }],
            },
        };
        var locked = await this.AddAsync(player, FirstBagSlot, 5).ConfigureAwait(false);
        Lock(player, locked);
        Assert.That(await plugIn.ResetAsync(player).ConfigureAwait(false), Is.False);

        var stack = await this.AddAsync(player, SecondBagSlot, 4).ConfigureAwait(false);
        Assert.That(await plugIn.ResetAsync(player).ConfigureAwait(false), Is.True);
        Assert.That((locked.Durability, stack.Durability), Is.EqualTo((5d, 1d)));
        Assert.That(player.Inventory!.Items, Is.EquivalentTo(new[] { locked, stack }));
    }

    /// <summary>Two costs for the same item don't count the same pieces twice.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TwoCostsNeedTheirOwnPiecesAsync()
    {
        var player = await this.CreatePlayerAsync().ConfigureAwait(false);
        var stack = await this.AddAsync(player, FirstBagSlot, 3).ConfigureAwait(false);
        var cost = new ResetItemCost { Group = 14, Number = 500, Count = 2 };

        Assert.That(ResetApplier.PickItems([stack], new ResetPlan { Items = [cost, cost] }), Is.Null);
        stack.Durability = 4;
        Assert.That(ResetApplier.PickItems([stack], new ResetPlan { Items = [cost, cost] })!.Sum(p => p.Pieces), Is.EqualTo(4));
    }

    /// <summary>Free items pay before bound ones.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task FreeItemsPayBeforeBoundOnesAsync()
    {
        var player = await this.CreatePlayerAsync().ConfigureAwait(false);
        var bound = await this.AddAsync(player, FirstBagSlot, 1).ConfigureAwait(false);
        Bind(bound);
        var free = await this.AddAsync(player, SecondBagSlot, 1).ConfigureAwait(false);

        Assert.That(ItemCosts.PickFromBag(player, _ => true, 1)!.Single().Item, Is.SameAs(free));
        Assert.That(ItemCosts.PickFromBag(player, _ => true, 2)!.Select(p => p.Item), Is.EqualTo(new[] { free, bound }));
    }

    /// <summary>A registration at an NPC takes one piece from the bag, neither the worn nor the locked item.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ARegistrationTakesOneFreePieceAsync()
    {
        var player = await this.CreatePlayerAsync(
            new PlugInConfiguration { TypeId = typeof(GoldenArcherRegistrationStrategy).GUID, IsActive = true },
            new PlugInConfiguration { TypeId = typeof(ItemRegistrationFeaturePlugIn).GUID, IsActive = true }).ConfigureAwait(false);
        var configuration = new ItemRegistrationConfiguration
        {
            Rules = new List<NpcItemRegistrationRule> { new() { NpcNumber = 236, AcceptedItemGroup = 14, AcceptedItemNumber = 500, RequiredItemsCount = 5 } },
        };
        if (player.GameContext.FeaturePlugIns.GetPlugIn<ItemRegistrationFeaturePlugIn>() is { } feature)
        {
            feature.Configuration = configuration;
        }
        else
        {
            player.GameContext.FeaturePlugIns.AddPlugIn(new ItemRegistrationFeaturePlugIn { Configuration = configuration }, true);
        }

        player.GameContext.PlugInManager.RegisterPlugIn<IItemRegistrationStrategy, GoldenArcherRegistrationStrategy>();
        player.OpenedNpc = new Mock<NonPlayerCharacter>(new BasicModel.MonsterSpawnArea(), new BasicModel.MonsterDefinition { Number = 236 }, player.CurrentMap!).Object;
        var worn = await this.AddAsync(player, WornSlot, 1).ConfigureAwait(false);
        var locked = await this.AddAsync(player, FirstBagSlot, 1).ConfigureAwait(false);
        Lock(player, locked);

        await new ItemRegistrationAction().RegisterAsync(player).ConfigureAwait(false);
        Assert.That(player.Inventory!.Items, Is.EquivalentTo(new[] { worn, locked }));

        var stack = await this.AddAsync(player, SecondBagSlot, 3).ConfigureAwait(false);
        await new ItemRegistrationAction().RegisterAsync(player).ConfigureAwait(false);

        Assert.That(player.Inventory.Items, Is.EquivalentTo(new[] { worn, locked, stack }));
        Assert.That(stack.Durability, Is.EqualTo(2));
        Assert.That(player.SelectedCharacter!.Attributes.First(a => a.Definition?.Id == Stats.RegisteredRenas.Id).Value, Is.EqualTo(1));
    }

    /// <summary>The buyer in the market sees how many pieces a stack has; a single piece keeps its plain name.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AListedStackShowsItsPiecesAsync()
    {
        var player = await this.CreatePlayerAsync().ConfigureAwait(false);
        var stack = await this.AddAsync(player, FirstBagSlot, 7).ConfigureAwait(false);
        var single = await this.AddAsync(player, SecondBagSlot, 1).ConfigureAwait(false);

        Assert.That(MarketPlugIn.SnapshotFromItem(stack).NameEn, Is.EqualTo("Token x7"));
        Assert.That(MarketPlugIn.SnapshotFromItem(stack).NameVi, Is.EqualTo("Token x7"));
        Assert.That(MarketPlugIn.SnapshotFromItem(single).NameEn, Is.EqualTo("Token"));
    }

    /// <summary>The event exchanges take no locked tokens; without other ones, the player is told why.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AnEventExchangeTakesNoLockedTokensAsync()
    {
        var player = await this.CreatePlayerAsync().ConfigureAwait(false);
        var locked = await this.AddAsync(player, FirstBagSlot, 5).ConfigureAwait(false);
        Lock(player, locked);
        var messages = Mock.Get(player.ViewPlugIns.GetPlugIn<IShowMessagePlugIn>()!);
        messages.Invocations.Clear();

        Assert.That(S6EventsEngine.CountUsableStackedItems(player, 14, 500), Is.Zero);
        Assert.That(await S6EventsEngine.TryConsumeStackedItemsAsync(player, 14, 500, 2).ConfigureAwait(false), Is.False);
        messages.Verify(p => p.ShowMessageAsync(It.Is<string>(text => text.Contains("Token")), It.IsAny<MessageType>()), Times.Once);

        var free = await this.AddAsync(player, SecondBagSlot, 6).ConfigureAwait(false);
        Assert.That(await S6EventsEngine.TryConsumeStackedItemsAsync(player, 14, 500, 2).ConfigureAwait(false), Is.True);
        Assert.That((locked.Durability, free.Durability), Is.EqualTo((5d, 4d)));
    }

    /// <summary>A quest takes its pieces of the stacks. The rest stays and the player's client gets the new count.</summary>
    /// <param name="first">The pieces of the first stack.</param>
    /// <param name="second">The pieces of the second stack; 0 for none.</param>
    /// <param name="isCompleted">Whether the pieces are enough for the quest, which needs 3.</param>
    /// <param name="firstLeft">The pieces which are left of the first stack.</param>
    /// <param name="secondLeft">The pieces which are left of the second stack.</param>
    /// <returns>The task.</returns>
    [TestCase(5, 0, true, 2, 0, TestName = "Quest: more than needed")]
    [TestCase(3, 0, true, 0, 0, TestName = "Quest: exactly enough")]
    [TestCase(2, 4, true, 0, 3, TestName = "Quest: several stacks")]
    [TestCase(1, 1, false, 1, 1, TestName = "Quest: too few")]
    public async Task AQuestTakesItsPiecesOfTheStacksAsync(int first, int second, bool isCompleted, int firstLeft, int secondLeft)
    {
        var player = await this.CreatePlayerAsync().ConfigureAwait(false);
        var state = this.StartQuest(player, 3);
        var stacks = new List<(Item Item, int Before, int Left)> { (await this.AddAsync(player, FirstBagSlot, first).ConfigureAwait(false), first, firstLeft) };
        if (second > 0)
        {
            stacks.Add((await this.AddAsync(player, SecondBagSlot, second).ConfigureAwait(false), second, secondLeft));
        }

        await new QuestCompletionAction().CompleteQuestAsync(player, 18, 1).ConfigureAwait(false);

        Assert.That(state.ActiveQuest is null, Is.EqualTo(isCompleted));
        foreach (var (item, before, left) in stacks)
        {
            Assert.That(player.Inventory!.Items.Contains(item), Is.EqualTo(left > 0));
            Assert.That(left > 0 ? item.Durability : 0, Is.EqualTo(left));
            Mock.Get(player.ViewPlugIns.GetPlugIn<IItemDurabilityChangedPlugIn>()!)
                .Verify(p => p.ItemDurabilityChangedAsync(item, false), Times.Exactly(left > 0 && left < before ? 1 : 0));
        }
    }

    /// <summary>Two requirements of a quest don't share the same pieces.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TwoRequirementsOfAQuestNeedTheirOwnPiecesAsync()
    {
        var player = await this.CreatePlayerAsync().ConfigureAwait(false);
        var state = this.StartQuest(player, 2, 2);
        var stack = await this.AddAsync(player, FirstBagSlot, 3).ConfigureAwait(false);

        await new QuestCompletionAction().CompleteQuestAsync(player, 18, 1).ConfigureAwait(false);
        Assert.That(state.ActiveQuest, Is.Not.Null);
        Assert.That(stack.Durability, Is.EqualTo(3));

        stack.Durability = 5;
        await new QuestCompletionAction().CompleteQuestAsync(player, 18, 1).ConfigureAwait(false);
        Assert.That(state.ActiveQuest, Is.Null);
        Assert.That(stack.Durability, Is.EqualTo(1));
    }

    /// <summary>A quest doesn't take a locked item, and the player is told why it isn't completed.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ALockedItemIsNotHandedInAndThePlayerIsToldAsync()
    {
        var player = await this.CreatePlayerAsync().ConfigureAwait(false);
        var state = this.StartQuest(player, 1);
        var item = await this.AddAsync(player, FirstBagSlot, 1).ConfigureAwait(false);
        Lock(player, item);
        var messages = Mock.Get(player.ViewPlugIns.GetPlugIn<IShowMessagePlugIn>()!);
        messages.Invocations.Clear();

        await new QuestCompletionAction().CompleteQuestAsync(player, 18, 1).ConfigureAwait(false);

        Assert.That(state.ActiveQuest, Is.Not.Null);
        Assert.That(player.Inventory!.Items, Does.Contain(item));
        messages.Verify(p => p.ShowMessageAsync(It.Is<string>(text => text.Contains("Token")), It.IsAny<MessageType>()), Times.Once);

        AccountSafetyPlugIn.Get(player.GameContext)!.GetEngine().RemoveLock(Login, item.GetId());
        await new QuestCompletionAction().CompleteQuestAsync(player, 18, 1).ConfigureAwait(false);
        Assert.That(state.ActiveQuest, Is.Null);
        Assert.That(player.Inventory.Items, Is.Empty);
    }

    /// <summary>A time-limited item is no cost: neither counted nor taken by a quest, a reset or an event exchange.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ATimeLimitedItemIsNoCostAsync()
    {
        var player = await this.CreatePlayerAsync().ConfigureAwait(false);
        var timed = await this.AddAsync(player, FirstBagSlot, 1).ConfigureAwait(false);
        timed.ExpiresAtUtc = DateTime.UtcNow.AddDays(7);

        Assert.That(ItemCosts.Count(player.Inventory!.Items, _ => true, null), Is.Zero);
        Assert.That(ItemCosts.PickFromBag(player, _ => true, 1), Is.Null);
        Assert.That(S6EventsEngine.CountUsableStackedItems(player, 14, 500), Is.Zero);
        Assert.That(await S6EventsEngine.TryConsumeStackedItemsAsync(player, 14, 500, 1).ConfigureAwait(false), Is.False);

        var permanent = await this.AddAsync(player, SecondBagSlot, 3).ConfigureAwait(false);
        Assert.That(ItemCosts.PickFromBag(player, _ => true, 2)!.Single().Item, Is.SameAs(permanent));
        Assert.That(await S6EventsEngine.TryConsumeStackedItemsAsync(player, 14, 500, 2).ConfigureAwait(false), Is.True);
        Assert.That(player.Inventory.Items, Is.EquivalentTo(new[] { timed, permanent }));
        Assert.That((timed.Durability, permanent.Durability), Is.EqualTo((1d, 1d)));
    }

    /// <summary>Clearing the inventory keeps locked, bound and time-limited items; when nothing else is there, it costs nothing.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ClearingTheInventoryKeepsProtectedItemsAsync()
    {
        var player = await this.CreatePlayerAsync().ConfigureAwait(false);
        player.SelectedCharacter!.CharacterStatus = CharacterStatus.Normal;
        player.Money = 1_000;
        var locked = await this.AddAsync(player, FirstBagSlot, 1).ConfigureAwait(false);
        Lock(player, locked);
        var bound = await this.AddAsync(player, SecondBagSlot, 1).ConfigureAwait(false);
        Bind(bound);
        var timed = await this.AddAsync(player, SecondBagSlot + 2, 1).ConfigureAwait(false);
        timed.ExpiresAtUtc = DateTime.UtcNow.AddDays(7);
        var plugIn = new ClearInventoryChatCommandPlugIn
        {
            Configuration = new ClearInventoryChatCommandPlugIn.ClearInventoryConfiguration { RequireConfirmation = false, MoneyCost = 100 },
        };

        await plugIn.HandleCommandAsync(player, "/clearinv").ConfigureAwait(false);
        Assert.That(player.Inventory!.Items, Is.EquivalentTo(new[] { locked, bound, timed }));
        Assert.That(player.Money, Is.EqualTo(1_000));

        await this.AddAsync(player, SecondBagSlot + 1, 1).ConfigureAwait(false);
        await plugIn.HandleCommandAsync(player, "/clearinv").ConfigureAwait(false);
        Assert.That(player.Inventory.Items, Is.EquivalentTo(new[] { locked, bound, timed }));
        Assert.That(player.Money, Is.EqualTo(900));
    }

    private static void Lock(Player player, Item item) =>
        AccountSafetyPlugIn.Get(player.GameContext)!.GetEngine().Lock(Login, item.GetId(), "Token", player.Name, DateTime.UtcNow);

    private static void Bind(Item item) =>
        GiftItemRegistry.Register(new GiftItemTag(item.EnsureSerial(), IsGift: true, IsBound: true, GiftId: Guid.NewGuid(), Source: "GiftBox", GrantedBy: "host", Reason: "test", CreatedAtUtc: DateTimeOffset.UtcNow));

    private BasicModel.CharacterQuestState StartQuest(Player player, params int[] requiredPieces)
    {
        var npc = new BasicModel.MonsterDefinition { Number = 257 };
        var quest = new BasicModel.QuestDefinition { Group = 18, Number = 1, QuestGiver = npc };
        foreach (var pieces in requiredPieces)
        {
            quest.RequiredItems.Add(new BasicModel.QuestItemRequirement { Item = this._definition, MinimumNumber = pieces });
        }

        quest.Rewards.Add(new BasicModel.QuestReward { RewardType = QuestRewardType.LevelUpPoints, Value = 1 });
        npc.Quests.Add(quest);
        var state = new BasicModel.CharacterQuestState { Group = 18, ActiveQuest = quest };
        Mock.Get(player.SelectedCharacter!).Setup(c => c.QuestStates).Returns(new List<CharacterQuestState> { state });
        player.OpenedNpc = new NonPlayerCharacter(new BasicModel.MonsterSpawnArea(), npc, player.CurrentMap!);
        return state;
    }

    private void EnableReset(Player player, int requiredItems)
    {
        var configuration = new ResetConfiguration
        {
            RequiredLevel = 400,
            LevelAfterReset = 1,
            RequiredMoney = 0,
            RequiredResetItem = this._definition,
            ItemCostTiers = [new() { MinimumResetCount = 1, RequiredItemAmount = requiredItems }],
            MoveHome = false,
            LogOut = false,
            ResetStats = false,
        };
        player.GameContext.FeaturePlugIns.AddPlugIn(new ResetFeaturePlugIn(), true);
        player.GameContext.FeaturePlugIns.GetPlugIn<ResetFeaturePlugIn>()!.Configuration = configuration;
    }

    private async ValueTask<Item> AddAsync(Player player, byte slot, int pieces)
    {
        var item = player.PersistenceContext.CreateNew<Item>();
        item.Definition = this._definition;
        item.Durability = pieces;
        Assert.That(await player.Inventory!.AddItemAsync(slot, item).ConfigureAwait(false), Is.True);
        return item;
    }

    private async ValueTask<Player> CreatePlayerAsync(params PlugInConfiguration[] plugInConfigurations)
    {
        var safety = new PlugInConfiguration
        {
            TypeId = typeof(AccountSafetyPlugIn).GUID,
            IsActive = true,
            CustomConfiguration = JsonSerializer.Serialize(new AccountSafetyConfiguration { FileName = this._file }),
        };

        // The reset options would take over the reset with their own tiers.
        var resetOptions = new PlugInConfiguration { TypeId = typeof(ResetOptionsPlugIn).GUID, IsActive = false };
        var context = GameContextTestHelper.CreateGameContext([safety, resetOptions, .. plugInConfigurations], maximumLevel: 400);

        // The whole map is a safezone, which a stat reset needs.
        Array.Fill(context.Configuration.Maps.First().TerrainData!, (byte)1);
        var player = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
        player.Account = new BasicModel.Account { LoginName = Login, VaultPassword = string.Empty };
        player.Attributes![Stats.Level] = 400;
        Assert.That(player.PlayerState.CurrentState, Is.EqualTo(PlayerState.EnteredWorld));
        return player;
    }
}
