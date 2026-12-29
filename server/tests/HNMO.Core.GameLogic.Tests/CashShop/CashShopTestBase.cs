// <copyright file="CashShopTestBase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.CashShop;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.PlayerActions.CashShop;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Tests.Actions;
using HNMO.GameLogic.Tests.Players;
using Model = HNMO.Persistence.BasicModel;

/// <summary>A world with a cash shop, and a player with 1000 of each coin.</summary>
internal abstract class CashShopTestBase : ActionTestBase
{
    /// <summary>Gets the actions.</summary>
    protected CashShopActions Actions { get; } = new();

    /// <summary>Gets the shop.</summary>
    protected Model.CashShopConfiguration Shop { get; private set; } = null!;

    /// <summary>Gets the feature.</summary>
    protected CashShopSettings Settings { get; private set; } = null!;

    /// <summary>Switches the shop on.</summary>
    [SetUp]
    public void SetUpShop()
    {
        this.World.Restrictions = PlayerRestrictions.Instance;
        this.World.PlugInManager.RegisterPlugIn<IFeaturePlugIn, CashShopFeaturePlugIn>();
        var feature = new FeaturePlugInContainer(this.World.PlugInManager).GetPlugIn<CashShopFeaturePlugIn>()!;
        feature.Configuration = this.Settings = (CashShopSettings)feature.CreateDefaultConfig();
        this.World.Configuration.CashShopConfiguration = this.Shop = new() { Id = Guid.NewGuid(), ScriptYear = 2026, BannerYear = 2025 };
        FillPurse(this.Player);
        this.BeSafe();
    }

    protected static Account FillPurse(Player player)
    {
        var account = player.Account!;
        (account.WCoinC, account.WCoinP, account.GoblinPoints) = (1000, 1000, 1000);
        return account;
    }

    protected static Model.CashShopProduct Product(int priceSequence, ItemDefinition? kind, int price = 100, int quantity = 1) => new()
    {
        Id = Guid.NewGuid(), ProductSequence = priceSequence + 1000, PriceSequence = priceSequence, Price = price, ItemDefinition = kind, Quantity = quantity,
    };

    /// <summary>The shop is only open in a safe place.</summary>
    protected void BeSafe() => this.Player.CurrentMap!.Terrain.SafezoneMap[this.Player.Position.X, this.Player.Position.Y] = true;

    protected Model.CashShopPackage Package(int sequence, params Model.CashShopProduct[] products)
    {
        var result = new Model.CashShopPackage { Id = Guid.NewGuid(), PackageSequence = sequence, Price = 250, IsForSale = true, IsGiftable = true };
        foreach (var product in products)
        {
            result.Products.Add(product);
        }

        this.Shop.Packages.Add(result);
        return result;
    }

    /// <summary>Makes a kind of item with a number.</summary>
    protected Model.ItemDefinition Thing(byte group = 14, short number = 1, byte stack = 1)
    {
        var result = this.Kind();
        (result.Group, result.Number, result.Durability, result.IsActive) = (group, number, stack, true);
        if (!this.World.Configuration.Items.Any(x => x.Group == group && x.Number == number))
        {
            this.World.Configuration.Items.Add(result);
        }

        return result;
    }

    protected async Task<IReadOnlyList<CashShopStorageItem>> StoredAsync(Player? player = null)
        => await this.Player.PersistenceContext.GetCashShopStorageItemsAsync(((Model.Account)(player ?? this.Player).Account!).Id).ConfigureAwait(false);

    protected async Task<IReadOnlyList<CashShopCoinGrant>> ReceiptsAsync(Player? player = null)
        => await this.Player.PersistenceContext.GetCashShopCoinHistoryAsync(((Model.Account)(player ?? this.Player).Account!).Id, 0, 100).ConfigureAwait(false);

    protected async Task OpenAsync()
    {
        this.Views.TakeLog();
        await this.Actions.OpenAsync(this.Player).ConfigureAwait(false);
        Assert.That(this.Views.TakeLog(), Is.EqualTo(new[] { "shop open True" }));
    }

    /// <summary>Buys something for WCoinC, and uses it at once.</summary>
    protected async Task<string[]> BuyAndUseAsync(Model.CashShopProduct product)
    {
        this.Package(77, product);
        await this.OpenAsync().ConfigureAwait(false);
        await this.Actions.BuyAsync(this.Player, 77, product.PriceSequence, CashShopCoinType.WCoinC).ConfigureAwait(false);
        Assert.That(this.Views.TakeLog()[0], Is.EqualTo("buy Success"));
        await this.Actions.UseStorageItemAsync(this.Player, 0, product.PriceSequence).ConfigureAwait(false);
        return this.Views.TakeLog();
    }

    /// <summary>Stores the account of another player, whom gifts can reach.</summary>
    protected async Task<Player> EnterFriendAsync(string name = "Friend")
    {
        var (friend, _) = await this.EnterAsync(name).ConfigureAwait(false);
        friend.Account!.LoginName = "friend";
        friend.Account.Characters.Add(friend.SelectedCharacter!);
        this.Player.PersistenceContext.Attach(friend.Account);
        return friend;
    }
}
