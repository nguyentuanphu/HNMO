// <copyright file="ServerCoverageRows78And82Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Reflection;
using HNMO.DataModel;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns.JewelBank;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.Initialization.Updates;
using HNMO.Persistence.Initialization.VersionSeasonSix;

/// <summary>
/// Unit tests covering <see cref="JewelBankPlugIn"/>'s deposit return path (row 82)
/// and <see cref="AddCashShopCharmsUpdatePlugIn"/>'s product assignment (row 78).
/// </summary>
[TestFixture]
[NonParallelizable]
internal sealed class ServerCoverageRows78And82Tests
{
    private static readonly byte BagStart = InventoryConstants.EquippableSlotsCount;

    [SetUp]
    public void SetUp() => GiftItemRegistry.ResetForTests();

    [TearDown]
    public void TearDown() => GiftItemRegistry.ResetForTests();

    [Test]
    public async Task ReturnDepositAsync_RestoresPartialAndWholeBoundJewelsIntoBagAsync()
    {
        var gameContext = GameContextTestHelper.CreateGameContext();
        var player = await PlayerTestHelper.CreatePlayerAsync(gameContext, Guid.NewGuid()).ConfigureAwait(false);
        player.Account = new HNMO.Persistence.BasicModel.Account { Id = Guid.NewGuid(), LoginName = "jb_ret_ok" };
        var blessDef = GetOrCreateJewelDef(player, 14, 13, "Jewel of Bless");

        // Partial stack already in bag
        var partial = player.PersistenceContext.CreateNew<Item>();
        partial.Definition = blessDef;
        partial.Durability = 2;
        await player.Inventory!.AddItemAsync(BagStart, partial).ConfigureAwait(false);

        // Whole item taken out from slot BagStart + 1 with a bound tag
        var wholeItem = player.PersistenceContext.CreateNew<Item>();
        wholeItem.Definition = blessDef;
        wholeItem.Durability = 5;
        var boundTag = new GiftItemTag(Guid.NewGuid(), IsGift: true, IsBound: true, Guid.NewGuid(), "GiftBox", "host", "Test gift", DateTimeOffset.UtcNow);

        var plugin = new JewelBankPlugIn();
        var takenList = BuildTakenList(
            ("bless", partial, BagStart, 3, false, null),
            ("bless", wholeItem, (byte)(BagStart + 1), 5, true, boundTag));

        var method = typeof(JewelBankPlugIn).GetMethod("ReturnDepositAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var allReturned = await ((ValueTask<bool>)method.Invoke(plugin, [player, takenList])!).ConfigureAwait(false);

        Assert.That(allReturned, Is.True);
        Assert.That(partial.Durability, Is.EqualTo(5));
        var restored = player.Inventory.GetItem((byte)(BagStart + 1));
        Assert.That(restored, Is.Not.Null);
        Assert.That(restored!.Durability, Is.EqualTo(5));
        Assert.That(GiftItemRegistry.IsBound(restored.Serial), Is.True);
    }

    [Test]
    public async Task ReturnDepositAsync_FallsBackToBankCommitWhenBagIsFullAsync()
    {
        var gameContext = GameContextTestHelper.CreateGameContext();
        var player = await PlayerTestHelper.CreatePlayerAsync(gameContext, Guid.NewGuid()).ConfigureAwait(false);
        var accountId = Guid.NewGuid();
        player.Account = new HNMO.Persistence.BasicModel.Account { Id = accountId, LoginName = "jb_ret_full" };
        var blessDef = GetOrCreateJewelDef(player, 14, 13, "Jewel of Bless");

        // Fill every bag slot so the whole item has nowhere to go.
        for (byte slot = BagStart; slot < InventoryConstants.FirstStoreItemSlotIndex; slot++)
        {
            if (player.Inventory!.GetItem(slot) is null)
            {
                var filler = player.PersistenceContext.CreateNew<Item>();
                filler.Definition = blessDef;
                filler.Durability = 1;
                await player.Inventory.AddItemAsync(slot, filler).ConfigureAwait(false);
            }
        }

        var plugin = new JewelBankPlugIn();

        var lostStack = player.PersistenceContext.CreateNew<Item>();
        lostStack.Definition = blessDef;
        lostStack.Durability = 4;
        var takenList = BuildTakenList(("bless", lostStack, BagStart, 4, true, null));

        var method = typeof(JewelBankPlugIn).GetMethod("ReturnDepositAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var allReturned = await ((ValueTask<bool>)method.Invoke(plugin, [player, takenList])!).ConfigureAwait(false);

        Assert.That(allReturned, Is.False);
        var balances = await player.PersistenceContext.GetJewelBankBalancesAsync(accountId).ConfigureAwait(false);
        Assert.That(balances.GetValueOrDefault("bless"), Is.EqualTo(4));
    }

    [Test]
    public void AssignCashShopProducts_AssignsKnownClientScriptProduct_AndSkipsCustomScript()
    {
        var method = typeof(AddCashShopCharmsUpdatePlugIn).GetMethod("AssignCashShopProducts", BindingFlags.Static | BindingFlags.NonPublic)!;

        // 1. Custom script stays untouched.
        var customConfig = new HNMO.Persistence.BasicModel.GameConfiguration();
        var item69 = new HNMO.Persistence.BasicModel.ItemDefinition { Group = 13, Number = 69, Name = "Talisman of Resurrection" };
        customConfig.Items.Add(item69);
        var customProd = new HNMO.Persistence.BasicModel.CashShopProduct { ProductSequence = 40, ItemDefinition = null };
        var customPkg = new HNMO.Persistence.BasicModel.CashShopPackage { IsForSale = false };
        customPkg.Products.Add(customProd);
        customConfig.CashShopConfiguration = new HNMO.Persistence.BasicModel.CashShopConfiguration
        {
            ScriptSaleZone = 999,
            ScriptYear = 2099,
            ScriptYearId = 1,
        };
        customConfig.CashShopConfiguration.Packages.Add(customPkg);

        method.Invoke(null, [customConfig]);
        Assert.That(customProd.ItemDefinition, Is.Null);
        Assert.That(customPkg.IsForSale, Is.False);

        // 2. Client script assigns item definition and marks permanent package for sale.
        var clientConfig = new HNMO.Persistence.BasicModel.GameConfiguration();
        clientConfig.Items.Add(item69);
        var prod = new HNMO.Persistence.BasicModel.CashShopProduct { ProductSequence = 40, ItemDefinition = null };
        var pkg = new HNMO.Persistence.BasicModel.CashShopPackage { IsForSale = false };
        pkg.Products.Add(prod);
        clientConfig.CashShopConfiguration = new HNMO.Persistence.BasicModel.CashShopConfiguration
        {
            ScriptSaleZone = 512,
            ScriptYear = 2012,
            ScriptYearId = 84,
        };
        clientConfig.CashShopConfiguration.Packages.Add(pkg);

        method.Invoke(null, [clientConfig]);
        Assert.That(prod.ItemDefinition, Is.SameAs(item69));
        Assert.That(pkg.IsForSale, Is.True);
    }

    private static object BuildTakenList(params (string BankKey, Item Item, byte Slot, int Pieces, bool IsWhole, GiftItemTag? BoundTag)[] entries)
    {
        var takenType = typeof(JewelBankPlugIn).GetNestedType("TakenJewels", BindingFlags.NonPublic)!;
        var listType = typeof(List<>).MakeGenericType(takenType);
        var list = (System.Collections.IList)Activator.CreateInstance(listType)!;
        foreach (var e in entries)
        {
            list.Add(Activator.CreateInstance(takenType, e.BankKey, e.Item, e.Slot, e.Pieces, e.IsWhole, e.BoundTag)!);
        }

        return list;
    }

    private static ItemDefinition GetOrCreateJewelDef(Player player, byte group, short number, string name)
    {
        var def = player.GameContext.Configuration.Items.FirstOrDefault(i => i.Group == group && i.Number == number);
        if (def is not null)
        {
            return def;
        }

        def = player.PersistenceContext.CreateNew<ItemDefinition>();
        def.Group = group;
        def.Number = number;
        def.Name = name;
        def.Width = 1;
        def.Height = 1;
        def.Durability = 10;
        player.GameContext.Configuration.Items.Add(def);
        return def;
    }
}
