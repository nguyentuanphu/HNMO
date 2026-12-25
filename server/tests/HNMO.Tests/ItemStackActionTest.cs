// <copyright file="ItemStackActionTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.DataModel;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions.Items;

/// <summary>
/// Tests for <see cref="ItemStackAction"/>.
/// </summary>
[TestFixture]
public class ItemStackActionTest
{
    /// <summary>
    /// A bundle of ten takes ten pieces, of stacks and of single jewels, and leaves the rest.
    /// </summary>
    /// <param name="stacks">The jewel items in the bag.</param>
    /// <param name="left">What is left of them.</param>
    /// <param name="isMade">Whether the bundle is made.</param>
    [TestCase(new[] { 25 }, new[] { 15 }, true)]
    [TestCase(new[] { 10 }, new[] { 0 }, true)]
    [TestCase(new[] { 4, 4, 4 }, new[] { 0, 0, 2 }, true)]
    [TestCase(new[] { 5, 4 }, new[] { 5, 4 }, false)]
    public async ValueTask BundleTakesTenPiecesAsync(int[] stacks, int[] left, bool isMade)
    {
        var (player, single, bundle) = await CreatePlayerAtLahapAsync().ConfigureAwait(false);
        var jewels = await AddJewelsAsync(player, single, stacks).ConfigureAwait(false);

        await new ItemStackAction().StackItemsAsync(player, 0, 10).ConfigureAwait(false);

        Assert.That(jewels.Select(j => player.Inventory!.Items.Contains(j) ? (int)j.Durability : 0), Is.EqualTo(left));
        Assert.That(player.Inventory!.Items.Count(i => i.Definition == bundle), Is.EqualTo(isMade ? 1 : 0));
        Assert.That(player.Money, isMade ? Is.LessThan(5_000_000) : Is.EqualTo(5_000_000));
    }

    /// <summary>
    /// In a full bag, a stack which is only reduced makes no room for the bundle: nothing is taken.
    /// </summary>
    [Test]
    public async ValueTask BundleNeedsAPlaceNextToTheRestAsync()
    {
        var (player, single, bundle) = await CreatePlayerAtLahapAsync().ConfigureAwait(false);
        var jewel = (await AddJewelsAsync(player, single, 25).ConfigureAwait(false)).Single();
        var filler = new HNMO.Persistence.BasicModel.ItemDefinition { Group = 14, Number = 0, Width = 1, Height = 1, Durability = 1 };
        while (player.Inventory!.FreeSlots.Any())
        {
            var item = player.PersistenceContext.CreateNew<HNMO.DataModel.Entities.Item>();
            item.Definition = filler;
            item.Durability = 1;
            Assert.That(await player.Inventory.AddItemAsync(item).ConfigureAwait(false), Is.True);
        }

        await new ItemStackAction().StackItemsAsync(player, 0, 10).ConfigureAwait(false);

        Assert.That(jewel.Durability, Is.EqualTo(25));
        Assert.That(player.Money, Is.EqualTo(5_000_000));
        Assert.That(player.Inventory.Items.Any(i => i.Definition == bundle), Is.False);
    }

    /// <summary>
    /// The limit per character counts the pieces of a stack.
    /// </summary>
    [Test]
    public async ValueTask StorageLimitCountsPiecesAsync()
    {
        var (player, single, _) = await CreatePlayerAtLahapAsync().ConfigureAwait(false);
        single.StorageLimitPerCharacter = 5;
        var jewel = (await AddJewelsAsync(player, single, 4).ConfigureAwait(false)).Single();
        Assert.That(PickupItemAction.IsLimitReached(player, single), Is.False);

        jewel.Durability = 5;
        Assert.That(PickupItemAction.IsLimitReached(player, single), Is.True);
    }

    /// <summary>
    /// Verifies that unstacking jewels with insufficient inventory space does not charge the dismantle fee.
    /// </summary>
    [Test]
    public async ValueTask UnstackWithoutFreeSlotsDoesNotChargeMoneyAsync()
    {
        var context = GameContextTestHelper.CreateGameContext([]);
        var player = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
        var singleBless = new HNMO.Persistence.BasicModel.ItemDefinition { Group = 14, Number = 13, Width = 1, Height = 1, Durability = 1 };
        var mixedBless = new HNMO.Persistence.BasicModel.ItemDefinition { Group = 12, Number = 30, Width = 1, Height = 1, Durability = 1 };
        var fillerDef = new HNMO.Persistence.BasicModel.ItemDefinition { Group = 14, Number = 0, Width = 1, Height = 1, Durability = 1 };

        context.Configuration.Items.Add(singleBless);
        context.Configuration.Items.Add(mixedBless);
        context.Configuration.Items.Add(fillerDef);
        context.Configuration.JewelMixes.Add(new HNMO.Persistence.BasicModel.JewelMix
        {
            Number = 0,
            SingleJewel = singleBless,
            MixedJewel = mixedBless,
        });

        var lahapDef = new HNMO.Persistence.BasicModel.MonsterDefinition
        {
            Number = 256,
            Designation = "Lahap",
            NpcWindow = NpcWindow.Lahap,
        };
        var spawnArea = new HNMO.Persistence.BasicModel.MonsterSpawnArea { X1 = 10, X2 = 10, Y1 = 10, Y2 = 10 };
        player.OpenedNpc = new NonPlayerCharacter(spawnArea, lahapDef, player.CurrentMap!);

        var stacked = player.PersistenceContext.CreateNew<HNMO.DataModel.Entities.Item>();
        stacked.Definition = mixedBless;
        stacked.Level = 0; // 10 jewels
        stacked.Durability = 1;
        await player.Inventory!.AddItemAsync(InventoryConstants.EquippableSlotsCount, stacked).ConfigureAwait(false);

        // Leave fewer than 10 free slots in the base 64-slot inventory (slots 12..75).
        for (byte slot = (byte)(InventoryConstants.EquippableSlotsCount + 1); slot < InventoryConstants.EquippableSlotsCount + 56; slot++)
        {
            var filler = player.PersistenceContext.CreateNew<HNMO.DataModel.Entities.Item>();
            filler.Definition = fillerDef;
            filler.Durability = 1;
            await player.Inventory.AddItemAsync(slot, filler).ConfigureAwait(false);
        }

        player.TryAddMoney(2_000_000);
        await new ItemStackAction().UnstackItemsAsync(player, 0, InventoryConstants.EquippableSlotsCount).ConfigureAwait(false);

        Assert.That(player.Money, Is.EqualTo(2_000_000), "Unstacking without enough free slots must not deduct the dismantle fee.");
        Assert.That(player.Inventory.GetItem(InventoryConstants.EquippableSlotsCount), Is.SameAs(stacked));
    }

    private static async ValueTask<(Player Player, HNMO.Persistence.BasicModel.ItemDefinition Single, HNMO.Persistence.BasicModel.ItemDefinition Bundle)> CreatePlayerAtLahapAsync()
    {
        var context = GameContextTestHelper.CreateGameContext([]);
        var player = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
        var single = new HNMO.Persistence.BasicModel.ItemDefinition { Group = 14, Number = 13, Width = 1, Height = 1, Durability = 50 };
        var bundle = new HNMO.Persistence.BasicModel.ItemDefinition { Group = 12, Number = 30, Width = 1, Height = 1, Durability = 1 };
        context.Configuration.Items.Add(single);
        context.Configuration.Items.Add(bundle);
        context.Configuration.JewelMixes.Add(new HNMO.Persistence.BasicModel.JewelMix { Number = 0, SingleJewel = single, MixedJewel = bundle });
        var lahap = new HNMO.Persistence.BasicModel.MonsterDefinition { Number = 256, Designation = "Lahap", NpcWindow = NpcWindow.Lahap };
        player.OpenedNpc = new NonPlayerCharacter(new HNMO.Persistence.BasicModel.MonsterSpawnArea { X1 = 10, X2 = 10, Y1 = 10, Y2 = 10 }, lahap, player.CurrentMap!);
        player.Money = 5_000_000;
        return (player, single, bundle);
    }

    private static async ValueTask<List<HNMO.DataModel.Entities.Item>> AddJewelsAsync(Player player, HNMO.Persistence.BasicModel.ItemDefinition definition, params int[] stacks)
    {
        var jewels = new List<HNMO.DataModel.Entities.Item>();
        foreach (var pieces in stacks)
        {
            var jewel = player.PersistenceContext.CreateNew<HNMO.DataModel.Entities.Item>();
            jewel.Definition = definition;
            jewel.Durability = pieces;
            Assert.That(await player.Inventory!.AddItemAsync(jewel).ConfigureAwait(false), Is.True);
            jewels.Add(jewel);
        }

        return jewels;
    }
}
