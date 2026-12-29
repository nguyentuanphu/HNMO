// <copyright file="Batch17RefineAndS63Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.Reflection;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlayerActions.Craftings;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.Tests.CashShop;
using HNMO.GameLogic.Views.NPC;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Verifies all 37 newly added weak items (&lt;+4) are excluded from lower refine stones and accepted at +4.</summary>
[TestFixture]
internal sealed class Batch17RefineAndS63Tests : CashShopTestBase
{
    /// <summary>Confirms the complete weak-item set contains exactly 84 items.</summary>
    [Test]
    public void WeakItemListContainsAll84Items()
    {
        var field = typeof(RefineStoneCrafting).GetField("WeakItemsBelowPlusFour", BindingFlags.NonPublic | BindingFlags.Static);
        Assert.That(field, Is.Not.Null);
        var set = field!.GetValue(null) as HashSet<(byte Group, short Number)>;
        Assert.That(set, Is.Not.Null.And.Count.EqualTo(84));
    }

    /// <summary>Verifies each of the 37 newly added weak items is rejected at +0 and +3 and accepted at +4.</summary>
    /// <param name="group">The item group.</param>
    /// <param name="number">The item number.</param>
    /// <returns>The task.</returns>
    [TestCase((byte)7, (short)7)]
    [TestCase((byte)8, (short)7)]
    [TestCase((byte)9, (short)7)]
    [TestCase((byte)10, (short)7)]
    [TestCase((byte)11, (short)7)]
    [TestCase((byte)7, (short)8)]
    [TestCase((byte)8, (short)8)]
    [TestCase((byte)9, (short)8)]
    [TestCase((byte)10, (short)8)]
    [TestCase((byte)11, (short)8)]
    [TestCase((byte)7, (short)12)]
    [TestCase((byte)8, (short)12)]
    [TestCase((byte)9, (short)12)]
    [TestCase((byte)10, (short)12)]
    [TestCase((byte)11, (short)12)]
    [TestCase((byte)0, (short)2)]
    [TestCase((byte)0, (short)4)]
    [TestCase((byte)1, (short)2)]
    [TestCase((byte)2, (short)2)]
    [TestCase((byte)3, (short)1)]
    [TestCase((byte)3, (short)2)]
    [TestCase((byte)3, (short)3)]
    [TestCase((byte)3, (short)5)]
    [TestCase((byte)4, (short)1)]
    [TestCase((byte)4, (short)2)]
    [TestCase((byte)4, (short)3)]
    [TestCase((byte)4, (short)9)]
    [TestCase((byte)4, (short)10)]
    [TestCase((byte)4, (short)11)]
    [TestCase((byte)5, (short)1)]
    [TestCase((byte)5, (short)2)]
    [TestCase((byte)6, (short)3)]
    [TestCase((byte)6, (short)4)]
    [TestCase((byte)6, (short)6)]
    [TestCase((byte)6, (short)7)]
    [TestCase((byte)6, (short)9)]
    [TestCase((byte)6, (short)10)]
    public async Task NewlyAddedWeakItemIsRejectedBelowPlusFourAndAcceptedAtPlusFourAsync(byte group, short number)
    {
        _ = this.Thing(14, 43);
        _ = this.Thing(14, 44);

        var slotType = new Model.ItemSlotType();
        slotType.ItemSlots.Add(group <= 5 ? 0 : 3);

        var def = this.Thing(group, number);
        def.DropLevel = 30;
        def.ItemSlot = slotType;
        if (group <= 5)
        {
            def.BasePowerUpAttributes.Add(new Model.ItemBasePowerUpDefinition
            {
                Id = Guid.NewGuid(),
                TargetAttribute = Stats.MinimumPhysBaseDmgByWeapon,
                BaseValue = 10,
            });
        }

        var settings = new Model.SimpleCraftingSettings { Id = Guid.NewGuid(), SuccessPercent = 100, MaximumSuccessPercent = 100 };
        settings.RequiredItems.Add(new Model.ItemCraftingRequiredItem
        {
            Id = Guid.NewGuid(),
            Reference = RefineStoneCrafting.LowerRefineStoneReference,
            MinimumAmount = 1,
            MaximumAmount = 10,
            MaximumItemLevel = 15,
        });

        var handler = new RefineStoneCrafting(settings);
        await this.TalkAsync(NpcWindow.ChaosMachine).ConfigureAwait(false);

        var item = await this.AddAsync(20, def, 1).ConfigureAwait(false);
        item.Level = 0;
        await new MoveItemAction().MoveItemAsync(this.Player, 20, Storages.Inventory, 0, Storages.ChaosMachine).ConfigureAwait(false);
        Assert.That(handler.TryGetRequiredItems(this.Player, out _, out _), Is.EqualTo(CraftingResult.LackingMixItems), $"Expected ({group},{number}) +0 rejected");

        item.Level = 3;
        Assert.That(handler.TryGetRequiredItems(this.Player, out _, out _), Is.EqualTo(CraftingResult.LackingMixItems), $"Expected ({group},{number}) +3 rejected");

        item.Level = 4;
        Assert.That(handler.TryGetRequiredItems(this.Player, out _, out _), Is.Null, $"Expected ({group},{number}) +4 accepted");
    }
}
