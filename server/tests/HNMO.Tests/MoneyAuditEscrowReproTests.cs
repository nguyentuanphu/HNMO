// <copyright file="MoneyAuditEscrowReproTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using System.IO;
using System.Linq;
using HNMO.GameLogic.PlugIns.Escrow;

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
}
