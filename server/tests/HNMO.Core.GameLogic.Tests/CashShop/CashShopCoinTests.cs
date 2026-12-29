// <copyright file="CashShopCoinTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.CashShop;

using System.Reflection;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.CashShop;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for granted coins and for the ids of the plug-ins.</summary>
[TestFixture]
internal class CashShopCoinTests : CashShopTestBase
{
    /// <summary>COIN-01.</summary>
    /// <param name="current">The coins before.</param>
    /// <param name="delta">The change.</param>
    /// <param name="isApplied">Whether it's possible.</param>
    /// <param name="balance">The coins afterwards.</param>
    /// <param name="applied">What has changed.</param>
    [TestCase(500, 250, true, 750, 250)]
    [TestCase(120, -500, true, 0, -120)]
    [TestCase(2147483600, 100, false, 2147483600, 0)]
    [TestCase(2147483600, 47, true, 2147483647, 47)]
    public async Task GrantAsync(int current, int delta, bool isApplied, int balance, int applied)
    {
        foreach (var coinType in Enum.GetValues<CashShopCoinType>())
        {
            var account = new Model.Account { WCoinC = current, WCoinP = current, GoblinPoints = current };
            Assert.That(account.TryChangeCoins(coinType, delta, out var change), Is.EqualTo(isApplied));
            Assert.That((account.GetCoins(coinType), change), Is.EqualTo((balance, applied)));
            Assert.That(account.WCoinC + (long)account.WCoinP + account.GoblinPoints, Is.EqualTo((2L * current) + balance));
        }

        // The same with a grant which waits.
        this.Player.Account!.WCoinP = current;
        var grant = this.Grant(CashShopCoinType.WCoinP, delta);
        await this.OpenAsync().ConfigureAwait(false);
        await this.Actions.ShowPointsAsync(this.Player).ConfigureAwait(false);
        Assert.That(this.Views.TakeLog(), Is.EqualTo(new[] { $"coins 1000 {balance} 1000" }));
        Assert.That(grant.AppliedAt, Is.EqualTo(isApplied ? this.World.Clock.UtcNow : (DateTime?)null));
        await this.Actions.ShowPointsAsync(this.Player).ConfigureAwait(false);
        Assert.That(this.Player.Account.WCoinP, Is.EqualTo(balance));
    }

    /// <summary>The oldest grant comes first, one of an unknown type is skipped, and a purchase can use them.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task GrantsBeforePurchaseAsync()
    {
        this.Package(1, Product(10, this.Thing(), 1500));
        var late = this.Grant(CashShopCoinType.WCoinC, 700, 2);
        var early = this.Grant(CashShopCoinType.WCoinC, -5000, 1);
        var unknown = this.Grant((CashShopCoinType)7, 700);
        var more = this.Grant(CashShopCoinType.WCoinC, 900, 3);
        await this.OpenAsync().ConfigureAwait(false);
        await this.Actions.BuyAsync(this.Player, 1, 10, CashShopCoinType.WCoinC).ConfigureAwait(false);
        Assert.That(this.Views.TakeLog(), Is.EqualTo(new[] { "buy Success", "coins 100 1000 1000" }));
        Assert.That(new[] { late, early, more }.Select(x => x.AppliedAt), Is.All.Not.Null);
        Assert.That(unknown.AppliedAt, Is.Null);
        this.World.Logger.Errors.Clear();
    }

    /// <summary>If nothing was saved, the grants still wait.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task GrantsNotSavedAsync()
    {
        var provider = await this.ReplacePlayerAsync().ConfigureAwait(false);
        FillPurse(this.Player);
        this.BeSafe();
        var grants = new[] { this.Grant(CashShopCoinType.WCoinC, 5, 1), this.Grant(CashShopCoinType.WCoinC, -5000, 2) };
        await this.OpenAsync().ConfigureAwait(false);
        provider.IsFailing = true;
        await this.Actions.ShowPointsAsync(this.Player).ConfigureAwait(false);
        Assert.That(this.Views.TakeLog(), Is.EqualTo(new[] { "coins 1000 1000 1000" }));
        Assert.That(grants.Select(x => x.AppliedAt), Is.All.Null);
        provider.IsFailing = false;
        this.World.Logger.Errors.Clear();
    }

    /// <summary>Only details of the right kind are read.</summary>
    /// <param name="reason">The stored text.</param>
    /// <param name="isPurchase">If it's a purchase.</param>
    /// <param name="isBalance">If it's another change.</param>
    [TestCase(null, false, false)]
    [TestCase("Top-up", false, false)]
    [TestCase("null", false, false)]
    [TestCase("[1]", false, false)]
    [TestCase("", false, false)]
    [TestCase("{", false, false)]
    [TestCase(" {\"Kind\":\"account-balance-v1\",\"Action\":\"Reset\"}", false, false)]
    [TestCase("{\"Kind\":\"account-balance-v1\",\"Action\":\"reset\"}", false, false)]
    [TestCase("{\"Kind\":\"account-balance-v1\",\"Action\":\"5\"}", false, false)]
    [TestCase("{\"Kind\":5}", false, false)]
    [TestCase("{\"Kind\":\"cash-shop-purchase-v1\",\"NameEn\":\"A\",\"NameVi\":\"B\"}", true, false)]
    [TestCase("{\"Kind\":\"account-balance-v1\",\"NameEn\":\"A\",\"NameVi\":\"B\"}", false, false)]
    [TestCase("{\"Kind\":\"account-balance-v1\",\"Action\":\"Reset\"}", false, true)]
    [TestCase("{\"Kind\":\"account-balance-v2\",\"Action\":\"Reset\"}", false, false)]
    public void Details(string? reason, bool isPurchase, bool isBalance)
        => Assert.That((CashShopPurchaseReceipt.Read(reason) is not null, CashShopBalanceReceipt.Read(reason) is not null), Is.EqualTo((isPurchase, isBalance)));

    /// <summary>Texts which are too long aren't read.</summary>
    /// <param name="length">The length of the text.</param>
    /// <param name="isRead">Whether it's read.</param>
    [TestCase(16384, true)]
    [TestCase(16385, false)]
    public void LongDetails(int length, bool isRead)
    {
        const string Start = "{\"Kind\":\"account-balance-v1\",\"Action\":\"Reset\"";
        Assert.That(CashShopBalanceReceipt.Read(Start + new string(' ', length - Start.Length - 1) + "}") is not null, Is.EqualTo(isRead));
    }

    /// <summary>The receipts which other features and hosts write by themselves.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OwnReceiptsAsync()
    {
        var context = this.Player.PersistenceContext;
        var account = this.Player.Account!;
        var id = ((Model.Account)account).Id;
        var coins = (account.WCoinC, account.WCoinP, account.GoblinPoints);
        var receipt = CashShopBalanceReceipt.Record(context, account, CashShopCoinType.WCoinP, -7, CashShopBalanceReason.Escrow, "Other")!;
        Assert.That((receipt.AccountId, receipt.CoinType, receipt.Amount, receipt.GrantedBy), Is.EqualTo((id, CashShopCoinType.WCoinP, -7, (string?)null)));
        Assert.That(receipt.Reference, Does.Match("^balance:[0-9a-f]{32}$"));
        Assert.That(receipt.Reason, Is.EqualTo("{\"Kind\":\"account-balance-v1\",\"Action\":\"Escrow\",\"OtherCharacter\":\"Other\"}"));
        Assert.That(receipt.AppliedAt, Is.EqualTo(receipt.CreatedAt).And.EqualTo(DateTime.UtcNow).Within(TimeSpan.FromMinutes(1)));
        Assert.That((account.WCoinC, account.WCoinP, account.GoblinPoints), Is.EqualTo(coins));
        Assert.That(CashShopBalanceReceipt.Record(context, account, CashShopCoinType.WCoinP, 0, CashShopBalanceReason.Escrow), Is.Null);
        Assert.That(() => CashShopBalanceReceipt.Record(context, account, (CashShopCoinType)9, 1, CashShopBalanceReason.Escrow), Throws.InstanceOf<ArgumentException>());
        Assert.That(() => CashShopBalanceReceipt.Record(context, account, CashShopCoinType.WCoinP, 1, (CashShopBalanceReason)99), Throws.InstanceOf<ArgumentException>());
        await CashShopBalanceReceipt.RemoveAsync(context, null).ConfigureAwait(false);
        await CashShopBalanceReceipt.RemoveAsync(context, receipt).ConfigureAwait(false);
        await context.SaveChangesAsync().ConfigureAwait(false);
        Assert.That(await context.GetCashShopCoinHistoryAsync(id, 0, 10).ConfigureAwait(false), Is.Empty);

        var package = new Model.CashShopPackage { Id = Guid.NewGuid(), Name = "Box", CoinType = CashShopCoinType.GoblinPoints };
        var purchase = CashShopPurchaseReceipt.Create(context, account, package, 30, null);
        Assert.That((purchase.AccountId, purchase.CoinType, purchase.Amount), Is.EqualTo((id, CashShopCoinType.GoblinPoints, -30)));
        Assert.That(purchase.Reference, Does.Match("^cashshop:[0-9a-f]{32}$"));
        Assert.That(CashShopPurchaseReceipt.Read(purchase.Reason), Is.EqualTo(new CashShopPurchaseDetails("cash-shop-purchase-v1", "Box", "Box", null)));
        Assert.That(() => CashShopPurchaseReceipt.Create(context, account, package, -1, null), Throws.InstanceOf<ArgumentException>());
    }

    /// <summary>A price is only taken as a whole.</summary>
    /// <param name="price">The price.</param>
    /// <param name="isPaid">Whether it's taken.</param>
    [TestCase(0, true)]
    [TestCase(100, true)]
    [TestCase(101, false)]
    [TestCase(-1, false)]
    public void Pay(int price, bool isPaid)
    {
        var account = new Model.Account { WCoinC = 100 };
        Assert.That(account.TryPay(CashShopCoinType.WCoinC, price), Is.EqualTo(isPaid));
        Assert.That(account.WCoinC, Is.EqualTo(isPaid ? 100 - price : 100));
        Assert.That(account.TryChangeCoins((CashShopCoinType)9, 1, out _), Is.False);
    }

    /// <summary>The plug-ins have the ids of the contract, and only the points for play time are switched off at first.</summary>
    /// <param name="type">The plug-in.</param>
    /// <param name="id">Its id.</param>
    [TestCase(typeof(CashShopFeaturePlugIn), "8F5E4988-DB22-4313-BDBD-09A680AD92F8")]
    [TestCase(typeof(CashShopVersionPlugIn), "F93615F5-7924-4CA3-833F-A9040991C4B2")]
    [TestCase(typeof(GoblinPointsForPlayTimePlugIn), "29A6D015-A94B-4F96-A638-6134DDC9ED0C")]
    [TestCase(typeof(InventoryExtensionDeliveryPlugIn), "B53546ED-BF6D-43EE-9F51-E8663B4E663D")]
    [TestCase(typeof(VaultExtensionDeliveryPlugIn), "1F7F1A32-63DE-429D-96A5-2EEB1B0F2B5B")]
    [TestCase(typeof(SummonerCharacterCardDeliveryPlugIn), "17CF1AEA-92FE-468E-ABBA-A08A4710BC99")]
    [TestCase(typeof(RageFighterCharacterCardDeliveryPlugIn), "AAFBDBF5-82EE-48B3-8A73-882926519409")]
    public void PlugInIds(Type type, string id)
    {
        Assert.That(type.GUID, Is.EqualTo(Guid.Parse(id)));
        Assert.That(type.GetCustomAttribute<PlugInAttribute>(), Is.Not.Null);
        Assert.That(type.IsAssignableTo(typeof(IDisabledByDefault)), Is.EqualTo(type == typeof(GoblinPointsForPlayTimePlugIn)));
    }

    /// <summary>The settings which the specification gives.</summary>
    [Test]
    public void DefaultSettings()
    {
        var shop = (CashShopSettings)new CashShopFeaturePlugIn().CreateDefaultConfig();
        Assert.That((shop.IsGiftingEnabled, shop.CanGiftToOwnAccount, shop.MaximumStorageItems), Is.EqualTo((true, true, 0)));
        var bag = (InventoryExtensionDeliveryConfiguration)new InventoryExtensionDeliveryPlugIn().CreateDefaultConfig();
        Assert.That(bag.MaximumExtensions, Is.EqualTo(4));
        var time = (GoblinPointsForPlayTimeConfiguration)new GoblinPointsForPlayTimePlugIn().CreateDefaultConfig();
        Assert.That((time.Interval, time.Points, time.MinimumLevel, time.IncludeOfflineLeveling), Is.EqualTo((TimeSpan.FromHours(1), 10, 0, false)));
        Assert.That(Enum.GetNames<CashShopBalanceReason>(), Is.EqualTo(new[]
        {
            "ExtraVault", "MarketPurchase", "MarketSale", "PlayerStorePurchase", "PlayerStoreSale", "Reset", "Relife", "ClearStats", "ClearMaster",
            "PlayTime", "StackUnlock", "MarketAccess", "Escrow", "CashShopPurchase", "VipRefund", "PackageBonus",
        }));
    }

    private CashShopCoinGrant Grant(CashShopCoinType coinType, int amount, int minute = 0)
    {
        var result = this.Player.PersistenceContext.CreateNew<CashShopCoinGrant>();
        (result.AccountId, result.CoinType, result.Amount, result.CreatedAt) = (((Model.Account)this.Player.Account!).Id, coinType, amount, new DateTime(2026, 1, 1, 0, minute, 0, DateTimeKind.Utc));
        return result;
    }
}
