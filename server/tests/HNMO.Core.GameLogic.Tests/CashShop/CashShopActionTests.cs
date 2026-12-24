// <copyright file="CashShopActionTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.CashShop;

using System.Text.Json;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Views.CashShop;
using HNMO.GameLogic.Tests.Players;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for opening the shop, for buying and for gifts.</summary>
[TestFixture]
internal class CashShopActionTests : CashShopTestBase
{
    /// <summary>The shop opens, shows the coins, and closes. Then nothing can be bought any more.</summary>
    [Test]
    public async Task OpenAndCloseAsync()
    {
        this.Package(1, Product(10, this.Thing()));
        await this.OpenAsync().ConfigureAwait(false);
        await this.Actions.ShowPointsAsync(this.Player).ConfigureAwait(false);
        Assert.That(this.Views.TakeLog(), Is.EqualTo(new[] { "coins 1000 1000 1000" }));
        this.Actions.Close(this.Player);
        await this.Actions.BuyAsync(this.Player, 1, 10, CashShopCoinType.WCoinC).ConfigureAwait(false);
        await this.Actions.GiftAsync(this.Player, 1, 10, CashShopCoinType.WCoinC, "Friend", "Hi").ConfigureAwait(false);
        Assert.That(this.Views.TakeLog(), Is.Empty);
        Assert.That(await this.StoredAsync().ConfigureAwait(false), Is.Empty);
    }

    /// <summary>What prevents opening.</summary>
    /// <param name="reason">The reason.</param>
    [TestCase("dead")]
    [TestCase("npc")]
    [TestCase("trade")]
    [TestCase("duel")]
    [TestCase("off")]
    public async Task OpenFailsAsync(string reason)
    {
        var (other, _) = await this.EnterAsync("B").ConfigureAwait(false);
        await using (other.ConfigureAwait(false))
        {
            switch (reason)
            {
                case "dead":
                    await this.KillAsync().ConfigureAwait(false);
                    break;
                case "npc":
                    await this.TalkAsync(NpcWindow.NpcDialog).ConfigureAwait(false);
                    break;
                case "trade":
                    Assert.That(await this.Player.PlayerState.TryAdvanceToAsync(PlayerState.TradeRequested).ConfigureAwait(false), Is.True);
                    break;
                case "duel":
                    var area = new Model.DuelArea { Id = Guid.NewGuid() };
                    area.FirstPlayerGate = area.SecondPlayerGate = area.SpectatorsGate = PlayerWorld.Gate(this.World.SecondMap, 100, 100, 100, 100);
                    var settings = new Model.DuelConfiguration { Id = Guid.NewGuid(), MaximumScore = 3, MaximumSpectatorsPerDuelRoom = 1, Exit = PlayerWorld.Gate(this.World.FirstMap, 20, 20, 20, 20) };
                    settings.DuelAreas.Add(area);
                    this.World.Configuration.DuelConfiguration = settings;
                    await new PlayerActions.Duel.DuelActions().HandleDuelRequestAsync(this.Player, other).ConfigureAwait(false);
                    Assert.That(this.Player.DuelRoom, Is.Not.Null, string.Join(", ", this.Views.TakeLog()));
                    break;
                default:
                    this.World.PlugInManager.DeactivatePlugIn<CashShopFeaturePlugIn>();
                    break;
            }

            this.Views.TakeLog();
            await this.Actions.OpenAsync(this.Player).ConfigureAwait(false);
            Assert.That(this.Views.TakeLog(), Is.EqualTo(new[] { "shop open False" }));
        }
    }

    /// <summary>In the Arena everything is refused with a message. The other realms have a shop, the classic one as soon as the host wants it.</summary>
    /// <param name="realm">The realm.</param>
    /// <param name="isAllowed">Whether there is a shop.</param>
    [TestCase(RealmKind.SeasonSix, true)]
    [TestCase(RealmKind.SeasonNine, true)]
    [TestCase(RealmKind.Classic, true)]
    [TestCase(RealmKind.Arena, false)]
    public async Task RealmsAsync(RealmKind realm, bool isAllowed)
    {
        this.World.Realm = realm;
        await this.Actions.OpenAsync(this.Player).ConfigureAwait(false);
        var log = this.Views.TakeLog();
        Assert.That(log, Has.Length.EqualTo(isAllowed ? 1 : 2));
        Assert.That(log[^1], Is.EqualTo($"shop open {isAllowed}"));
        foreach (var action in new Func<ValueTask>[]
        {
            () => this.Actions.ShowPointsAsync(this.Player),
            () => this.Actions.ShowStorageAsync(this.Player, 1, false),
            () => this.Actions.UseStorageItemAsync(this.Player, 0, 0),
            () => this.Actions.BuyAsync(this.Player, 1, 1, CashShopCoinType.WCoinC),
            () => this.Actions.GiftAsync(this.Player, 1, 1, CashShopCoinType.WCoinC, "Friend", string.Empty),
        })
        {
            await action().ConfigureAwait(false);
            var answer = this.Views.TakeLog().Single();
            Assert.That(answer.StartsWith("Blue", StringComparison.Ordinal), Is.EqualTo(!isAllowed), answer);
        }
    }

    /// <summary>A switched off shop, as in the classic realm, says nothing.</summary>
    [Test]
    public async Task SwitchedOffAsync()
    {
        this.World.PlugInManager.DeactivatePlugIn<CashShopFeaturePlugIn>();
        await this.Actions.ShowPointsAsync(this.Player).ConfigureAwait(false);
        await this.Actions.ShowStorageAsync(this.Player, 1, true).ConfigureAwait(false);
        await this.Actions.UseStorageItemAsync(this.Player, 0, 0).ConfigureAwait(false);
        Assert.That(this.Views.TakeLog(), Is.Empty);
    }

    /// <summary>Each type of coins pays for its packages. The purchase, the coins and the receipt are saved together.</summary>
    /// <param name="coinType">The type.</param>
    /// <param name="coins">The coins afterwards.</param>
    [TestCase(CashShopCoinType.WCoinC, "900 1000 1000")]
    [TestCase(CashShopCoinType.WCoinP, "1000 900 1000")]
    [TestCase(CashShopCoinType.GoblinPoints, "1000 1000 900")]
    public async Task BuyAsync(CashShopCoinType coinType, string coins)
    {
        this.Package(1, Product(10, this.Thing()), Product(11, this.Thing(), 300)).CoinType = coinType;
        await this.OpenAsync().ConfigureAwait(false);
        await this.Actions.BuyAsync(this.Player, 1, 10, coinType).ConfigureAwait(false);
        Assert.That(this.Views.TakeLog(), Is.EqualTo(new[] { "buy Success", $"coins {coins}" }));
        var item = (await this.StoredAsync().ConfigureAwait(false)).Single();
        Assert.That((item.ProductSequence, item.PriceSequence, item.IsGift, item.GiftSenderName, item.AddedAt), Is.EqualTo((1010, 10, false, (string?)null, this.World.Clock.UtcNow)));

        var stored = (await this.ReceiptsAsync().ConfigureAwait(false)).Single();
        Assert.That(stored.Kind, Is.EqualTo("cashshop-purchase"));
        var receipt = JsonSerializer.Deserialize<CashShopPurchaseReceipt>(stored.Detail!)!;
        Assert.That((receipt.BuyerCharacterName, receipt.RecipientCharacterName, receipt.PackageId, receipt.OptionId, receipt.CoinType), Is.EqualTo(("A", (string?)null, 1, 10, coinType)));
        Assert.That((receipt.Price, receipt.BalanceBefore, receipt.BalanceAfter, receipt.CreatedItemSerials.Single(), receipt.TimestampUtc), Is.EqualTo((100, 1000, 900, item.Id, this.World.Clock.UtcNow)));
    }

    /// <summary>A bundle has one price for all of its products.</summary>
    [Test]
    public async Task BundleAsync()
    {
        this.Package(1, Product(10, this.Thing()), Product(11, this.Thing(), 300)).IsBundle = true;
        await this.OpenAsync().ConfigureAwait(false);
        await this.Actions.BuyAsync(this.Player, 1, 0, CashShopCoinType.WCoinC).ConfigureAwait(false);
        Assert.That(this.Views.TakeLog(), Is.EqualTo(new[] { "buy Success", "coins 750 1000 1000" }));
        Assert.That((await this.StoredAsync().ConfigureAwait(false)).Select(x => x.PriceSequence), Is.EquivalentTo(new[] { 10, 11 }));
        await this.Actions.ShowStorageAsync(this.Player, 1, false).ConfigureAwait(false);
        Assert.That(this.Views.TakeLog().Single(), Does.StartWith("storage 1 False: ").And.Contain("1010/10").And.Contain("1011/11"));
    }

    /// <summary>What prevents buying, for the buyer itself and as a gift. No coin is taken.</summary>
    /// <param name="reason">The reason.</param>
    /// <param name="expected">The answer.</param>
    [TestCase("package", CashShopGiftResult.PackageNotFound)]
    [TestCase("not for sale", CashShopGiftResult.NotForSale)]
    [TestCase("no sales", CashShopGiftResult.NotForSale)]
    [TestCase("empty", CashShopGiftResult.NotForSale)]
    [TestCase("inactive", CashShopGiftResult.NotForSale)]
    [TestCase("negative", CashShopGiftResult.NotForSale)]
    [TestCase("price", CashShopGiftResult.InvalidPriceOption)]
    [TestCase("coin", CashShopGiftResult.WrongCoinType)]
    [TestCase("unknown coin", CashShopGiftResult.WrongCoinType)]
    [TestCase("poor", CashShopGiftResult.NotEnoughCoins)]
    [TestCase("plug-in", CashShopGiftResult.RefusedByPlugIn)]
    public async Task BuyFailsAsync(string reason, CashShopGiftResult expected)
    {
        var friend = await this.EnterFriendAsync().ConfigureAwait(false);
        await using (friend.ConfigureAwait(false))
        {
            var kind = this.Thing();
            kind.IsActive = reason != "inactive";
            var package = this.Package(1, reason == "empty" ? [] : [Product(10, kind, reason == "negative" ? -1 : 1000)]);
            package.IsForSale = reason != "not for sale";
            this.Settings.ItemSalesEnabled = reason != "no sales";
            var plugIn = new BuyingPlugIn { IsRefusing = reason == "plug-in" };
            this.World.PlugInManager.RegisterPlugInAtPlugInPoint<ICashShopPackageBuyingPlugIn>(plugIn);
            this.World.PlugInManager.RegisterPlugInAtPlugInPoint<ICashShopPackageBoughtPlugIn>(plugIn);
            this.Player.Account!.WCoinC = reason == "poor" ? 999 : 1000;
            var before = this.Player.Account.WCoinC;
            await this.OpenAsync().ConfigureAwait(false);
            var (sequence, price) = (reason == "package" ? 2 : 1, reason == "price" ? 11 : 10);
            CashShopCoinType? coinType = reason switch { "coin" => CashShopCoinType.WCoinP, "unknown coin" => null, _ => CashShopCoinType.WCoinC };
            await this.Actions.BuyAsync(this.Player, sequence, price, coinType).ConfigureAwait(false);
            await this.Actions.GiftAsync(this.Player, sequence, price, coinType, "Friend", "Hi").ConfigureAwait(false);
            Assert.That(this.Views.TakeLog(), Is.EqualTo(new[] { $"buy {expected}", $"gift {expected}" }));
            Assert.That(this.Player.Account.WCoinC, Is.EqualTo(before));
            Assert.That(await this.StoredAsync().ConfigureAwait(false), Is.Empty);
            Assert.That(await this.StoredAsync(friend).ConfigureAwait(false), Is.Empty);
            Assert.That(await this.ReceiptsAsync().ConfigureAwait(false), Is.Empty);
            Assert.That(plugIn.Log, Is.EqualTo(reason == "plug-in" ? new[] { "buying 1 ", "buying 1 Friend" } : []));
        }
    }

    /// <summary>Exactly enough coins are enough. Plug-ins are told before and after it.</summary>
    [Test]
    public async Task LastCoinAsync()
    {
        this.Package(1, Product(10, this.Thing(), 1000));
        var plugIn = new BuyingPlugIn();
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<ICashShopPackageBuyingPlugIn>(plugIn);
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<ICashShopPackageBoughtPlugIn>(plugIn);
        await this.OpenAsync().ConfigureAwait(false);
        await this.Actions.BuyAsync(this.Player, 1, 10, CashShopCoinType.WCoinC).ConfigureAwait(false);
        await this.Actions.BuyAsync(this.Player, 1, 10, CashShopCoinType.WCoinC).ConfigureAwait(false);
        Assert.That(this.Views.TakeLog(), Is.EqualTo(new[] { "buy Success", "coins 0 1000 1000", "buy NotEnoughCoins" }));
        Assert.That(plugIn.Log, Is.EqualTo(new[] { "buying 1 ", "bought 1 " }));
    }

    /// <summary>A gift comes into the storage of the other account, with the name of the sender and the text.</summary>
    [Test]
    public async Task GiftAsync()
    {
        this.Package(1, Product(10, this.Thing()));
        var friend = await this.EnterFriendAsync().ConfigureAwait(false);
        await using (friend.ConfigureAwait(false))
        {
            await this.OpenAsync().ConfigureAwait(false);
            await this.Actions.GiftAsync(this.Player, 1, 10, CashShopCoinType.WCoinC, "friend", "Have fun").ConfigureAwait(false);
            Assert.That(this.Views.TakeLog(), Is.EqualTo(new[] { "gift Success", "coins 900 1000 1000" }));
            Assert.That(await this.StoredAsync().ConfigureAwait(false), Is.Empty);
            var item = (await this.StoredAsync(friend).ConfigureAwait(false)).Single();
            Assert.That((item.PriceSequence, item.IsGift, item.GiftSenderName, item.GiftMessage), Is.EqualTo((10, true, "A", "Have fun")));
            var stored = (await this.ReceiptsAsync().ConfigureAwait(false)).Single();
            var receipt = JsonSerializer.Deserialize<CashShopPurchaseReceipt>(stored.Detail!)!;
            Assert.That((stored.Kind, receipt.RecipientCharacterName, receipt.RecipientAccountLoginName), Is.EqualTo(("cashshop-gift", "friend", "friend")));
        }
    }

    /// <summary>What prevents gifts only.</summary>
    /// <param name="reason">The reason.</param>
    /// <param name="expected">The answer.</param>
    [TestCase("nobody", CashShopGiftResult.RecipientNotFound)]
    [TestCase("bot", CashShopGiftResult.RecipientNotFound)]
    [TestCase("own", CashShopGiftResult.RecipientIsOwnAccount)]
    [TestCase("package", CashShopGiftResult.NotGiftable)]
    [TestCase("no gifts", CashShopGiftResult.NotGiftable)]
    public async Task GiftFailsAsync(string reason, CashShopGiftResult expected)
    {
        this.Package(1, Product(10, this.Thing())).IsGiftable = reason != "package";
        this.Settings.GiftEnabled = reason != "no gifts";
        var friend = await this.EnterFriendAsync().ConfigureAwait(false);
        await using (friend.ConfigureAwait(false))
        {
            friend.Account!.IsBot = reason == "bot";
            this.Player.Account!.Characters.Add(this.Player.SelectedCharacter!);
            this.Player.PersistenceContext.Attach(this.Player.Account);
            await this.OpenAsync().ConfigureAwait(false);
            await this.Actions.GiftAsync(this.Player, 1, 10, CashShopCoinType.WCoinC, reason switch { "nobody" => "Nobody", "own" => "A", _ => "Friend" }, "Hi").ConfigureAwait(false);
            Assert.That(this.Views.TakeLog(), Is.EqualTo(new[] { $"gift {expected}" }));
            Assert.That(this.Player.Account.WCoinC, Is.EqualTo(1000));
        }
    }

    /// <summary>If the database says that nothing was saved, the coins are given back and the entry is gone.</summary>
    [Test]
    public async Task NotSavedAsync()
    {
        this.Package(1, Product(10, this.Thing()));
        var provider = await this.ReplacePlayerAsync().ConfigureAwait(false);
        FillPurse(this.Player);
        await this.OpenAsync().ConfigureAwait(false);
        provider.AssetResult = Persistence.AssetCommitStatus.Refused;
        await this.Actions.BuyAsync(this.Player, 1, 10, CashShopCoinType.WCoinC).ConfigureAwait(false);
        Assert.That(this.Views.TakeLog(), Is.EqualTo(new[] { "buy SaveFailed" }));
        Assert.That(await this.StoredAsync().ConfigureAwait(false), Is.Empty);
        Assert.That((this.Player.Account!.WCoinC, this.Player.SavesDisabled), Is.EqualTo((1000, false)));
        this.World.Logger.Errors.Clear();
    }

    /// <summary>If it's unknown whether it was saved, the player leaves at once, and is never saved again.</summary>
    [Test]
    public async Task UnknownAsync()
    {
        this.Package(1, Product(10, this.Thing()));
        var provider = await this.ReplacePlayerAsync().ConfigureAwait(false);
        FillPurse(this.Player);
        await this.OpenAsync().ConfigureAwait(false);
        provider.AssetSaving = () => throw new TimeoutException();
        await this.Actions.BuyAsync(this.Player, 1, 10, CashShopCoinType.WCoinC).ConfigureAwait(false);
        Assert.That(this.Views.TakeLog(), Has.None.StartsWith("buy"));
        Assert.That((this.Player.SavesDisabled, this.Player.PlayerState.CurrentState.IsDisconnectedOrFinished()), Is.EqualTo((true, true)));
        this.World.Logger.Errors.Clear();
    }

    [System.Runtime.InteropServices.Guid("BCA402E9-6036-4B31-8431-C69D7424E70F")]
    private sealed class BuyingPlugIn : ICashShopPackageBuyingPlugIn, ICashShopPackageBoughtPlugIn
    {
        public bool IsRefusing { get; init; }

        public List<string> Log { get; } = [];

        public ValueTask PackageBuyingAsync(CashShopPackageBuyingArgs args)
        {
            this.Log.Add($"buying {args.Package.PackageSequence} {args.RecipientName}");
            args.Cancel = this.IsRefusing;
            return default;
        }

        public ValueTask PackageBoughtAsync(Player buyer, CashShopPackage package, string? recipientName)
        {
            this.Log.Add($"bought {package.PackageSequence} {recipientName}");
            return default;
        }
    }
}
