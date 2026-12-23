// <copyright file="PlayerShopPriceEncodingTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.Tests.RemoteView;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlayerShopCurrencies;
using HNMO.GameServer.RemoteView;
using HNMO.GameServer.RemoteView.PlayerShop;

/// <summary>Tests for the prices of personal shops.</summary>
[TestFixture]
internal class PlayerShopPriceEncodingTests
{
    /// <summary>SHOP-PRICE-01 to 05, there and back.</summary>
    /// <param name="amount">The amount.</param>
    /// <param name="currency">What is paid with.</param>
    /// <param name="money">The first number.</param>
    /// <param name="type">The second number.</param>
    /// <param name="items">The third number.</param>
    [TestCase(1000, "Zen", 1000, 0, 0)]
    [TestCase(12, "Item", 0, 0xE00D, 12)]
    [TestCase(250, "WCoinC", 250, 0xFFF0, 0)]
    [TestCase(500, "WCoinP", 500, 0xFFF1, 0)]
    [TestCase(75, "GoblinPoints", 75, 0xFFF2, 0)]
    public void Prices(int amount, string currency, int money, int type, int items)
    {
        using var world = new TestItems();
        var jewel = world.Define(14, 13);
        world.Define(15, 0);
        var price = currency switch
        {
            "Zen" => new ShopPrice(amount),
            "Item" => new ShopPrice(amount, jewel),
            _ => new ShopPrice(amount, CoinType: Enum.Parse<CashShopCoinType>(currency)),
        };
        Assert.That(PlayerShopPriceEncoding.Encode(price), Is.EqualTo(((uint)money, (ushort)type, (ushort)items)));
        Assert.That(PlayerShopPriceEncoding.Decode((uint)money, (ushort)type, (ushort)items, world.Configuration), Is.EqualTo(price));
    }

    /// <summary>What isn't a price: unknown items and coins, and no item at all. Too much money becomes negative.</summary>
    [Test]
    public void WrongPrices()
    {
        using var world = new TestItems();
        world.Define(14, 13);
        Assert.That(PlayerShopPriceEncoding.Decode(0, 0xE00E, 1, world.Configuration), Is.Null);
        Assert.That(PlayerShopPriceEncoding.Decode(5, 0xE00D, 0, world.Configuration), Is.Null);
        Assert.That(PlayerShopPriceEncoding.Decode(5, 0xFFF3, 1, world.Configuration), Is.Null);
        Assert.That(PlayerShopPriceEncoding.Decode(uint.MaxValue, 0, 0, world.Configuration), Is.EqualTo(new ShopPrice(-1)));
        Assert.That(PlayerShopPriceEncoding.Decode(uint.MaxValue, 0xFFF0, 0, world.Configuration), Is.EqualTo(new ShopPrice(-1, CoinType: CashShopCoinType.WCoinC)));
    }

    /// <summary>The values of attributes fit into two bytes.</summary>
    /// <param name="value">The value.</param>
    /// <param name="expected">What is sent.</param>
    [TestCase(-1f, 0)]
    [TestCase(12.9f, 12)]
    [TestCase(65535f, 65535)]
    [TestCase(70000f, 65535)]
    public void Clamped(float value, int expected) => Assert.That(value.ToUInt16Clamped(), Is.EqualTo(expected));
}
