// <copyright file="InventoryViewTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.Tests.RemoteView;

using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Views.Inventory;
using HNMO.GameLogic.Views.PlayerShop;
using HNMO.GameServer.RemoteView.Inventory;
using HNMO.Network.Packets;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Tests the views of the inventory.</summary>
[TestFixture]
internal class InventoryViewTests : ItemViewTestBase
{
    /// <summary>A packet with one item is as long as the bytes of the item need.</summary>
    /// <param name="version">The version of the client.</param>
    /// <param name="item">The bytes of the item.</param>
    [TestCase("6.3", SmallJewel)]
    [TestCase("106.3", ExtendedJewel)]
    [TestCase("0.97", "CD 00 01 80")]
    public async Task OneItemAsync(string version, string item)
    {
        this.Player.ClientVersion = Version(version);
        var jewel = this.Jewel(20);
        var data = Hex(item);
        Assert.That(await this.ShowOneAsync<IItemAppearPlugIn>(x => x.ItemAppearAsync(jewel)).ConfigureAwait(false), Is.EqualTo((byte[])[0xC3, (byte)(data.Length + 4), 0x22, 20, .. data]));
        Assert.That(await this.ShowOneAsync<INpcItemBoughtPlugIn>(x => x.NpcItemBoughtAsync(jewel)).ConfigureAwait(false), Is.EqualTo((byte[])[0xC1, (byte)(data.Length + 4), 0x32, 20, .. data]));
        Assert.That(await this.ShowOneAsync<IItemUpgradedPlugIn>(x => x.ItemUpgradedAsync(jewel)).ConfigureAwait(false), Is.EqualTo((byte[])[0xC1, (byte)(data.Length + 5), 0xF3, 0x14, 20, .. data]));
        Assert.That(await this.ShowOneAsync<IItemMoveFailedPlugIn>(x => x.ItemMoveFailedAsync(jewel)).ConfigureAwait(false), Is.EqualTo((byte[])[0xC3, (byte)(data.Length + 5), 0x24, 0xFF, 0, .. data]));
        Assert.That(await this.ShowOneAsync<IItemMovedPlugIn>(x => x.ItemMovedAsync(jewel, 30, Storages.Vault)).ConfigureAwait(false), Is.EqualTo((byte[])[0xC3, (byte)(data.Length + 5), 0x24, 2, 30, .. data]));
    }

    /// <summary>If there is no item, there are no bytes for it.</summary>
    [Test]
    public async Task MoveOfNothingAsync()
        => Assert.That(await this.ShowOneAsync<IItemMoveFailedPlugIn>(x => x.ItemMoveFailedAsync(null)).ConfigureAwait(false), Is.EqualTo(Hex("C3 05 24 FF 00")));

    /// <summary>The numbers of the storages are others in the packet.</summary>
    /// <param name="storage">The storage.</param>
    /// <param name="expected">The expected number.</param>
    [TestCase(Storages.Inventory, 0)]
    [TestCase(Storages.Trade, 1)]
    [TestCase(Storages.Vault, 2)]
    [TestCase(Storages.ChaosMachine, 3)]
    [TestCase(Storages.PersonalStore, 4)]
    public void Storage(Storages storage, int expected)
    {
        Assert.That((int)storage.Convert(), Is.EqualTo(expected));
        Assert.That(() => ((Storages)77).Convert(), Throws.TypeOf<ArgumentOutOfRangeException>());
    }

    /// <summary>Why an item stays on the ground.</summary>
    /// <param name="reason">The reason.</param>
    /// <param name="expected">The expected number.</param>
    [TestCase(ItemPickFailReason.Undefined, 0xFF)]
    [TestCase(ItemPickFailReason.General, 0xFF)]
    [TestCase(ItemPickFailReason.ItemStacked, 0xFD)]
    [TestCase(ItemPickFailReason.MaximumInventoryMoneyReached, 0xFE)]
    public async Task PickUpFailedAsync(ItemPickFailReason reason, int expected)
        => Assert.That(await this.ShowOneAsync<IItemPickUpFailedPlugIn>(x => x.ItemPickUpFailedAsync(reason)).ConfigureAwait(false), Is.EqualTo((byte[])[0xC3, 4, 0x22, (byte)expected]));

    /// <summary>The answers without an item.</summary>
    [Test]
    public async Task SmallAnswersAsync()
    {
        var stack = this.Make(21, 14, 0, 2.5);
        Assert.That(await this.ShowOneAsync<IBuyNpcItemFailedPlugIn>(x => x.BuyNpcItemFailedAsync()).ConfigureAwait(false), Is.EqualTo(Hex("C1 04 32 FF")));
        Assert.That(await this.ShowOneAsync<IItemDropResultPlugIn>(x => x.ItemDropResultAsync(20, true)).ConfigureAwait(false), Is.EqualTo(Hex("C1 05 23 01 14")));
        Assert.That(await this.ShowOneAsync<IItemDropResultPlugIn>(x => x.ItemDropResultAsync(20, false)).ConfigureAwait(false), Is.EqualTo(Hex("C1 05 23 00 14")));
        Assert.That(await this.ShowOneAsync<IItemDurabilityChangedPlugIn>(x => x.ItemDurabilityChangedAsync(stack, true)).ConfigureAwait(false), Is.EqualTo(Hex("C1 06 2A 15 03 01")));
        Assert.That(await this.ShowOneAsync<IItemDurabilityChangedPlugIn>(x => x.ItemDurabilityChangedAsync(stack, false)).ConfigureAwait(false), Is.EqualTo(Hex("C1 06 2A 15 03 00")));
        Assert.That(await this.ShowOneAsync<IItemRemovedPlugIn>(x => x.RemoveItemAsync(20)).ConfigureAwait(false), Is.EqualTo(Hex("C1 05 28 14 01")));
    }

    /// <summary>A time-limited item slot sends <c>C1 D2:12</c> with little-endian slot and expiration timestamp.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task PeriodItemInfoAsync()
    {
        var bytes = await this.ShowOneAsync<IPeriodItemInfoPlugIn>(x => x.SendPeriodItemInfoAsync(0x0014, 0x67701234)).ConfigureAwait(false);
        Assert.That(bytes, Is.EqualTo(Hex("C1 0C D2 12 00 00 14 00 34 12 70 67")));
    }

    /// <summary>The results of setting a price have the same numbers in the game and in the packet.</summary>
    [Test]
    public async Task PriceSetAsync([Values] ItemPriceResult result)
    {
        Assert.That(((PlayerShopSetItemPriceResponse.ItemPriceSetResult)result).ToString(), Is.EqualTo(result.ToString()));
        PlayerShopSetItemPriceResponseRef packet = await this.ShowOneAsync<IItemPriceSetResponsePlugIn>(x => x.ItemPriceSetResponseAsync(210, result)).ConfigureAwait(false);
        Assert.That((packet.InventorySlot, (int)packet.Result), Is.EqualTo(((byte)210, (int)result)));
    }

    /// <summary>The seller sees who has bought.</summary>
    [Test]
    public async Task SoldByShopAsync()
    {
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        var other = await this.OtherAsync().ConfigureAwait(false);
        Assert.That(await this.ShowOneAsync<IItemSoldByPlayerShopPlugIn>(x => x.ItemSoldByPlayerShopAsync(204, other)).ConfigureAwait(false), Is.EqualTo(Hex("C1 0F 3F 08 CC 53 65 6C 6C 65 72 00 00 00 00")));
    }

    /// <summary>The money is a part of some answers.</summary>
    [Test]
    public async Task MoneyAsync()
    {
        this.Character.Inventory!.Money = 0x01020304;
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        Assert.That(await this.ShowOneAsync<IItemSoldToNpcPlugIn>(x => x.ItemSoldToNpcAsync(true)).ConfigureAwait(false), Is.EqualTo(Hex("C3 08 33 01 04 03 02 01")));
        Assert.That(await this.ShowOneAsync<IItemSoldToNpcPlugIn>(x => x.ItemSoldToNpcAsync(false)).ConfigureAwait(false), Is.EqualTo(Hex("C3 08 33 00 04 03 02 01")));
        Assert.That(await this.ShowOneAsync<IUpdateMoneyPlugIn>(x => x.UpdateMoneyAsync()).ConfigureAwait(false), Is.EqualTo(Hex("C3 08 22 FE 01 02 03 04")));
    }

    /// <summary>What a buyer gets with the usual client.</summary>
    [Test]
    public async Task BoughtFromPlayerAsync()
    {
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        var other = await this.OtherAsync().ConfigureAwait(false);
        byte[] id = [(byte)(other.Id >> 8), (byte)other.Id];
        var jewel = this.Jewel(20);
        Assert.That(await this.ShowOneAsync<IPlayerShopBuyRequestResultPlugIn>(x => x.ShowResultAsync(other, ItemBuyResult.Success, jewel)).ConfigureAwait(false), Is.EqualTo((byte[])[0xC1, 21, 0x3F, 6, 1, .. id, .. Hex(SmallJewel), 0, 20]));
        Assert.That(await this.ShowOneAsync<IPlayerShopBuyRequestResultPlugIn>(x => x.ShowResultAsync(null, ItemBuyResult.LackOfPriceCurrency, null)).ConfigureAwait(false), Is.EqualTo((byte[])[0xC1, 21, 0x3F, 6, 10, .. new byte[16]]));
    }

    /// <summary>PARITY-QUIRK-01: an extended buyer always gets 15 bytes for the item.</summary>
    [Test]
    public async Task BoughtFromPlayerExtendedAsync()
    {
        await this.EnterAsync(Extended).ConfigureAwait(false);
        var other = await this.OtherAsync().ConfigureAwait(false);
        byte[] id = [(byte)other.Id, (byte)(other.Id >> 8)];
        var jewel = this.Jewel(20);
        Assert.That(await this.ShowOneAsync<IPlayerShopBuyRequestResultPlugIn>(x => x.ShowResultAsync(other, ItemBuyResult.Success, jewel)).ConfigureAwait(false), Is.EqualTo((byte[])[0xC1, 23, 0x3F, 6, .. id, 1, 20, .. Hex(ExtendedJewel), .. new byte[10]]));
        Assert.That(await this.ShowOneAsync<IPlayerShopBuyRequestResultPlugIn>(x => x.ShowResultAsync(null, ItemBuyResult.LackOfPriceCurrency, null)).ConfigureAwait(false), Is.EqualTo((byte[])[0xC1, 23, 0x3F, 6, 0, 0, 10, .. new byte[16]]));
    }

    /// <summary>The results of buying have the same numbers in the game and in both packets, but the small packet has no name for the last one.</summary>
    [Test]
    public void BuyResults()
    {
        var names = Enum.GetValues<ItemBuyResult>().ToDictionary(x => x.ToString(), x => (int)x);
        Assert.That(Enum.GetValues<PlayerShopBuyResultExtended.ResultKind>().ToDictionary(x => x.ToString(), x => (int)x), Is.EquivalentTo(names));
        Assert.That(names.Remove(nameof(ItemBuyResult.LackOfPriceCurrency)), Is.True);
        Assert.That(Enum.GetValues<PlayerShopBuyResult.ResultKind>().ToDictionary(x => x.ToString(), x => (int)x), Is.EquivalentTo(names));
    }

    /// <summary>BUG-RV-07: only English extended clients get the great numbers.</summary>
    /// <param name="version">The version.</param>
    /// <param name="expected">The expected bytes.</param>
    [TestCase("6.3", "C1 09 26 FD FF FF 00 01 2C")]
    [TestCase("106.3", "C1 0C 26 FD 70 11 01 00 2C 01 00 00")]
    [TestCase("106.3 VI", "C1 09 26 FD FF FF 00 01 2C")]
    public async Task ConsumptionFailedAsync(string version, string expected)
    {
        this.SetStat(Stats.CurrentHealth, 70000);
        this.SetStat(Stats.CurrentShield, 300);
        this.SetBase(Stats.MaximumHealth, 80000);
        this.SetBase(Stats.MaximumShield, 400);
        this.Player.ClientVersion = Version(version);
        Assert.That(await this.ShowAsync<IRequestedItemConsumptionFailedPlugIn>(x => x.RequestedItemConsumptionFailedAsync()).ConfigureAwait(false), Is.Empty);
        await this.EnterAsync(Version(version)).ConfigureAwait(false);
        Assert.That(await this.ShowOneAsync<IRequestedItemConsumptionFailedPlugIn>(x => x.RequestedItemConsumptionFailedAsync()).ConfigureAwait(false), Is.EqualTo(Hex(expected)));
    }

    /// <summary>All items come in one packet, sorted, and each one takes as many bytes as it needs.</summary>
    /// <param name="version">The version of the client.</param>
    /// <param name="sword">The bytes of the sword.</param>
    /// <param name="jewel">The bytes of the jewel.</param>
    [TestCase("6.3", SmallSword, SmallJewel)]
    [TestCase("106.3", ExtendedSword, ExtendedJewel)]
    [TestCase("0.97", "01 00 14 00", "CD 00 01 80")]
    public async Task ListAsync(string version, string sword, string jewel)
    {
        this.Player.ClientVersion = Version(version);
        Assert.That(await this.ShowAsync<IUpdateInventoryListPlugIn>(x => x.UpdateInventoryListAsync()).ConfigureAwait(false), Is.Empty);
        var storage = this.Character.Inventory!;
        this.Jewel(204, storage);
        this.Jewel(20, storage);
        this.Sword(14, storage);
        await this.EnterAsync(Version(version)).ConfigureAwait(false);
        var content = Hex($"03 0E {sword} 14 {jewel} CC {jewel}");
        Assert.That(await this.ShowOneAsync<IUpdateInventoryListPlugIn>(x => x.UpdateInventoryListAsync()).ConfigureAwait(false), Is.EqualTo((byte[])[0xC4, 0, (byte)(content.Length + 5), 0xF3, 0x10, .. content]));
        storage.Items.Clear();
        Assert.That(await this.ShowOneAsync<IUpdateInventoryListPlugIn>(x => x.UpdateInventoryListAsync()).ConfigureAwait(false), Is.EqualTo(Hex("C4 00 06 F3 10 00")));
    }
}
