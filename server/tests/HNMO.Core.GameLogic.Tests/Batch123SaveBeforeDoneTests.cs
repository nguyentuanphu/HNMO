// <copyright file="Batch123SaveBeforeDoneTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.ItemCrafting;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Tests.Actions;
using HNMO.GameLogic.Tests.Actions.Crafting;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Views.NPC;
using HNMO.Pathfinding;
using Model = HNMO.Persistence.BasicModel;

/// <summary>
/// Verifies Batch 123 save-before-done guarantees for Chaos Goblin crafting.
/// </summary>
[TestFixture]
internal sealed class Batch123SaveBeforeDoneTests : ActionTestBase
{
    private const byte MixRecipeNumber = 3;
    private const int InitialBagZen = 1_000;
    private const int MixPrice = 100;
    private const int HighMaxMoney = 2_000_000_000;

    /// <summary>
    /// When the post-mix save fails, <see cref="ItemCraftAction.MixItemsAsync"/> must not send
    /// crafting success/failure results, must not announce the mix, must not fire <see cref="IItemCraftedPlugIn"/>,
    /// and must show an explicit error message to the player.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ChaosMixWithFailedSaveSuppressesSuccessAndAnnouncementAndShowsErrorAsync()
    {
        var (store, world, player, views, rateTuning, craftedEvents) = await CreateChaosMixScenarioAsync().ConfigureAwait(false);
        await using var playerScope = player.ConfigureAwait(false);

        views.TakeLog();
        store.FailNextSave();

        await new ItemCraftAction().MixItemsAsync(player, MixRecipeNumber, 0).ConfigureAwait(false);

        var log = views.TakeLog();
        Assert.Multiple(() =>
        {
            Assert.That(log.Any(x => x.StartsWith("mix ", StringComparison.Ordinal)), Is.False, $"Client must not receive crafting result when save fails. Log: [{string.Join(" | ", log)}]");
            Assert.That(rateTuning.Created, Is.Empty, "Server-wide crafting announcement must not fire when save fails.");
            Assert.That(craftedEvents, Is.Empty, "IItemCraftedPlugIn must not fire when save fails.");
            Assert.That(log.Any(x => x.Contains("Could not save your crafting result", StringComparison.Ordinal)), Is.True, $"Client must receive an explicit save-failure error message. Log: [{string.Join(" | ", log)}]");
            Assert.That(store.CompletedSaves, Is.EqualTo(0), "Failed save must not commit.");
        });
    }

    /// <summary>
    /// When the post-mix save succeeds, <see cref="ItemCraftAction.MixItemsAsync"/> commits the save
    /// and then emits the crafting result, server-wide announcement, and <see cref="IItemCraftedPlugIn"/>.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ChaosMixWithSuccessfulSaveEmitsResultAndAnnouncementAsync()
    {
        var (store, _, player, views, rateTuning, craftedEvents) = await CreateChaosMixScenarioAsync().ConfigureAwait(false);
        await using var playerScope = player.ConfigureAwait(false);

        views.TakeLog();

        await new ItemCraftAction().MixItemsAsync(player, MixRecipeNumber, 0).ConfigureAwait(false);

        var log = views.TakeLog();
        Assert.Multiple(() =>
        {
            Assert.That(store.CompletedSaves, Is.EqualTo(1), "Successful mix must commit its save before confirming success.");
            Assert.That(log.Any(x => x.StartsWith("mix Success", StringComparison.Ordinal)), Is.True, $"Client should receive mix Success after save. Log: [{string.Join(" | ", log)}]");
            Assert.That(rateTuning.Created, Has.Count.EqualTo(1), "Server-wide announcement should fire after save succeeds.");
            Assert.That(craftedEvents, Is.EqualTo(new[] { CraftingResult.Success }), "IItemCraftedPlugIn should fire after save succeeds.");
        });
    }

    private static async Task<(SharedCopyOnSaveStore Store, PlayerWorld World, Player Player, PlayerViews Views, TestRateTuning RateTuning, List<CraftingResult> CraftedEvents)> CreateChaosMixScenarioAsync()
    {
        var store = new SharedCopyOnSaveStore();
        var rateTuning = new TestRateTuning();
        var craftedEvents = new List<CraftingResult>();
        var world = new PlayerWorld { PersistenceContextProvider = store.Provider, RateTuning = rateTuning };
        world.Configuration.MaximumInventoryMoney = HighMaxMoney;
        world.PlugInManager.RegisterPlugInAtPlugInPoint<IItemCraftedPlugIn>(new RecordingItemCraftedPlugIn(craftedEvents));

        var settings = new Model.SimpleCraftingSettings { Id = Guid.NewGuid(), SuccessPercent = 100, Money = MixPrice };
        var recipe = new Model.ItemCrafting
        {
            Id = Guid.NewGuid(),
            Number = MixRecipeNumber,
            ItemCraftingHandlerClassName = typeof(SimpleItemCraftingHandler).FullName!,
            SimpleCraftingSettings = settings,
        };

        var inputKind = ModelBuilder.Definition();
        (inputKind.Group, inputKind.Number, inputKind.Width, inputKind.Height, inputKind.Name, inputKind.Value) = (12, 15, 1, 1, "Chaos", 0);
        inputKind.QualifiedCharacters.Add(world.Class);
        world.Configuration.Items.Add(inputKind);

        var resultKind = ModelBuilder.Definition();
        (resultKind.Group, resultKind.Number, resultKind.Width, resultKind.Height, resultKind.Name, resultKind.Value) = (14, 13, 1, 1, "Bless", 0);
        resultKind.QualifiedCharacters.Add(world.Class);
        world.Configuration.Items.Add(resultKind);

        var required = new Model.ItemCraftingRequiredItem
        {
            Id = Guid.NewGuid(),
            MinimumAmount = 1,
            MaximumAmount = 1,
            SuccessResult = MixResult.Disappear,
        };
        required.PossibleItems.Add(inputKind);
        settings.RequiredItems.Add(required);
        settings.ResultItems.Add(new Model.ItemCraftingResultItem { Id = Guid.NewGuid(), ItemDefinition = resultKind });

        var character = world.Character();
        character.Id = Guid.NewGuid();
        character.Name = "Batch123Crafter";
        character.Inventory!.Money = InitialBagZen;
        var inputItem = ModelBuilder.Item(inputKind);
        inputItem.Id = Guid.NewGuid();
        inputItem.Durability = 1;
        inputItem.Serial = Guid.NewGuid();
        inputItem.ItemSlot = Bag;
        character.Inventory.Items.Add(inputItem);
        store.SeedCharacter(character);

        var liveCharacter = store.LoadCharacter(character.Id, world.Configuration);
        var (player, views) = await world.EnterAsync(liveCharacter).ConfigureAwait(false);
        store.WatchPlayer(player);

        var machine = new NonPlayerCharacter(
            new Model.MonsterSpawnArea(),
            new Model.MonsterDefinition { Id = Guid.NewGuid(), NpcWindow = NpcWindow.ChaosMachine, Number = 238, Designation = "ChaosGoblin" },
            world.FirstMap)
        {
            Position = new Point(101, 100),
        };
        machine.Definition.ItemCraftings.Add(recipe);
        await new TalkNpcAction().TalkToNpcAsync(player, machine).ConfigureAwait(false);
        await new MoveItemAction().MoveItemAsync(player, Bag, Storages.Inventory, 0, Storages.ChaosMachine).ConfigureAwait(false);

        return (store, world, player, views, rateTuning, craftedEvents);
    }

    [System.Runtime.InteropServices.Guid("B1230001-0000-0000-0000-000000000001")]
    private sealed class RecordingItemCraftedPlugIn(List<CraftingResult> events) : IItemCraftedPlugIn
    {
        public ValueTask ItemCraftedAsync(Player player, CraftingResult result)
        {
            events.Add(result);
            return default;
        }
    }
}
