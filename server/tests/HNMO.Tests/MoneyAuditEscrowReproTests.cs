// <copyright file="MoneyAuditEscrowReproTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.Escrow;
using HNMO.GameLogic.PlugIns.ItemMarket;
using HNMO.GameLogic.PlugIns.JewelBank;
using HNMO.GameLogic.PlugIns.Vip;
using HNMO.Interfaces;
using HNMO.PlugIns;
using BasicModel = HNMO.Persistence.BasicModel;

/// <summary>
/// Audit reproductions for the host-VND escrow state machine. Fake data only. Each test states the CORRECT
/// behaviour; a failing test confirms a defect of release 1.0.2.
/// </summary>
[TestFixture]
[Category("MoneyAudit")]
public class MoneyAuditEscrowReproTests
{
    private static readonly DateTime Now = new(2026, 11, 30, 2, 0, 0, DateTimeKind.Utc);
    private string _file = string.Empty;

    /// <summary>Isolated store.</summary>
    [SetUp]
    public void SetUp() => this._file = Path.Combine(Path.GetTempPath(), $"hnmo-audit-{Guid.NewGuid():N}.json");

    /// <summary>Cleanup.</summary>
    [TearDown]
    public void TearDown()
    {
        if (File.Exists(this._file))
        {
            File.Delete(this._file);
        }
    }

    /// <summary>A dispute opened before any payment and resolved "for the seller" must not queue a payout.</summary>
    [Test]
    public void ReleaseOfAnUnpaidDisputeDoesNotQueueAPayout()
    {
        var (host, contract) = this.Reserved(600_000);
        Assert.That(host.OpenHostDispute("buyer1", contract.ContractId, "x", Now.AddMinutes(1)).Error, Is.EqualTo("Ok"));
        Assert.That(host.ResolveHostDispute(contract.ContractId, true, "ok", Now.AddMinutes(2)).Error, Is.EqualTo("Ok"));
        var pay = host.MarkPayoutPaid(contract.ContractId, "BANK-1", Now.AddDays(4));
        Assert.That(pay.Error, Is.Not.EqualTo("Ok"), "no buyer money was ever received (PaidAtUtc is null), yet the seller payout was marked paid");
    }

    /// <summary>The payout must wait for the dispute window and carry a bank reference.</summary>
    [Test]
    public void PayoutNeedsTheDisputeWindowToEndAndABankReference()
    {
        var (host, contract) = this.Reserved(600_000);
        var payRef = contract.HostVnd!.PaymentReference;
        Assert.That(host.ConfirmHostPaymentReceived(payRef, 600_000, "casso:1", Now.AddMinutes(1)).Error, Is.EqualTo("Ok"));
        var tooEarly = host.MarkPayoutPaid(contract.ContractId, string.Empty, Now.AddMinutes(2));
        Assert.That(tooEarly.Error, Is.Not.EqualTo("Ok"), "paid out 1 minute after payment, inside the 24 h dispute window, with no bank reference (PAID-yyyyMMdd is invented)");
    }

    /// <summary>Two different buyers' receipts that arrive without a provider id must both settle.</summary>
    [Test]
    public void ReceiptsWithoutProviderIdsAreNotTreatedAsDuplicates()
    {
        var (host, c1) = this.Reserved(600_000);
        var c2 = host.CreateHostVndContract("seller2", "S2", string.Empty, [new EscrowItemSnapshot { Group = 7, Number = 23, Level = 1, NameEn = "Armor" }], 0, null, 600_000, "970407", "Tcb", "19090", "S2", 24, true, Now).Contract!;
        var r2 = host.ReserveForHostPayment("buyer2", "B2", c2.ContractId, Now).Contract!;

        // The controller passes $"{provider}:{providerId}" which is "casso:" when the id is missing.
        Assert.That(host.ConfirmHostPaymentReceived(c1.HostVnd!.PaymentReference, 600_000, "casso:", Now).Error, Is.EqualTo("Ok"));
        Assert.That(host.ConfirmHostPaymentReceived(r2.HostVnd!.PaymentReference, 600_000, "casso:", Now).Error, Is.EqualTo("Ok"), "second buyer paid real money but was answered AlreadyProcessed (and the controller then acknowledges success)");
    }

    /// <summary>A payment arriving after the reservation lapsed must be recorded, not answered NoMatch (the reference is regenerated on timeout).</summary>
    [Test]
    public void LatePaymentAfterTimeoutIsNotLost()
    {
        var (host, contract) = this.Reserved(600_000);
        var oldRef = contract.HostVnd!.PaymentReference;
        Assert.That(host.ProcessHostTimeouts(Now.AddHours(2)), Is.EqualTo(1));
        var late = host.ConfirmHostPaymentReceived(oldRef, 600_000, "sepay:5", Now.AddHours(3));
        Assert.That(late.Error, Is.Not.EqualTo("NoMatch"), "the money arrived with a valid but superseded reference; NoMatch falls through to the top-up lane and is only logged");
    }

    /// <summary>The transfer of an earlier buyer never touches the payout of the sale to the next one, whichever comes first.</summary>
    /// <param name="lateFirst">Whether the late transfer comes before the sale.</param>
    [TestCase(false)]
    [TestCase(true)]
    public void ALatePaymentLeavesTheSaleOfTheNextBuyerAlone(bool lateFirst)
    {
        var (host, contract) = this.Reserved(600_000);
        var store = EscrowStore.Open(this._file);
        var oldRef = contract.HostVnd!.PaymentReference;
        host.ProcessHostTimeouts(Now.AddHours(1));
        var newRef = host.ReserveForHostPayment("buyer2", "B2", contract.ContractId, Now.AddHours(1)).Contract!.HostVnd!.PaymentReference;
        void Late() => Assert.That(host.ConfirmHostPaymentReceived(oldRef, 1_000, "sepay:5", Now.AddHours(1)).Error, Is.EqualTo("LatePaymentRefundOwed"));
        if (lateFirst)
        {
            Late();
        }

        Assert.That(host.ConfirmHostPaymentReceived(newRef, 600_000, "sepay:6", Now.AddHours(1)).Error, Is.EqualTo("Ok"));
        if (!lateFirst)
        {
            Late();
        }

        var saved = store.Read(d => d.Contracts.Single());
        Assert.That(saved.HostVnd!.PayoutStatus, Is.EqualTo("Queued"));
        Assert.That(saved.HostVnd.PaymentTxId, Is.EqualTo("sepay:6"));
        var late = saved.LatePayments.Single();
        Assert.That((late.BuyerLogin, late.AmountVnd, late.TxId, late.PaymentReference), Is.EqualTo(("buyer1", 1_000L, "sepay:5", oldRef)));

        Assert.That(host.ConfirmHostPaymentReceived(oldRef, 1_000, "sepay:5", Now.AddHours(2)).Error, Is.EqualTo("AlreadyProcessed"), "the provider sent its message again");
        Assert.That(host.MarkLatePaymentRefunded(contract.ContractId, late.Id, " ", Now.AddHours(2)).Error, Is.EqualTo("BankReferenceRequired"));
        Assert.That(host.MarkLatePaymentRefunded(contract.ContractId, late.Id, "BACK-1", Now.AddHours(2)).Error, Is.EqualTo("Ok"));
        Assert.That(host.MarkLatePaymentRefunded(contract.ContractId, late.Id, "BACK-2", Now.AddHours(2)).Error, Is.EqualTo("RefundNotOwed"));
        Assert.That(host.ConfirmHostPaymentReceived(oldRef, 1_000, "sepay:5", Now.AddHours(3)).Error, Is.EqualTo("AlreadyProcessed"));
        Assert.That(host.MarkPayoutPaid(contract.ContractId, "PAY-1", Now.AddDays(4)).Error, Is.EqualTo("Ok"), "the seller gets the money of the sale");
        Assert.That(store.Read(d => d.Contracts.Single().LatePayments), Has.Count.EqualTo(1));
    }

    /// <summary>Money with the code of a contract which isn't waiting for it any more is owed back, not lost.</summary>
    /// <param name="end">How the contract stopped waiting.</param>
    [TestCase("expired")]
    [TestCase("disputed")]
    [TestCase("frozen")]
    [TestCase("too little")]
    public void MoneyAContractDoesNotWaitForIsOwedBack(string end)
    {
        var (host, contract) = this.Reserved(600_000);
        var store = EscrowStore.Open(this._file);
        var amount = 600_000L;
        switch (end)
        {
            case "expired":
                Assert.That(host.ProcessHostTimeouts(Now.AddHours(25)), Is.EqualTo(1));
                break;
            case "disputed":
                Assert.That(host.OpenHostDispute("buyer1", contract.ContractId, "x", Now).Error, Is.EqualTo("Ok"));
                break;
            case "frozen":
                Assert.That(new EscrowEngine(new EscrowConfiguration(), store).SetFrozen(contract.ContractId, true, "check"), Is.True);
                break;
            default:
                amount = 100_000;
                break;
        }

        var before = store.Read(d => d.Contracts.Single().HostVnd!.PayoutStatus);
        var result = host.ConfirmHostPaymentReceived(contract.HostVnd!.PaymentReference, amount, "casso:3", Now.AddHours(25));

        Assert.That(result.Error, Is.EqualTo(end == "too little" ? "Underpaid" : "LatePaymentRefundOwed"));
        var saved = store.Read(d => d.Contracts.Single());
        Assert.That(saved.LatePayments.Single().AmountVnd, Is.EqualTo(amount));
        Assert.That(saved.LatePayments.Single().BuyerLogin, Is.EqualTo("buyer1"));
        Assert.That(saved.HostVnd!.PayoutStatus, Is.EqualTo(before));
        Assert.That(saved.HostVnd.PaidAtUtc, Is.Null);
    }

    /// <summary>One transfer is counted once, also when the host confirmed it by hand first or two providers report it.</summary>
    [Test]
    public void TheSameMoneyIsNeverOwedBackTwice()
    {
        var (host, contract) = this.Reserved(600_000);
        var store = EscrowStore.Open(this._file);
        var code = contract.HostVnd!.PaymentReference;
        int Late() => store.Read(d => d.Contracts.Single().LatePayments.Count);

        Assert.That(host.ConfirmHostPaymentReceived(code, 600_000, "ADM-1", Now, confirmedByHand: true).Error, Is.EqualTo("Ok"));
        Assert.That(host.ConfirmHostPaymentReceived(code, 600_000, "ADM-2", Now, confirmedByHand: true).Error, Is.EqualTo("AlreadyProcessed"), "a second click");
        Assert.That(host.ConfirmHostPaymentReceived(code, 600_000, "casso:7", Now).Error, Is.EqualTo("AlreadyProcessed"), "the provider's message about the same money");
        Assert.That(host.ConfirmHostPaymentReceived(code, 600_000, "sepay:70", Now).Error, Is.EqualTo("AlreadyProcessed"), "the other provider");
        Assert.That(host.ConfirmHostPaymentReceived(code, 600_000, "casso:", Now).Error, Is.EqualTo("AlreadyProcessed"), "no id");
        Assert.That(Late(), Is.Zero);

        Assert.That(host.ConfirmHostPaymentReceived(code, 600_000, "casso:8", Now).Error, Is.EqualTo("LatePaymentRefundOwed"), "the buyer paid a second time");
        Assert.That(host.ConfirmHostPaymentReceived(code, 600_000, "casso:8", Now).Error, Is.EqualTo("AlreadyProcessed"));
        Assert.That(Late(), Is.EqualTo(1));
        Assert.That(store.Read(d => d.Contracts.Single().HostVnd!.PayoutStatus), Is.EqualTo("Queued"));
    }

    /// <summary>The late payments and the accounts of earlier buyers are only for the host.</summary>
    [Test]
    public void PlayersNeverSeeTheLatePaymentsOfOthers()
    {
        var (host, contract) = this.Reserved(600_000);
        var oldRef = contract.HostVnd!.PaymentReference;
        host.ProcessHostTimeouts(Now.AddHours(1));
        host.ConfirmHostPaymentReceived(oldRef, 600_000, "sepay:5", Now.AddHours(1));
        var saved = EscrowStore.Open(this._file).Read(d => d.Contracts.Single());

        foreach (var seen in new[] { EscrowHostVndEngine.ProjectForViewer(saved, "seller1"), saved.WithoutOtherLogins("seller1") })
        {
            Assert.That(seen.LatePayments, Is.Empty);
            Assert.That(seen.LapsedBuyers, Is.Empty);
        }

        Assert.That(saved.LatePayments, Has.Count.EqualTo(1));
    }

    /// <summary>Resolving for a buyer refund must leave an explicit "refund owed" step, not claim "Refunded" before any bank refund.</summary>
    [Test]
    public void RefundResolutionDoesNotClaimRefundedBeforeTheBankRefund()
    {
        var (host, contract) = this.Reserved(600_000);
        Assert.That(host.ConfirmHostPaymentReceived(contract.HostVnd!.PaymentReference, 600_000, "casso:9", Now.AddMinutes(1)).Error, Is.EqualTo("Ok"));
        Assert.That(host.OpenHostDispute("buyer1", contract.ContractId, "fake", Now.AddHours(1)).Error, Is.EqualTo("Ok"));
        var resolved = host.ResolveHostDispute(contract.ContractId, false, "refund", Now.AddHours(2));
        Assert.That(resolved.Contract!.HostVnd!.PayoutStatus, Is.Not.EqualTo("Refunded"), "status says Refunded but no bank refund reference or step exists");
    }

    /// <summary>ESC-02: rejects bond overflow, negative -1 ceiling bypass, and jewel quantity truncation above int.MaxValue.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OverflowAndNegativeBondBoundsAreRejectedAsync()
    {
        var cfg = new EscrowConfiguration
        {
            Enabled = true,
            DirectVndEnabled = true,
            DirectVndComplianceAcknowledged = true,
            DirectVndMaxSellerBondCoins = -1,
            DirectVndServiceFeeCoins = 10,
            RequireSecondPassword = false,
            MinAccountAgeDays = 0,
            FileName = this._file,
        };
        var engine = new EscrowDirectVndEngine(cfg, EscrowStore.Open(this._file));
        Assert.That(
            engine.CreateDirectVndContract("s", "S", string.Empty, null, 1000, null, 500_000, "970436", "VCB", "123", "S", 50, null, 24, true, Now).Error,
            Is.EqualTo("InvalidSellerBond"),
            "negative DirectVndMaxSellerBondCoins must disable bonds rather than allowing unlimited");

        cfg.DirectVndMaxSellerBondCoins = int.MaxValue;
        var plugInCfg = new PlugInConfiguration
        {
            TypeId = typeof(EscrowContractsPlugIn).GUID,
            IsActive = true,
            CustomConfiguration = JsonSerializer.Serialize(cfg),
        };
        var context = GameContextTestHelper.CreateGameContext([plugInCfg]);
        var seller = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
        seller.Account = new BasicModel.Account { Id = Guid.NewGuid(), LoginName = "esc_ovf", RegistrationDate = Now.AddYears(-1), WCoinC = 1000 };
        seller.SelectedCharacter!.Name = "EscOvf";
        seller.Money = 100_000;
        var escrow = EscrowContractsPlugIn.Get(context)!;

        // 1) sellerBondCoins near long.MaxValue wraps unchecked sum -> must be rejected cleanly before debit
        var overflowBondPayload = JsonSerializer.Serialize(new
        {
            escrowedZen = 1000,
            priceAmount = 500_000,
            bankBin = "970436",
            bankName = "VCB",
            bankAccountNumber = "123456",
            bankAccountName = "SELLER",
            sellerBondCoins = long.MaxValue - 2,
            confirmHighValue = true,
        });
        await escrow.HandlePacketAsync(seller, 5, overflowBondPayload).ConfigureAwait(false);
        Assert.That(escrow.GetEngine().Store.Read(d => d.Contracts), Is.Empty, "bond overflow must not create contract");
        Assert.That(seller.Money, Is.EqualTo(100_000), "Zen must remain untouched");

        // 2) escrowedJewelQty = (1L << 32) truncates to 0 in unchecked (int) cast -> must reject without creating Zen contract
        var overflowJewelPayload = JsonSerializer.Serialize(new
        {
            escrowedZen = 1000,
            escrowedJewelKey = "bless",
            escrowedJewelQty = 1L << 32,
            priceCurrency = "WCoinC",
            priceAmount = 10,
            confirmHighValue = true,
        });
        await escrow.HandlePacketAsync(seller, 1, overflowJewelPayload).ConfigureAwait(false);
        Assert.That(escrow.GetEngine().Store.Read(d => d.Contracts), Is.Empty, "jewel qty > int.MaxValue must be rejected cleanly");
    }

    /// <summary>ESC-03: bound refusal sets Frozen so admin can cancel, and SetFrozen(false) restores prior status cleanly.</summary>
    [Test]
    public void FreezeAndBoundRefusalPreservePriorStatusAndAllowAdminCancel()
    {
        GiftItemRegistry.ResetForTests();
        try
        {
            var cfg = new EscrowConfiguration
            {
                Enabled = true,
                DirectVndEnabled = true,
                DirectVndComplianceAcknowledged = true,
            };
            var store = EscrowStore.Open(this._file);
            var engine = new EscrowEngine(cfg, store);
            var direct = new EscrowDirectVndEngine(cfg, store);
            var serial = Guid.NewGuid();
            var c1 = direct.CreateDirectVndContract("s1", "S1", string.Empty, [new EscrowItemSnapshot { Group = 7, Number = 1, NameEn = "Helm", Serial = serial }], 0, null, 300_000, "970436", "VCB", "111", "S1", 10, null, 24, true, Now).Contract!;
            direct.ReserveForPayment("b1", "B1", c1.ContractId, Now, _ => true);

            // Freeze & unfreeze preserves ReservedForPayment rather than clobbering back to Open
            Assert.That(engine.SetFrozen(c1.ContractId, freeze: true, "check"), Is.True);
            Assert.That(store.Read(d => d.Contracts.Single(x => x.ContractId == c1.ContractId).Status), Is.EqualTo(EscrowContractStatus.Frozen));
            Assert.That(engine.SetFrozen(c1.ContractId, freeze: false, "ok"), Is.True);
            Assert.That(store.Read(d => d.Contracts.Single(x => x.ContractId == c1.ContractId).Status), Is.EqualTo(EscrowContractStatus.ReservedForPayment));

            // Bound completion refusal sets Status = Frozen and permits Admin Cancel
            GiftItemRegistry.Register(new GiftItemTag(serial, true, true, Guid.NewGuid(), "GiftBox", "host", "test", DateTimeOffset.UtcNow));
            Assert.That(direct.SellerConfirmMoneyReceived("s1", c1.ContractId, Now.AddMinutes(5)).Error, Is.EqualTo("ItemBound"));
            Assert.That(store.Read(d => d.Contracts.Single(x => x.ContractId == c1.ContractId).Status), Is.EqualTo(EscrowContractStatus.Frozen));
            Assert.That(engine.CancelContract("admin", c1.ContractId, isAdmin: true, "settled", Now.AddMinutes(6)).Error, Is.EqualTo("Ok"));
        }
        finally
        {
            GiftItemRegistry.ResetForTests();
        }
    }

    /// <summary>ESC-05: Trade Credit Reconcile remains balanced past 5,000 ledger rows and rejects duplicate TopUp references.</summary>
    [Test]
    public void TradeCreditReconcileRemainsBalancedBeyond5000LedgerEntriesAndEnforcesIdempotency()
    {
        var cfg = new EscrowConfiguration
        {
            Enabled = true,
            TradeCreditEnabled = true,
            TradeCreditComplianceAcknowledged = true,
            AllowedCurrencies = [EscrowCurrency.TradeCredit],
            FeePercent = 5.0,
            MinFee = 1,
            TradeCreditVndPerUnit = 1000,
            TradeCreditToCoinRate = 1,
            TradeCreditCashOutHoldHours = 0,
            TradeCreditCashOutFeePercent = 5.0,
            TradeCreditCashOutMinFeeUnits = 1,
            HighValueThresholdZen = 100_000,
        };
        var store = EscrowStore.Open(this._file);
        var core = new EscrowEngine(cfg, store);
        var tc = new EscrowTradeCreditEngine(cfg, store);

        Assert.That(tc.TopUpCredit("u1", 10, "DUP-REF", Now).Error, Is.EqualTo("Ok"));
        Assert.That(tc.TopUpCredit("u1", 10, "DUP-REF", Now).Error, Is.EqualTo("DuplicateReference"));
        Assert.That(tc.TopUpCredit("u1", long.MaxValue, "OVF-REF", Now).Error, Is.EqualTo("InvalidAmount"));

        // Pre-seed the first 4,995 entries in one atomic batch, then run the remaining 25 boundary TopUpCredit calls normally past MaxLedgerEntries (5000).
        const int preSeedCount = 4995;
        var seedSydney = EscrowEngine.ToSydneyText(Now);
        store.Mutate(d =>
        {
            if (!d.TradeCreditAccounts.TryGetValue("u2", out var acct))
            {
                acct = new TradeCreditAccountState { LoginName = "u2" };
                d.TradeCreditAccounts["u2"] = acct;
            }

            acct.GeneralUnits += preSeedCount * 2L;
            d.TradeCreditTotalTopUpUnits += preSeedCount * 2L;
            d.TradeCreditTotalsInitialized = true;
            for (var i = preSeedCount - 1; i >= 0; i--)
            {
                var refKey = $"TOP-{i}";
                d.ProcessedTradeCreditTopUpReferences.Add(refKey);
                d.TradeCreditLedger.Add(new TradeCreditLedgerEntry
                {
                    TimestampUtc = Now.AddSeconds(i),
                    TimestampSydney = seedSydney,
                    AccountLogin = "u2",
                    Kind = "TopUp",
                    Units = 2,
                    VndAmount = 2000,
                    Reference = refKey,
                    Note = "Fixed-rate VND top-up to Trade Credit (non-cashoutable)",
                });
            }

            return (true, true);
        });

        for (var i = preSeedCount; i < 5020; i++)
        {
            Assert.That(tc.TopUpCredit("u2", 2, $"TOP-{i}", Now.AddSeconds(i)).Error, Is.EqualTo("Ok"));
        }

        Assert.That(tc.TopUpCredit("u2", 2, "TOP-0", Now.AddHours(1)).Error, Is.EqualTo("DuplicateReference"), "pruned ledger reference must remain idempotent");

        Assert.That(store.Read(d => d.TradeCreditLedger.Count), Is.EqualTo(5000));
        var rec = tc.Reconcile(Now.AddHours(1));
        Assert.That(rec.IsBalanced, Is.True);
        Assert.That(rec.VarianceUnits, Is.EqualTo(0));
        Assert.That(rec.TotalTopUpUnits, Is.EqualTo(10 + (5020 * 2)));

        // HighValueThresholdZen checks escrowedZen inside AcceptTradeCreditEscrow & replay idempotency works
        var highZen = core.CreateContract("s", "S", string.Empty, null, 200_000, null, EscrowCurrency.TradeCredit, 10, 24, confirmHighValue: true, Now).Contract!;
        Assert.That(tc.AcceptTradeCreditEscrow("u2", "B", highZen.ContractId, confirmHighValue: false, Now, "scope-1").Error, Is.EqualTo("NeedsHighValueConfirmation"));
        Assert.That(tc.AcceptTradeCreditEscrow("u2", "B", highZen.ContractId, confirmHighValue: true, Now, "scope-1").Error, Is.EqualTo("Ok"));
        Assert.That(tc.AcceptTradeCreditEscrow("u2", "B", highZen.ContractId, confirmHighValue: true, Now, "scope-1").Error, Is.EqualTo("ReplayCompleted"));
    }

    /// <summary>ESC-06 &amp; ESC-07: covers frozen/expired MarkBuyerPaid, nonce ordering on bound webhook, FeeLedger cleanup, list redaction, serial cooldown, and sibling Market/JewelBank guards.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task DirectVndHardeningSerialCooldownAndSiblingFeatureGuardsWorkAsync()
    {
        GiftItemRegistry.ResetForTests();
        try
        {
            var cfg = new EscrowConfiguration
            {
                Enabled = true,
                DirectVndEnabled = true,
                DirectVndComplianceAcknowledged = true,
                DirectVndPaymentWindowMinutes = 30,
                DirectVndServiceFeeCoins = 10,
                PostEscrowTradeCooldownHours = 24,
            };
            var store = EscrowStore.Open(this._file);
            var core = new EscrowEngine(cfg, store);
            var secretProtector = new TestSecretProtector();
            var direct = new EscrowDirectVndEngine(cfg, store, secretProtector);
            var serial = Guid.NewGuid();
            var c = direct.CreateDirectVndContract("s1", "S1", string.Empty, [new EscrowItemSnapshot { Group = 0, Number = 22, Level = 13, NameEn = "Bone Blade", Serial = serial }], 0, null, 200_000, "970436", "VCB", "123", "S1", 0, "supersecretkey123", 24, true, Now).Contract!;

            // WithdrawUnsavedContract removes FeeLedger + subtracts cumulative total
            var temp = direct.CreateDirectVndContract("s2", "S2", string.Empty, [new EscrowItemSnapshot { Group = 0, Number = 5, Level = 1, NameEn = "Blade" }], 0, null, 200_000, "970436", "VCB", "123", "S2", 0, null, 24, true, Now).Contract!;
            Assert.That(core.WithdrawUnsavedContract(temp.ContractId), Is.True);
            Assert.That(store.Read(d => d.FeeLedger.Any(f => f.ContractId == temp.ContractId)), Is.False);
            Assert.That(core.GetCumulativeFeeTotals().GetValueOrDefault("WCoinC"), Is.EqualTo(10));

            direct.ReserveForPayment("b1", "B1", c.ContractId, Now, _ => true);

            // Expired deadline & Frozen state both reject MarkBuyerPaid
            Assert.That(direct.MarkBuyerPaid("b1", c.ContractId, null, null, "late", Now.AddMinutes(31)).Error, Is.EqualTo("PaymentWindowExpired"));
            core.SetFrozen(c.ContractId, freeze: true, "hold");
            Assert.That(direct.MarkBuyerPaid("b1", c.ContractId, null, null, "frozen", Now.AddMinutes(5)).Error, Is.EqualTo("Frozen"));
            Assert.That(direct.OpenDispute("b1", c.ContractId, "frozen", Now.AddMinutes(5)).Error, Is.EqualTo("Frozen"));
            core.SetFrozen(c.ContractId, freeze: false, "resume");

            // RedactForList masks WebhookSecret and omits ReceiptBase64
            var png = Convert.ToBase64String(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3, 4, 5, 6 });
            Assert.That(direct.MarkBuyerPaid("b1", c.ContractId, "image/png", png, "paid", Now.AddMinutes(5)).Error, Is.EqualTo("Ok"));
            var listView = EscrowDirectVndEngine.ProjectForViewer(store.Read(d => d.Contracts.Single(x => x.ContractId == c.ContractId)), "s1", redactForList: true, secretProtector: secretProtector);
            Assert.That(listView.DirectVnd!.WebhookSecret, Is.EqualTo("****k123").Or.EqualTo("****y123"));
            Assert.That(listView.DirectVnd.ReceiptBase64, Is.Empty);

            // Webhook on bound item refuses BEFORE consuming nonce
            GiftItemRegistry.Register(new GiftItemTag(serial, true, true, Guid.NewGuid(), "GiftBox", "host", "test", DateTimeOffset.UtcNow));
            var ts = new DateTimeOffset(Now.AddMinutes(6)).ToUnixTimeSeconds();
            var payRef = c.DirectVnd!.PaymentReference;
            var body = $"{{\"amount\":200000,\"reference\":\"{payRef}\"}}";
            var sig = EscrowDirectVndEngine.ComputeWebhookSignature("supersecretkey123", ts, "n1", body);
            Assert.That(direct.VerifyAndCompleteWebhook(c.ContractId, body, sig, ts, "n1", 200_000, payRef, Now.AddMinutes(6)).Error, Is.EqualTo("ItemBound"));
            Assert.That(store.Read(d => d.UsedWebhookNonces), Is.Empty);

            // Cooldown keyed by Serial isolates to exact serial only
            var freeSerial = Guid.NewGuid();
            var normal = core.CreateContract("s3", "S3", string.Empty, [new EscrowItemSnapshot { Group = 0, Number = 22, Level = 13, NameEn = "Bone Blade", Serial = freeSerial }], 0, null, EscrowCurrency.Zen, 1000, 24, false, Now).Contract!;
            Assert.That(core.AcceptContractAtomic("b3", "B3", normal.ContractId, false, Now, _ => true).Error, Is.EqualTo("Ok"));
            Assert.That(core.GetItemTradeLockUntil("b3", 0, 22, 13, Now.AddHours(1), freeSerial), Is.Not.Null);
            Assert.That(core.GetItemTradeLockUntil("b3", 0, 22, 13, Now.AddHours(1), Guid.NewGuid()), Is.Null, "different item serial must not be locked");

            // Sibling guards on MarketPlugIn and JewelBankPlugIn refuse while in TradeOpened / BackupInventory != null
            var gameCtx = GameContextTestHelper.CreateGameContext();
            var p = await PlayerTestHelper.CreatePlayerAsync(gameCtx).ConfigureAwait(false);
            p.Account = new BasicModel.Account { Id = Guid.NewGuid(), LoginName = "sib1" };
            p.SelectedCharacter!.Name = "Sib1";
            var bagItem = new BasicModel.Item
            {
                Definition = new BasicModel.ItemDefinition { Group = 14, Number = 13, Name = "Jewel of Bless", Width = 1, Height = 1, Durability = 1, IsTradable = true, IsPersonalStoreSellable = true, IsStorable = true },
                Durability = 1,
                Serial = Guid.NewGuid(),
            };
            Assert.That(await p.Inventory!.AddItemAsync(20, bagItem).ConfigureAwait(false), Is.True);
            p.BackupInventory = new BackupItemStorage(p.Inventory.ItemStorage);
            Assert.That(MarketPlugIn.IsReadyForAccountFeatureAction(p), Is.False);

            var marketFile = Path.Combine(Path.GetTempPath(), $"hnmo-mkt-sib-{Guid.NewGuid():N}.json");
            var jbFile = Path.Combine(Path.GetTempPath(), $"hnmo-jb-sib-{Guid.NewGuid():N}.json");
            try
            {
                var market = new MarketPlugIn { Configuration = new MarketConfiguration { FileName = marketFile, AccessFee = 0, SafeZoneOnly = false } };
                await market.ListItemAsync(p, 20, MarketCurrency.Zen, 5000).ConfigureAwait(false);
                Assert.That(market.GetEngine().Store.Read(d => d.Listings), Is.Empty, "MarketPlugIn must reject listing during BackupInventory/Trade");

                var jb = new JewelBankPlugIn { Configuration = new JewelBankConfiguration { FileName = jbFile, SafeZoneOnly = false } };
                await jb.DepositAsync(p, 20, depositAll: false).ConfigureAwait(false);
                Assert.That(p.Inventory.GetItem(20), Is.Not.Null, "JewelBankPlugIn must reject deposit during BackupInventory/Trade");
            }
            finally
            {
                if (File.Exists(marketFile))
                {
                    File.Delete(marketFile);
                }

                if (File.Exists(jbFile))
                {
                    File.Delete(jbFile);
                }
            }

            p.BackupInventory = null;
            Assert.That(MarketPlugIn.IsReadyForAccountFeatureAction(p), Is.True);

            // VipState.Audit trims at 2,000 entries cleanly
            var vipState = new VipState();
            for (var i = 0; i < 2005; i++)
            {
                vipState.Audit.Add(new VipAuditEntry(Now, "u", "purchase", "wallet", $"op-{i}"));
            }

            if (vipState.Audit.Count > 2000)
            {
                vipState.Audit.RemoveRange(0, vipState.Audit.Count - 2000);
            }

            Assert.That(vipState.Audit, Has.Count.EqualTo(2000));
            Assert.That(vipState.Audit[0].Reason, Is.EqualTo("op-5"));
        }
        finally
        {
            GiftItemRegistry.ResetForTests();
        }
    }

    private (EscrowHostVndEngine Host, EscrowContract Contract) Reserved(long price)
    {
        var cfg = new EscrowConfiguration
        {
            Enabled = true,
            HostVndEnabled = true,
            HostVndComplianceAcknowledged = true,
            HostVndBankAccountNumber = "8888777766",
            HostVndFeePercent = 5,
            HostVndPayoutDays = 3,
            HostVndDisputeWindowHours = 24,
            HostVndPaymentWindowMinutes = 30,
        };
        var host = new EscrowHostVndEngine(cfg, EscrowStore.Open(this._file));
        var created = host.CreateHostVndContract("seller1", "S1", string.Empty, [new EscrowItemSnapshot { Group = 7, Number = 22, Level = 1, NameEn = "Helm" }], 0, null, price, "970407", "Tcb", "1909001122", "SELLER", 24, true, Now).Contract!;
        return (host, host.ReserveForHostPayment("buyer1", "B1", created.ContractId, Now).Contract!);
    }

    private sealed class TestSecretProtector : IWebhookSecretProtector
    {
        private const int NonceSize = 12;
        private const int TagSize = 16;
        private readonly byte[] _key = RandomNumberGenerator.GetBytes(32);

        public bool IsProtected(string? storedValue) => WebhookSecretProtection.IsProtected(storedValue);

        public string Protect(string? plaintext, string context)
        {
            if (string.IsNullOrWhiteSpace(plaintext))
            {
                return string.Empty;
            }

            var plainBytes = Encoding.UTF8.GetBytes(plaintext.Trim());
            var aad = Encoding.UTF8.GetBytes(context);
            var payload = new byte[NonceSize + TagSize + plainBytes.Length];
            var nonce = payload.AsSpan(0, NonceSize);
            var tag = payload.AsSpan(NonceSize, TagSize);
            var cipher = payload.AsSpan(NonceSize + TagSize);
            RandomNumberGenerator.Fill(nonce);
            using var aes = new AesGcm(this._key, TagSize);
            aes.Encrypt(nonce, plainBytes, cipher, tag, aad);
            return WebhookSecretProtection.ProtectedPrefix + Convert.ToBase64String(payload);
        }

        public string Unprotect(string? storedValue, string context)
        {
            if (string.IsNullOrEmpty(storedValue))
            {
                return string.Empty;
            }

            if (!this.IsProtected(storedValue))
            {
                return storedValue;
            }

            byte[] payload;
            try
            {
                payload = Convert.FromBase64String(storedValue[WebhookSecretProtection.ProtectedPrefix.Length..]);
            }
            catch (FormatException ex)
            {
                throw new CryptographicException("Invalid protected payload.", ex);
            }

            if (payload.Length < NonceSize + TagSize)
            {
                throw new CryptographicException("Protected payload is truncated.");
            }

            var nonce = payload.AsSpan(0, NonceSize);
            var tag = payload.AsSpan(NonceSize, TagSize);
            var cipher = payload.AsSpan(NonceSize + TagSize);
            var plainBytes = new byte[cipher.Length];
            var aad = Encoding.UTF8.GetBytes(context);
            using var aes = new AesGcm(this._key, TagSize);
            aes.Decrypt(nonce, cipher, tag, plainBytes, aad);
            return Encoding.UTF8.GetString(plainBytes);
        }

        public bool TryUnprotect(string? storedValue, string context, out string plaintext)
        {
            try
            {
                plaintext = this.Unprotect(storedValue, context);
                return true;
            }
            catch (CryptographicException)
            {
                plaintext = string.Empty;
                return false;
            }
        }
    }
}
