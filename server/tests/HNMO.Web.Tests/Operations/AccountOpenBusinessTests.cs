// <copyright file="AccountOpenBusinessTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Operations;

using System.IO;
using System.Text.Json;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.Escrow;
using HNMO.GameLogic.PlugIns.ItemMarket;
using HNMO.GameLogic.PlugIns.Vip;
using HNMO.Interfaces;
using HNMO.Web.AdminPanel.Operations;

/// <summary>What stops the final deletion of an account, because somebody else or the host still waits for it.</summary>
[TestFixture]
[NonParallelizable]
public sealed class AccountOpenBusinessTests
{
    private const string Login = "Seller1";

    private static readonly DateTime Now = new(2026, 12, 25, 2, 0, 0, DateTimeKind.Utc);

    private string _folder = null!;
    private string? _hostMode;

    private string StateFile => Path.Combine(this._folder, HnmoStateStore.StateFileName);

    /// <summary>Makes an empty save folder of the Shared Host.</summary>
    [SetUp]
    public void SetUp()
    {
        this._hostMode = Environment.GetEnvironmentVariable(HnmoHostModeParser.EnvironmentVariableName);
        Environment.SetEnvironmentVariable(HnmoHostModeParser.EnvironmentVariableName, "shared");
        this._folder = Directory.CreateTempSubdirectory("hnmo-open-business-").FullName;
    }

    /// <summary>Removes the folder.</summary>
    [TearDown]
    public void TearDown()
    {
        Environment.SetEnvironmentVariable(HnmoHostModeParser.EnvironmentVariableName, this._hostMode);
        Directory.Delete(this._folder, recursive: true);
    }

    /// <summary>Contracts stop it while they run, and afterwards while real money of them is on its way.</summary>
    /// <param name="status">The status.</param>
    /// <param name="payout">The state of the payout of real money.</param>
    /// <param name="isOpen">Whether it stops the deletion.</param>
    [TestCase(EscrowContractStatus.Open, "None", true)]
    [TestCase(EscrowContractStatus.Frozen, "None", true)]
    [TestCase(EscrowContractStatus.ReservedForPayment, "None", true)]
    [TestCase(EscrowContractStatus.BuyerMarkedPaid, "None", true)]
    [TestCase(EscrowContractStatus.Disputed, "None", true)]
    [TestCase(EscrowContractStatus.Completed, "Queued", true)]
    [TestCase(EscrowContractStatus.Cancelled, "RefundOwed", true)]
    [TestCase(EscrowContractStatus.Completed, "Paid", false)]
    [TestCase(EscrowContractStatus.Cancelled, "Refunded", false)]
    [TestCase(EscrowContractStatus.Expired, "None", false)]
    public void Contracts(EscrowContractStatus status, string payout, bool isOpen)
    {
        foreach (var isSeller in new[] { true, false })
        {
            var contract = new EscrowContract { Status = status, HostVnd = new() { PayoutStatus = payout } };
            contract.SellerLogin = isSeller ? "seller1" : "other";
            contract.AcceptedByLogin = isSeller ? "other" : "seller1";
            this.Write(HnmoSeasonInstance.SeasonNine, "escrow", new EscrowStoreData { Contracts = [contract] });
            Assert.That(this.Find(), Is.EqualTo(isOpen ? ((AccountOpenBusiness.Kind, string?)?)(AccountOpenBusiness.Kind.Escrow, HnmoSeasonInstance.SeasonNine) : null));
            Assert.That(AccountOpenBusiness.Find("nobody", Now, this.StateFile), Is.Null);
        }
    }

    /// <summary>Money which came too late stops it until it is sent back.</summary>
    [Test]
    public void LatePayments()
    {
        var payment = new EscrowLatePayment { BuyerLogin = Login };
        var data = new EscrowStoreData { Contracts = [new EscrowContract { Status = EscrowContractStatus.Expired, SellerLogin = "other", LatePayments = [payment] }] };
        this.Write(HnmoSeasonInstance.Arena, "escrow", data);
        Assert.That(this.Find()?.Kind, Is.EqualTo(AccountOpenBusiness.Kind.Escrow));

        payment.RefundedAtUtc = Now;
        this.Write(HnmoSeasonInstance.Arena, "escrow", data);
        Assert.That(this.Find(), Is.Null);
    }

    /// <summary>Payouts of trade credit stop it until they are paid or refused.</summary>
    [Test]
    public void CashOuts()
    {
        var request = new TradeCreditCashOutRequest { AccountLogin = Login };
        var data = new EscrowStoreData { TradeCreditCashOuts = [request] };
        this.Write(HnmoSeasonInstance.SeasonSix, "escrow", data);
        Assert.That(this.Find(), Is.EqualTo((AccountOpenBusiness.Kind.CashOut, HnmoSeasonInstance.SeasonSix)));

        request.RefusedAtUtc = Now;
        this.Write(HnmoSeasonInstance.SeasonSix, "escrow", data);
        Assert.That(this.Find(), Is.Null);
    }

    /// <summary>Trade credit stops it, bought or earned; an empty account doesn't.</summary>
    /// <param name="bought">The bought units.</param>
    /// <param name="earned">The units earned with a sale.</param>
    /// <param name="locked">The units held for a payout.</param>
    /// <param name="isOpen">Whether it stops the deletion.</param>
    [TestCase(1, 0, 0, true)]
    [TestCase(0, 1, 0, true)]
    [TestCase(0, 0, 1, true)]
    [TestCase(0, 0, 0, false)]
    public void TradeCredit(long bought, long earned, long locked, bool isOpen)
    {
        var account = new TradeCreditAccountState { LoginName = Login, GeneralUnits = bought, LockedCashOutUnits = locked, ProceedLots = [new() { RemainingUnits = earned }] };
        this.Write(HnmoSeasonInstance.SeasonNine, "escrow", new EscrowStoreData { TradeCreditAccounts = { [Login] = account } });
        Assert.That(this.Find()?.Kind, Is.EqualTo(isOpen ? AccountOpenBusiness.Kind.TradeCredit : (AccountOpenBusiness.Kind?)null));
        Assert.That(AccountOpenBusiness.Find("other", Now, this.StateFile), Is.Null);
    }

    /// <summary>Everything on the market which somebody else can wait for stops it; what nobody collected doesn't.</summary>
    /// <param name="what">What is there.</param>
    /// <param name="isOpen">Whether it stops the deletion.</param>
    [TestCase("listing", true)]
    [TestCase("buying", true)]
    [TestCase("selling", true)]
    [TestCase("payout", true)]
    [TestCase("alert", true)]
    [TestCase("settled alert", false)]
    [TestCase("uncollected", false)]
    public void Market(string what, bool isOpen)
    {
        var listing = new MarketListing { SellerLogin = Login };
        this.Write(HnmoSeasonInstance.Classic, "itemMarket", what switch
        {
            "listing" => new MarketStoreData { Listings = [listing] },
            "buying" => new MarketStoreData { PendingPurchases = [new MarketPendingPurchase { BuyerLogin = Login }] },
            "selling" => new MarketStoreData { PendingPurchases = [new MarketPendingPurchase { BuyerLogin = "other", Listing = listing }] },
            "payout" => new MarketStoreData { PendingCoinPayouts = [new MarketPendingCoinPayout { SellerLogin = Login }] },
            "alert" => new MarketStoreData { BoundAlerts = [new MarketBoundAlert { BuyerLogin = Login }] },
            "settled alert" => new MarketStoreData { BoundAlerts = [new MarketBoundAlert { BuyerLogin = Login, SettledAtUtc = Now }] },
            _ => new MarketStoreData { PendingZen = [new MarketPendingZen { SellerLogin = Login, NetZen = 1 }] },
        });

        Assert.That(this.Find(), Is.EqualTo(isOpen ? ((AccountOpenBusiness.Kind, string?)?)(AccountOpenBusiness.Kind.Market, HnmoSeasonInstance.Classic) : null));
    }

    /// <summary>A VIP purchase stops it until it is paid or refused.</summary>
    [Test]
    public void VipPurchases()
    {
        var id = Guid.NewGuid();
        var plan = new VipPurchasePlan(Login, 1, 30, 100, default, Now, null, Now.AddDays(30));
        var state = new VipState { WalletIntents = { [id] = new VipWalletIntent(Guid.NewGuid(), id, plan, null!, 0, 0, "a", "b", []) } };
        this.Write(HnmoSeasonInstance.SeasonSix, "vip", state, camelCase: true);
        Assert.That(this.Find()?.Kind, Is.EqualTo(AccountOpenBusiness.Kind.Vip));

        state.Payments[id] = plan;
        this.Write(HnmoSeasonInstance.SeasonSix, "vip", state, camelCase: true);
        Assert.That(this.Find(), Is.Null);
    }

    /// <summary>Top-ups are in the file of the Shared Host.</summary>
    [Test]
    public void TopUps()
    {
        this.Write(null, "bankTopUps", new[] { new BankTopUpPending { Login = Login, ExpiresUtc = Now.AddHours(1) } });
        Assert.That(this.Find(), Is.EqualTo(((AccountOpenBusiness.Kind, string?)?)(AccountOpenBusiness.Kind.TopUp, null)));
        this.Write(null, "bankTopUps", new[] { new BankTopUpPending { Login = Login, ExpiresUtc = Now.AddHours(-1) } });
        Assert.That(this.Find(), Is.Null);
        this.Write(null, "bankTopUpParked", new[] { new BankTopUpParkedTransfer { SuggestedLogin = Login } });
        Assert.That(this.Find()?.Kind, Is.EqualTo(AccountOpenBusiness.Kind.TopUp));
    }

    /// <summary>A file which can't be read stops it.</summary>
    [Test]
    public void DamagedFile()
    {
        this.Write(HnmoSeasonInstance.Classic, "itemMarket", new MarketStoreData());
        File.WriteAllText(this.PathOf(HnmoSeasonInstance.Classic), "{\"sections\":");
        Assert.That(this.Find()?.Kind, Is.EqualTo(AccountOpenBusiness.Kind.Unreadable));
        this.Write(HnmoSeasonInstance.Classic, "itemMarket", new[] { 1 });
        Assert.That(this.Find()?.Kind, Is.EqualTo(AccountOpenBusiness.Kind.Unreadable));
    }

    private (AccountOpenBusiness.Kind Kind, string? Season)? Find() => AccountOpenBusiness.Find(Login, Now, this.StateFile);

    private string PathOf(string? season) => season is null ? HnmoStateStore.ResolveSharedStateFilePath(this.StateFile)! : HnmoStateStore.ResolveRealmStateFilePath(this.StateFile, season)!;

    private void Write(string? season, string section, object data, bool camelCase = false)
    {
        var path = this.PathOf(season);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var options = new JsonSerializerOptions { PropertyNamingPolicy = camelCase ? JsonNamingPolicy.CamelCase : null };
        File.WriteAllText(path, JsonSerializer.Serialize(new { sections = new Dictionary<string, object> { [section] = data } }, options));
    }
}
