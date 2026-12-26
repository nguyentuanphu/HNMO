// <copyright file="EscrowBoundCompletionTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using System.IO;
using System.Linq;
using HNMO.GameLogic.PlugIns.Escrow;
using HNMO.GameLogic.PlugIns.JewelBank;
using HNMO.Interfaces;

/// <summary>
/// K3: a contract paid outside the game (Direct VND, host VND) whose item is bound now is not completed: the buyer's
/// money can't be refunded in game, so the completion is refused before anything moves, the contract is frozen and
/// gets an admin alert. The same contract with a free item completes (the negative control). Also the escrow jewel keys
/// follow the Jewel Bank configuration (N5).
/// </summary>
[TestFixture]
public class EscrowBoundCompletionTests
{
    private string _tempFile = string.Empty;

    /// <summary>Sets up an isolated store file.</summary>
    [SetUp]
    public void SetUp()
    {
        this._tempFile = Path.Combine(Path.GetTempPath(), $"hnmo-escrow-bound-{Guid.NewGuid():N}.json");
        GiftItemRegistry.ResetForTests();
    }

    /// <summary>Cleans up.</summary>
    [TearDown]
    public void TearDown()
    {
        GiftItemRegistry.ResetForTests();
        if (File.Exists(this._tempFile))
        {
            File.Delete(this._tempFile);
        }
    }

    /// <summary>The seller's confirmation and the signed webhook of a Direct VND contract are refused while an item is bound.</summary>
    /// <param name="bound">Whether the item is bound after the contract was made.</param>
    [TestCase(true)]
    [TestCase(false)]
    public void DirectVndCompletionIsRefusedForABoundItem(bool bound)
    {
        var cfg = new EscrowConfiguration
        {
            Enabled = true,
            DirectVndEnabled = true,
            DirectVndComplianceAcknowledged = true,
            DirectVndPaymentWindowMinutes = 30,
            DirectVndExtendMinutes = 15,
            DirectVndMaxReceiptBytes = 64 * 1024,
        };
        var engine = new EscrowDirectVndEngine(cfg, EscrowStore.Open(this._tempFile));
        var now = new DateTime(2026, 11, 18, 12, 0, 0, DateTimeKind.Utc);
        var serial = Guid.NewGuid();
        var c = engine.CreateDirectVndContract("seller1", "CharS", string.Empty, [new EscrowItemSnapshot { Group = 7, Number = 1, NameEn = "Dragon Helm", Serial = serial }], 0, null, 300_000, "970407", "Techcombank", "190300011122", "TRAN THI B", 25, null, 24, confirmHighValue: true, now).Contract!;
        engine.ReserveForPayment("buyer1", "CharB", c.ContractId, now, _ => true);
        var png = Convert.ToBase64String(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3, 4, 5, 6 });
        Assert.That(engine.MarkBuyerPaid("buyer1", c.ContractId, "image/png", png, "paid", now).Error, Is.EqualTo("Ok"));
        if (bound)
        {
            GiftItemRegistry.Register(new GiftItemTag(serial, IsGift: true, IsBound: true, Guid.NewGuid(), "GiftBox", "host", "test", DateTimeOffset.UtcNow));
        }

        var done = engine.SellerConfirmMoneyReceived("seller1", c.ContractId, now.AddMinutes(15));

        var core = new EscrowEngine(cfg, EscrowStore.Open(this._tempFile));
        var after = core.Store.Read(d => d.Contracts.Single(x => x.ContractId == c.ContractId));
        Assert.That(done.Error, Is.EqualTo(bound ? "ItemBound" : "Ok"));
        Assert.That(after.Status, bound ? Is.Not.EqualTo(EscrowContractStatus.Completed) : Is.EqualTo(EscrowContractStatus.Completed));
        Assert.That(after.FrozenByAdmin, Is.EqualTo(bound));
        Assert.That(after.BoundAlertCode, bound ? Is.EqualTo("CompletionRefused") : Is.Empty);
        Assert.That(core.PeekOwedDeliveries("buyer1").Any(o => o.Items.Count == 1), Is.EqualTo(!bound), "the item goes to the buyer only when free");
        Assert.That(core.PeekOwedDeliveries("seller1").Any(o => o.Coins == 25), Is.EqualTo(!bound), "the seller's bond comes back only on completion");
    }

    /// <summary>A host VND payment for a contract with a bound item is recorded as owed back and releases nothing.</summary>
    /// <param name="bound">Whether the item is bound after the contract was made.</param>
    /// <param name="held">Whether the payment arrives while an admin holds the contract, and the hold ends afterwards.</param>
    [TestCase(true, false)]
    [TestCase(false, false)]
    [TestCase(true, true)]
    [TestCase(false, true)]
    public void HostVndPaymentReleasesNothingForABoundItem(bool bound, bool held)
    {
        var cfg = new EscrowConfiguration
        {
            Enabled = true,
            HostVndEnabled = true,
            HostVndComplianceAcknowledged = true,
            HostVndBankBin = "970436",
            HostVndBankName = "Vietcombank",
            HostVndBankAccountNumber = "8888777766",
            HostVndBankAccountName = "HNMO HOST",
            HostVndFeePercent = 5.0,
            HostVndMinFeeVnd = 5000,
            HostVndPayoutDays = 3,
            HostVndDisputeWindowHours = 24,
        };
        var store = EscrowStore.Open(this._tempFile);
        var host = new EscrowHostVndEngine(cfg, store);
        var now = new DateTime(2026, 11, 18, 12, 0, 0, DateTimeKind.Utc);
        var serial = Guid.NewGuid();
        var created = host.CreateHostVndContract("seller1", "CharS", string.Empty, [new EscrowItemSnapshot { Group = 7, Number = 22, NameEn = "Bone Helm", Serial = serial }], 0, null, 600_000, "970407", "Techcombank", "1909001122", "SELLER NAME", 24, true, now).Contract!;
        var payRef = host.ReserveForHostPayment("buyer1", "CharB", created.ContractId, now).Contract!.HostVnd!.PaymentReference;
        if (bound)
        {
            GiftItemRegistry.Register(new GiftItemTag(serial, IsGift: true, IsBound: true, Guid.NewGuid(), "GiftBox", "host", "test", DateTimeOffset.UtcNow));
        }

        var core = new EscrowEngine(cfg, store);
        if (held)
        {
            core.SetFrozen(created.ContractId, freeze: true, "check", now.AddMinutes(1));
        }

        var confirmed = host.ConfirmHostPaymentReceived(payRef, 600_000, "sepay:1", now.AddMinutes(5));
        if (held)
        {
            core.SetFrozen(created.ContractId, freeze: false, "ok", now.AddMinutes(10));
        }

        var after = store.Read(d => d.Contracts.Single(x => x.ContractId == created.ContractId));
        Assert.That(confirmed.Error, Is.EqualTo(held ? "PaymentOnHold" : bound ? "ItemBound" : "Ok"));
        Assert.That(after.Status, bound ? Is.Not.EqualTo(EscrowContractStatus.Completed) : Is.EqualTo(EscrowContractStatus.Completed));
        Assert.That(after.HostVnd!.PayoutStatus, Is.EqualTo(bound ? "RefundOwed" : "Queued"));
        Assert.That(after.FrozenByAdmin, Is.EqualTo(bound));
        Assert.That(new EscrowEngine(cfg, store).PeekOwedDeliveries("buyer1").Any(o => o.Items.Count == 1), Is.EqualTo(!bound));
    }

    /// <summary>N5: the escrow jewels map to the bank keys the Jewel Bank configuration gives their item.</summary>
    [Test]
    public void JewelKeysFollowTheBankConfiguration()
    {
        Assert.That(EscrowJewelKeys.ToBankKey(EscrowCurrency.JewelBless), Is.EqualTo("bless"), "the default keys");
        Assert.That(EscrowJewelKeys.ToBankKey("JewelChaos"), Is.EqualTo("chaos"));
        Assert.That(EscrowJewelKeys.ToBankKey(EscrowCurrency.Zen), Is.Null);
        Assert.That(EscrowJewelKeys.ToBankKey("bound:bless"), Is.Null);

        var renamed = new JewelBankConfiguration();
        renamed.Jewels.Single(j => j.Group == 14 && j.Number == 13).Key = "jb";
        Assert.That(EscrowJewelKeys.ToBankKey(EscrowCurrency.JewelBless, renamed), Is.EqualTo("jb"), "found by item group and number");
        Assert.That(EscrowJewelKeys.ToBankKey("bless", renamed), Is.EqualTo("jb"), "an old record's key follows too");
        renamed.Jewels.RemoveAll(j => j.Group == 14 && j.Number == 14);
        Assert.That(EscrowJewelKeys.ToBankKey(EscrowCurrency.JewelSoul, renamed), Is.Null, "a jewel the bank doesn't keep");
    }
}
