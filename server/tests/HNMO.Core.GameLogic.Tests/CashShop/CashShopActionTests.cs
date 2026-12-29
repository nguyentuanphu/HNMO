// <copyright file="CashShopActionTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.CashShop;

using System.ComponentModel;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Views.CashShop;
using HNMO.GameLogic.Views.Login;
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
    [TestCase("off")]
    [TestCase("field")]
    [TestCase("no catalogue")]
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
                case "field":
                    this.Player.CurrentMap!.Terrain.SafezoneMap[this.Player.Position.X, this.Player.Position.Y] = false;
                    break;
                case "no catalogue":
                    this.World.Configuration.CashShopConfiguration = null;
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

    /// <summary>Who was only asked for a duel, and still stands in the town, can open the shop.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OpenBeforeDuelAsync()
    {
        var (other, _) = await this.EnterAsync("B").ConfigureAwait(false);
        await using (other.ConfigureAwait(false))
        {
            var area = new Model.DuelArea { Id = Guid.NewGuid() };
            area.FirstPlayerGate = area.SecondPlayerGate = area.SpectatorsGate = PlayerWorld.Gate(this.World.SecondMap, 100, 100, 100, 100);
            var settings = new Model.DuelConfiguration { Id = Guid.NewGuid(), MaximumScore = 3, MaximumSpectatorsPerDuelRoom = 1, Exit = PlayerWorld.Gate(this.World.FirstMap, 20, 20, 20, 20) };
            settings.DuelAreas.Add(area);
            this.World.Configuration.DuelConfiguration = settings;
            await new PlayerActions.Duel.DuelActions().HandleDuelRequestAsync(this.Player, other).ConfigureAwait(false);
            Assert.That(this.Player.DuelRoom, Is.Not.Null, string.Join(", ", this.Views.TakeLog()));
            this.Views.TakeLog();
            await this.Actions.OpenAsync(this.Player).ConfigureAwait(false);
            Assert.That(this.Views.TakeLog(), Is.EqualTo(new[] { "shop open True" }));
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
        const string Refusal = "BlueNormal: You can't use the cash shop in the Arena: everyone plays the same arena characters.";
        await this.Actions.OpenAsync(this.Player).ConfigureAwait(false);
        Assert.That(this.Views.TakeLog(), Is.EqualTo(new[] { isAllowed ? "shop open True" : Refusal }));
        foreach (var (hasMessage, action) in new (bool HasMessage, Func<ValueTask> Action)[]
        {
            (false, () => this.Actions.ShowPointsAsync(this.Player)),
            (false, () => this.Actions.ShowStorageAsync(this.Player, 1, false)),
            (true, () => this.Actions.UseStorageItemAsync(this.Player, 0, 0)),
            (true, () => this.Actions.BuyAsync(this.Player, 1, 1, CashShopCoinType.WCoinC)),
            (true, () => this.Actions.GiftAsync(this.Player, 1, 1, CashShopCoinType.WCoinC, "Friend", string.Empty)),
        })
        {
            await action().ConfigureAwait(false);
            var log = this.Views.TakeLog();
            if (isAllowed)
            {
                Assert.That(log, Has.Length.EqualTo(1).And.None.StartsWith("Blue"));
            }
            else
            {
                Assert.That(log, Is.EqualTo(hasMessage ? new[] { Refusal } : []));
            }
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
        var package = this.Package(1, Product(10, this.Thing()), Product(11, this.Thing(), 300));
        (package.CoinType, package.Name) = (coinType, "Box");
        await this.OpenAsync().ConfigureAwait(false);
        await this.Actions.BuyAsync(this.Player, 1, 10, coinType).ConfigureAwait(false);
        Assert.That(this.Views.TakeLog(), Is.EqualTo(new[] { "buy Success", $"coins {coins}" }));
        var item = (await this.StoredAsync().ConfigureAwait(false)).Single();
        Assert.That((item.ProductSequence, item.PriceSequence, item.IsGift, item.GiftSenderName, item.AddedAt), Is.EqualTo((1010, 10, false, (string?)null, this.World.Clock.UtcNow)));

        var receipt = (await this.ReceiptsAsync().ConfigureAwait(false)).Single();
        Assert.That((receipt.CoinType, receipt.Amount, receipt.CreatedAt, receipt.AppliedAt, receipt.GrantedBy), Is.EqualTo((coinType, -100, this.World.Clock.UtcNow, (DateTime?)this.World.Clock.UtcNow, (string?)null)));
        Assert.That(receipt.Reference, Does.Match("^cashshop:[0-9a-f]{32}$"));
        Assert.That(receipt.Reason, Is.EqualTo("{\"Kind\":\"cash-shop-purchase-v1\",\"NameEn\":\"Box\",\"NameVi\":\"Box\",\"GiftRecipient\":null}"));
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
    [TestCase("negative duration", CashShopGiftResult.NotForSale)]
    [TestCase("full", CashShopGiftResult.RecipientStorageFull)]
    [TestCase("empty", CashShopGiftResult.InvalidPriceOption)]
    [TestCase("inactive", CashShopGiftResult.NotForSale)]
    [TestCase("negative", CashShopGiftResult.InvalidPriceOption)]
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
            if (reason == "negative duration")
            {
                package.Products.First().Duration = TimeSpan.FromDays(-1);
            }

            if (reason == "full")
            {
                this.Settings.MaximumStorageItems = 1;
                foreach (var owner in new[] { this.Player, friend })
                {
                    this.Player.PersistenceContext.CreateNew<CashShopStorageItem>().AccountId = ((Model.Account)owner.Account!).Id;
                }
            }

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
            Assert.That(this.Views.TakeLog(), Is.EqualTo(new[] { $"buy {(reason == "full" ? CashShopBuyResult.StorageFull : expected)}", $"gift {expected}" }));
            Assert.That(this.Player.Account.WCoinC, Is.EqualTo(before));
            Assert.That(await this.StoredAsync().ConfigureAwait(false), Has.Count.EqualTo(reason == "full" ? 1 : 0));
            Assert.That(await this.StoredAsync(friend).ConfigureAwait(false), Has.Count.EqualTo(reason == "full" ? 1 : 0));
            Assert.That(await this.ReceiptsAsync().ConfigureAwait(false), Is.Empty);
            Assert.That(plugIn.Log, Is.EqualTo(reason is "plug-in" or "poor" ? new[] { "buying 1 ", "buying 1 Friend" } : []));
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
        Assert.That(plugIn.Log, Is.EqualTo(new[] { "buying 1 ", "bought 1  1000", "buying 1 " }));
    }

    /// <summary>What costs nothing is a normal purchase, with a receipt for the history.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task FreeAsync()
    {
        this.Package(1, Product(10, this.Thing(), 0));
        this.Player.Account!.WCoinC = 0;
        await this.OpenAsync().ConfigureAwait(false);
        await this.Actions.BuyAsync(this.Player, 1, 10, CashShopCoinType.WCoinC).ConfigureAwait(false);
        Assert.That(this.Views.TakeLog(), Is.EqualTo(new[] { "buy Success", "coins 0 1000 1000" }));
        var receipt = (await this.ReceiptsAsync().ConfigureAwait(false)).Single();
        Assert.That((receipt.Amount, receipt.AppliedAt), Is.EqualTo((0, (DateTime?)this.World.Clock.UtcNow)));
        Assert.That(CashShopPurchaseReceipt.Read(receipt.Reason), Is.Not.Null);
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
            var receipt = (await this.ReceiptsAsync().ConfigureAwait(false)).Single();
            Assert.That(CashShopPurchaseReceipt.Read(receipt.Reason)!.GiftRecipient, Is.EqualTo("friend"));
            Assert.That(await this.ReceiptsAsync(friend).ConfigureAwait(false), Is.Empty);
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
        this.Settings.IsGiftingEnabled = reason != "no gifts";
        this.Settings.CanGiftToOwnAccount = reason != "own";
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

    /// <summary>The first check which fails gives the answer.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OrderAsync()
    {
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<ICashShopPackageBuyingPlugIn>(new BuyingPlugIn { IsRefusing = true });
        this.Player.Account!.Characters.Add(this.Player.SelectedCharacter!);
        this.Player.PersistenceContext.Attach(this.Player.Account);
        this.Player.PersistenceContext.CreateNew<CashShopStorageItem>().AccountId = ((Model.Account)this.Player.Account).Id;
        await this.OpenAsync().ConfigureAwait(false);
        (this.Settings.IsGiftingEnabled, this.Settings.CanGiftToOwnAccount, this.Settings.MaximumStorageItems) = (false, false, 1);
        var (name, coinType) = ("Nobody", CashShopCoinType.WCoinP);
        await ExpectAsync(CashShopGiftResult.NotGiftable).ConfigureAwait(false);
        this.Settings.IsGiftingEnabled = true;
        await ExpectAsync(CashShopGiftResult.RecipientNotFound).ConfigureAwait(false);
        name = "A";
        await ExpectAsync(CashShopGiftResult.RecipientIsOwnAccount).ConfigureAwait(false);
        this.Settings.CanGiftToOwnAccount = true;
        await ExpectAsync(CashShopGiftResult.PackageNotFound).ConfigureAwait(false);
        var package = this.Package(1, Product(11, this.Thing(), 5000), Product(12, this.Thing()));
        (package.IsForSale, package.IsGiftable) = (false, false);
        await ExpectAsync(CashShopGiftResult.WrongCoinType).ConfigureAwait(false);
        coinType = CashShopCoinType.WCoinC;
        await ExpectAsync(CashShopGiftResult.InvalidPriceOption).ConfigureAwait(false);
        package.Products.First().PriceSequence = 10;
        await ExpectAsync(CashShopGiftResult.NotForSale).ConfigureAwait(false);
        package.IsForSale = true;
        await ExpectAsync(CashShopGiftResult.NotGiftable).ConfigureAwait(false);
        package.IsGiftable = true;
        await ExpectAsync(CashShopGiftResult.RecipientStorageFull).ConfigureAwait(false);
        this.Settings.MaximumStorageItems = 2;
        await ExpectAsync(CashShopGiftResult.RefusedByPlugIn).ConfigureAwait(false);
        Assert.That(this.Player.Account.WCoinC, Is.EqualTo(1000));

        async Task ExpectAsync(CashShopGiftResult result)
        {
            await this.Actions.GiftAsync(this.Player, 1, 10, coinType, name, "Hi").ConfigureAwait(false);
            Assert.That(this.Views.TakeLog(), Is.EqualTo(new[] { $"gift {result}" }));
        }
    }

    /// <summary>The client sends no sequence for a package with one product. Another product which can't be delivered doesn't matter.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ChosenProductAsync()
    {
        this.Package(1, Product(10, this.Thing()));
        var unavailable = Product(11, this.Thing());
        unavailable.Duration = TimeSpan.FromDays(-1);
        var other = this.Package(2, Product(10, this.Thing()), unavailable);
        await this.OpenAsync().ConfigureAwait(false);
        await this.Actions.BuyAsync(this.Player, 1, 0, CashShopCoinType.WCoinC).ConfigureAwait(false);
        await this.Actions.BuyAsync(this.Player, 2, 10, CashShopCoinType.WCoinC).ConfigureAwait(false);
        Assert.That(this.Views.TakeLog().Where(x => x.StartsWith("buy", StringComparison.Ordinal)), Is.EqualTo(new[] { "buy Success", "buy Success" }));
        await this.Actions.BuyAsync(this.Player, 2, 0, CashShopCoinType.WCoinC).ConfigureAwait(false);
        other.IsBundle = true;
        await this.Actions.BuyAsync(this.Player, 2, 10, CashShopCoinType.WCoinC).ConfigureAwait(false);
        Assert.That(this.Views.TakeLog(), Is.EqualTo(new[] { "buy InvalidPriceOption", "buy NotForSale" }));
    }

    /// <summary>Choosing a character closes the shop.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OtherCharacterAsync()
    {
        var (player, views) = await this.World.LogInAsync().ConfigureAwait(false);
        await using (player.ConfigureAwait(false))
        {
            var character = this.World.Character();
            player.Account!.Characters.Add(character);
            await new PlayerActions.Character.SelectCharacterAction().SelectCharacterAsync(player, character.Name).ConfigureAwait(false);
            player.CurrentMap!.Terrain.SafezoneMap[player.Position.X, player.Position.Y] = true;
            await this.Actions.OpenAsync(player).ConfigureAwait(false);
            await this.Actions.ShowPointsAsync(player).ConfigureAwait(false);
            Assert.That(views.TakeLog()[^2..], Is.EqualTo(new[] { "shop open True", "coins 0 0 0" }));
            await new PlayerActions.LogoutAction().LogoutAsync(player, LogoutType.BackToCharacterSelection).ConfigureAwait(false);
            Assert.That(await player.PlayerState.TryAdvanceToAsync(PlayerState.CharacterSelection).ConfigureAwait(false), Is.True);
            await new PlayerActions.Character.SelectCharacterAction().SelectCharacterAsync(player, character.Name).ConfigureAwait(false);
            Assert.That(player.PlayerState.CurrentState, Is.EqualTo(PlayerState.EnteredWorld));
            views.TakeLog();
            await this.Actions.ShowPointsAsync(player).ConfigureAwait(false);
            Assert.That(views.TakeLog(), Has.None.StartsWith("coins"));
        }
    }

    /// <summary>If the database says that nothing was saved, the coins are given back and the entry is gone.</summary>
    [TestCase(false, false)]
    [TestCase(true, false)]
    [TestCase(false, true)]
    public async Task NotSavedAsync(bool hasConflict, bool isPurseFull)
    {
        this.Package(1, Product(10, this.Thing()));
        var provider = await this.ReplacePlayerAsync().ConfigureAwait(false);
        var account = FillPurse(this.Player);
        this.BeSafe();
        await this.OpenAsync().ConfigureAwait(false);
        provider.IsFailing = !hasConflict;
        provider.Saving = () =>
        {
            account.WCoinC = isPurseFull ? int.MaxValue : account.WCoinC;
            _ = hasConflict ? throw new Persistence.PersistenceConflictException("Conflict", new InvalidOperationException()) : 0;
        };
        await this.Actions.BuyAsync(this.Player, 1, 10, CashShopCoinType.WCoinC).ConfigureAwait(false);
        Assert.That(this.Views.TakeLog(), Is.EqualTo(new[] { "buy SaveFailed" }));
        Assert.That(await this.StoredAsync().ConfigureAwait(false), Is.Empty);
        Assert.That((account.WCoinC, this.Player.SavesDisabled), Is.EqualTo((isPurseFull ? int.MaxValue : 1000, false)));

        // What doesn't fit any more waits.
        var receipts = await this.ReceiptsAsync().ConfigureAwait(false);
        Assert.That(receipts.Select(x => (x.Amount, x.AppliedAt)), Is.EqualTo(isPurseFull ? new[] { (100, (DateTime?)null) } : []));
        (provider.IsFailing, provider.Saving) = (false, null);
        this.World.Logger.Errors.Clear();
    }

    /// <summary>If it's unknown whether it was saved, the player leaves at once, and is never saved again.</summary>
    [Test]
    public async Task UnknownAsync()
    {
        this.Package(1, Product(10, this.Thing()));
        var provider = await this.ReplacePlayerAsync().ConfigureAwait(false);
        FillPurse(this.Player);
        this.BeSafe();
        await this.OpenAsync().ConfigureAwait(false);
        provider.Saving = () => throw new TimeoutException();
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

        public ValueTask PackageBuyingAsync(Player player, CashShopPackage package, IReadOnlyCollection<CashShopProduct> products, string? giftRecipientName, CancelEventArgs eventArgs)
        {
            Assert.That(products, Has.Count.EqualTo(1));
            this.Log.Add($"buying {package.PackageSequence} {giftRecipientName}");
            eventArgs.Cancel = this.IsRefusing;
            return default;
        }

        public ValueTask PackageBoughtAsync(Player player, CashShopPackage package, IReadOnlyCollection<CashShopProduct> products, int price, string? giftRecipientName)
        {
            Assert.That(products, Has.Count.EqualTo(1));
            this.Log.Add($"bought {package.PackageSequence} {giftRecipientName} {price}");
            return default;
        }
    }
}
