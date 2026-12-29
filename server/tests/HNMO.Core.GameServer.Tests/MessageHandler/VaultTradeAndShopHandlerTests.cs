// <copyright file="VaultTradeAndShopHandlerTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.Tests.MessageHandler;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.Trade;
using HNMO.GameLogic.PlayerShopCurrencies;
using HNMO.GameLogic.PlugIns.AccountSafety;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Tests.Actions;
using HNMO.GameLogic.Views.Inventory;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests the packets about the vault, trades and the stores of players.</summary>
[TestFixture]
internal class VaultTradeAndShopHandlerTests : HandlerTestBase
{
    private const byte StoreSlot = 204;

    private static readonly string Hash = BCrypt.Net.BCrypt.HashPassword("abcdefgh", 4);

    /// <summary>Money goes into the vault and out of it. The client gets both amounts in any case.</summary>
    /// <param name="packet">The packet.</param>
    /// <param name="bag">The money in the bag afterwards; there were 1000 in both.</param>
    /// <param name="isAnswered">Whether the client gets the amounts.</param>
    [TestCase("C1 81 00 2C 01 00 00", 700, true)]
    [TestCase("C1 81 01 2C 01 00 00", 1300, true)]
    [TestCase("C1 81 00 2C 11 00 00", 1000, true)]
    [TestCase("C1 81 01 2C 11 00 00", 1000, true)]
    [TestCase("C1 81 00 00 00 00 80", 1000, true)]
    [TestCase("C1 81 02 2C 01 00 00", 1000, false)]
    [TestCase("C1 81 00 2C 01 00", 1000, false)]
    public async Task VaultMoneyAsync(string packet, int bag, bool isAnswered)
    {
        await this.OpenVaultAsync(string.Empty).ConfigureAwait(false);
        var packets = await this.SendAsync(packet).ConfigureAwait(false);
        Assert.That((this.Player.Money, this.Player.Vault!.ItemStorage.Money), Is.EqualTo((bag, 2000 - bag)));
        Assert.That(packets.Count(x => CodeOf(x) == "81"), Is.EqualTo(isAnswered ? 1 : 0));
    }

    /// <summary>Everybody can put money into a locked vault, but nobody gets it out.</summary>
    [Test]
    public async Task LockedVaultMoneyAsync()
    {
        await this.OpenVaultAsync("4829").ConfigureAwait(false);
        var packets = await this.SendAsync("C1 81 01 2C 01 00 00").ConfigureAwait(false);
        Assert.That((this.Player.Money, packets.Count(x => CodeOf(x) == "81")), Is.EqualTo((1000, 1)));
        Assert.That(packets.Where(IsMessage).Select(MessageOf), Is.EqualTo(new[] { PlayerMessage.TheVaultIsLocked }));
        packets = await this.SendAsync("C1 81 00 2C 01 00 00").ConfigureAwait(false);
        Assert.That((this.Player.Money, packets.Any(IsMessage)), Is.EqualTo((700, false)));
    }

    /// <summary>The PIN of the vault is a number, and the password is needed to change it.</summary>
    [Test]
    public async Task PinAsync()
    {
        await this.OpenVaultAsync("4829").ConfigureAwait(false);
        await this.SendAsync("C1 83 00 DD").ConfigureAwait(false);
        await this.SendAsync("C1 83 00 DD 13").ConfigureAwait(false);
        Assert.That(this.Player.IsVaultLocked, Is.True);
        await this.SendAsync("C1 83 00 DD 12").ConfigureAwait(false);
        Assert.That(this.Player.IsVaultLocked, Is.False);

        await this.SendAsync($"C1 83 02 00 00 {Text("abcdefg", 7)}").ConfigureAwait(false);
        await this.SendAsync($"C1 83 02 00 00 {Text("abcdefgx", 8)}").ConfigureAwait(false);
        Assert.That(this.Player.Account!.VaultPassword, Is.EqualTo("4829"));
        await this.SendAsync($"C1 83 02 00 00 {Text("abcdefgh", 8)}").ConfigureAwait(false);
        Assert.That(this.Player.Account.VaultPassword, Is.Empty);

        await this.SendAsync($"C1 83 01 11 00 {Text("abcdefgh", 9)}").ConfigureAwait(false);
        await this.SendAsync($"C1 83 01 11 00 {Text("abcdefgx", 10)}").ConfigureAwait(false);
        Assert.That(this.Player.Account.VaultPassword, Is.Empty);
        await this.SendAsync($"C1 83 01 11 00 {Text("abcdefgh", 10)}").ConfigureAwait(false);
        Assert.That(this.Player.Account.VaultPassword, Is.Not.EqualTo("17"));
        Assert.That(VaultPinSecurity.VerifyPin("17", this.Player.Account.VaultPassword), Is.True);
    }

    /// <summary>A trade from the question to its end.</summary>
    [Test]
    public async Task TradeAsync()
    {
        var other = await this.EnterWithOtherAsync().ConfigureAwait(false);
        await this.SendAsync($"C3 36 {other.Id >> 8:X2}").ConfigureAwait(false);
        Assert.That(this.Player.PlayerState.CurrentState, Is.EqualTo(PlayerState.EnteredWorld));
        var packets = await this.SendAsync($"C3 36 {other.Id + 5:X4}").ConfigureAwait(false);
        Assert.That(packets.Where(IsMessage).Select(MessageOf), Is.EqualTo(new[] { PlayerMessage.TradePartnerNotFound }));
        await this.SendAsync($"C3 36 {other.Id:X4}").ConfigureAwait(false);
        Assert.That((this.Player.PlayerState.CurrentState, other.PlayerState.CurrentState), Is.EqualTo((PlayerState.TradeRequested, PlayerState.TradeRequested)));

        await new TradeAcceptAction().HandleTradeAcceptAsync(other, true).ConfigureAwait(false);
        Assert.That(this.Player.PlayerState.CurrentState, Is.EqualTo(PlayerState.TradeOpened));
        await this.SendAsync("C1 3A 00 2C 01 00").ConfigureAwait(false);
        Assert.That(this.Player.TradingMoney, Is.Zero);
        await this.SendAsync("C1 3A 00 2C 01 00 00").ConfigureAwait(false);
        Assert.That(this.Player.TradingMoney, Is.EqualTo(300));

        await this.SendAsync("C1 3C").ConfigureAwait(false);
        Assert.That(this.Player.PlayerState.CurrentState, Is.EqualTo(PlayerState.TradeOpened));
        await this.SendAsync("C1 3C 01").ConfigureAwait(false);
        Assert.That(this.Player.PlayerState.CurrentState, Is.EqualTo(PlayerState.TradeButtonPressed));
        packets = await this.SendTooOftenAsync("C1 3C 01", 8).ConfigureAwait(false);
        Assert.That(MessageOf(packets.Last(IsMessage)), Is.EqualTo("You press the button too often. Please wait a moment."));

        // Too many answers during a trade have no effect at all.
        Assert.That(await this.SendTooOftenAsync("C1 37 00", 8).ConfigureAwait(false), Is.Empty);
        await this.SendAsync("C1 3D").ConfigureAwait(false);
        Assert.That((this.Player.PlayerState.CurrentState, this.Player.Money), Is.EqualTo((PlayerState.EnteredWorld, 1000)));
    }

    /// <summary>The message about the button is in the language of the server.</summary>
    /// <param name="culture">The culture of the server.</param>
    /// <param name="expected">The message.</param>
    [TestCase("vi-VN", "Bạn bấm nút quá nhanh. Hãy chờ một chút.")]
    [TestCase("en-AU", "You press the button too often. Please wait a moment.")]
    [NonParallelizable]
    public async Task ButtonLanguageAsync(string culture, string expected)
    {
        var old = GameLogic.Properties.PlayerMessage.Culture;
        GameLogic.Properties.PlayerMessage.Culture = System.Globalization.CultureInfo.GetCultureInfo(culture);
        try
        {
            await this.EnterWithOtherAsync().ConfigureAwait(false);
            var packets = await this.SendTooOftenAsync("C1 3C 01", 8).ConfigureAwait(false);
            Assert.That(MessageOf(packets.Last(IsMessage)), Is.EqualTo(expected));
        }
        finally
        {
            GameLogic.Properties.PlayerMessage.Culture = old;
        }
    }

    /// <summary>The answer to a question for a trade.</summary>
    /// <param name="answer">The answer.</param>
    /// <param name="isTooFast">Whether the player answered too often before. Then the other one doesn't wait any longer.</param>
    /// <param name="isOpen">Whether the trade begins.</param>
    [TestCase("01", false, true)]
    [TestCase("00", false, false)]
    [TestCase("01", true, false)]
    public async Task AnswerTradeAsync(string answer, bool isTooFast, bool isOpen)
    {
        var other = await this.EnterWithOtherAsync().ConfigureAwait(false);
        if (isTooFast)
        {
            var packets = await this.SendTooOftenAsync("C1 37 00", 8).ConfigureAwait(false);
            Assert.That(packets[^1][..4], Is.EqualTo(Hex("C1 14 37 00")));
        }

        await new TradeRequestAction().RequestTradeAsync(other, this.Player).ConfigureAwait(false);
        await this.SendAsync("C1 37").ConfigureAwait(false);
        Assert.That(this.Player.PlayerState.CurrentState, Is.EqualTo(PlayerState.TradeRequested));
        await this.SendAsync($"C1 37 {answer}").ConfigureAwait(false);
        var expected = isOpen ? PlayerState.TradeOpened : PlayerState.EnteredWorld;
        Assert.That((this.Player.PlayerState.CurrentState, other.PlayerState.CurrentState), Is.EqualTo((expected, expected)));
    }

    /// <summary>Whoever asks too often is refused.</summary>
    [Test]
    public async Task TooManyTradeRequestsAsync()
    {
        await this.EnterWithOtherAsync().ConfigureAwait(false);
        var packets = await this.SendTooOftenAsync("C3 36 0F FF", 8).ConfigureAwait(false);
        Assert.That(packets[^1][..4], Is.EqualTo(Hex("C1 14 37 00")));
    }

    /// <summary>The own store gets a price, is opened and closed.</summary>
    [Test]
    public async Task OwnStoreAsync()
    {
        var restrictions = new TestRestrictions();
        this.World.Restrictions = restrictions;
        var item = this.Jewel(StoreSlot, this.Character.Inventory);
        this.SetStat(GameLogic.Attributes.Stats.Level, 50);
        await this.EnterWithOtherAsync().ConfigureAwait(false);
        await this.SendAsync("C3 3F 01 CC E8 03 00").ConfigureAwait(false);
        Assert.That(ShopPrice.Of(item), Is.Null);
        await this.SendAsync("C3 3F 01 CC E8 03 00 80").ConfigureAwait(false);
        Assert.That(ShopPrice.Of(item), Is.Null);
        await this.SendAsync("C3 3F 01 CC E8 03 00 00").ConfigureAwait(false);
        Assert.That(ShopPrice.Of(item), Is.EqualTo(new ShopPrice(1000)));

        // An old packet with the price of an extended client has no handler.
        await this.SendAsync("C3 3F 09 D0 07 00 00 00 00 00 00 CC").ConfigureAwait(false);
        this.Problems.Clear();
        Assert.That(ShopPrice.Of(item), Is.EqualTo(new ShopPrice(1000)));

        await this.SendAsync($"C3 3F 02 {Text("Shop", 35)}").ConfigureAwait(false);
        Assert.That(this.Player.ShopStorage!.StoreOpen, Is.False);
        restrictions.Locked.Add(RestrictedAction.Store);
        var packets = await this.SendAsync($"C3 3F 02 {Text("Shop", 36)}").ConfigureAwait(false);
        Assert.That((this.Player.ShopStorage.StoreOpen, packets[^1]), Is.EqualTo((false, Hex("C1 05 3F 02 00"))));
        restrictions.Locked.Clear();
        await this.SendAsync($"C3 3F 02 {Text("Shop", 36)}").ConfigureAwait(false);
        Assert.That((this.Player.ShopStorage.StoreOpen, this.Character.StoreName), Is.EqualTo((true, "Shop")));
        await this.SendAsync("C3 3F 03").ConfigureAwait(false);
        Assert.That(this.Player.ShopStorage.StoreOpen, Is.False);

        packets = await this.SendTooOftenAsync($"C3 3F 02 {Text(string.Empty, 36)}", 6).ConfigureAwait(false);
        Assert.That(packets[^1], Is.EqualTo(Hex("C1 05 3F 02 00")));
    }

    /// <summary>An extended client can name other prices, but only money is allowed. An unknown one is refused.</summary>
    /// <param name="price">The price: money, then what is paid with, then its number and the slot.</param>
    /// <param name="isSet">Whether it's set.</param>
    /// <param name="problems">The number of written problems.</param>
    [TestCase("E8 03 00 00 00 00 00 00 CC", true, 0)]
    [TestCase("E8 03 00 00 01 20 01 00 CC", false, 1)]
    [TestCase("E8 03 00 00 00 00 00 00", false, 1)]
    public async Task ExtendedPriceAsync(string price, bool isSet, int problems)
    {
        var item = this.Jewel(StoreSlot, this.Character.Inventory);
        this.SetStat(GameLogic.Attributes.Stats.Level, 50);
        await this.EnterAsync(Extended).ConfigureAwait(false);
        this.Problems.Clear();
        var packets = await this.SendAsync($"C3 3F 09 {price}").ConfigureAwait(false);
        Assert.That((ShopPrice.Of(item)?.Amount, this.Problems.Count), Is.EqualTo((isSet ? 1000 : (int?)null, problems)));
        Assert.That(packets, Has.Count.EqualTo(price.Length == 26 ? 1 : 0));
        this.Problems.Clear();
    }

    /// <summary>The store of another player is shown, and something is bought. The client has to know the name.</summary>
    [Test]
    public async Task OtherStoreAsync()
    {
        this.World.Configuration.MaximumInventoryMoney = int.MaxValue;
        this.Character.Inventory!.Money = 5000;
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        var seller = await this.OtherAsync(x =>
        {
            x.Attributes.Add(new Model.StatAttribute(GameLogic.Tests.Bridge.ModelBuilder.Stored(GameLogic.Attributes.Stats.Level), 50) { Id = Guid.NewGuid() });
            ShopPrice.Set(this.Jewel(StoreSlot, x.Inventory), new(1000));
        }).ConfigureAwait(false);
        await new GameLogic.PlayerActions.PlayerStore.OpenStoreAction().OpenStoreAsync(seller, "Shop").ConfigureAwait(false);
        var (id, name) = ($"{seller.Id:X4}", Text("Seller", 10));

        Assert.That(await this.SendAsync($"C3 3F 05 {id} {Text("Seller", 9)}").ConfigureAwait(false), Is.Empty.Or.All.Matches<byte[]>(x => CodeOf(x) != "3F" || x[4] != 1));
        Assert.That((await this.SendAsync($"C3 3F 05 {id} {name}").ConfigureAwait(false)).Single()[..6], Is.EqualTo(Hex("C2 00 4B 3F 05 01")));
        Assert.That(MessageOf((await this.SendAsync($"C3 3F 05 {id} {Text("Other", 10)}").ConfigureAwait(false)).Single()), Is.EqualTo(string.Format(null, PlayerMessage.PlayerNamesDontMatch, "Other", "Seller")));
        Assert.That(MessageOf((await this.SendAsync($"C3 3F 05 0F FF {name}").ConfigureAwait(false)).Single()), Is.EqualTo(PlayerMessage.OpenStorePlayerNotFound));

        await this.SendAsync($"C3 3F 06 {id} {name}").ConfigureAwait(false);
        Assert.That(await this.BuyAsync(id, Text("Other", 10)).ConfigureAwait(false), Is.EqualTo((int)ItemBuyResult.NameMismatchOrPriceMissing));
        var missing = await this.BuyAsync("0F FF", name).ConfigureAwait(false);
        Assert.That(this.Player.Inventory!.Items, Is.Empty);
        await this.BuyAsync(id, name).ConfigureAwait(false);
        Assert.That((this.Player.Money, seller.Money, this.Player.Inventory.Items.Count()), Is.EqualTo((4000, 1000, 1)));

        var packets = await this.SendTooOftenAsync($"C3 3F 06 {id} {name} CC", 6).ConfigureAwait(false);
        Assert.That((int)packets[^1][4], Is.EqualTo(missing));
    }

    private static bool IsMessage(byte[] packet) => CodeOf(packet) == "0D";

    private static string MessageOf(byte[] packet) => System.Text.Encoding.UTF8.GetString(packet.AsSpan(13)).TrimEnd('\0');

    /// <summary>Buys something and waits for the result, which takes longer when the computer is busy.</summary>
    private async Task<int> BuyAsync(string id, string name)
    {
        var packets = await this.SendAsync($"C3 3F 06 {id} {name} CC").ConfigureAwait(false);
        for (var i = 0; i < 100 && !packets.Any(IsResult); i++)
        {
            await this.WaitAsync().ConfigureAwait(false);
            packets.AddRange(this.Connection.TakePackets());
        }

        return packets.First(IsResult)[4];

        static bool IsResult(byte[] packet) => CodeOf(packet) == "3F" && packet[3] == 6;
    }

    private async Task OpenVaultAsync(string pin)
    {
        (this.World.Configuration.MaximumInventoryMoney, this.World.Configuration.MaximumVaultMoney) = (100_000, 100_000);
        this.Character.Inventory!.Money = 1000;
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        (this.Player.Account!.PasswordHash, this.Player.Account.VaultPassword) = (Hash, pin);
        await this.TalkAsync(NpcWindow.VaultStorage, 7).ConfigureAwait(false);
        this.Player.Vault!.ItemStorage.Money = 1000;
    }

    private async Task<Player> EnterWithOtherAsync()
    {
        this.World.Configuration.MaximumInventoryMoney = 100_000;
        this.Character.Inventory!.Money = 1000;
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        return await this.OtherAsync().ConfigureAwait(false);
    }
}
