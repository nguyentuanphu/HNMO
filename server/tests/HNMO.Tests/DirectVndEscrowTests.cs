// <copyright file="DirectVndEscrowTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using System.IO;
using System.Linq;
using HNMO.GameLogic.PlugIns.Escrow;

/// <summary>
/// Unit and security tests for <see cref="EscrowDirectVndEngine"/> (ROADMAP 16.4).
/// </summary>
[TestFixture]
public class DirectVndEscrowTests
{
    private string _tempFile = string.Empty;

    /// <summary>Sets up isolated store file per test.</summary>
    [SetUp]
    public void SetUp()
    {
        this._tempFile = Path.Combine(Path.GetTempPath(), $"hnmo-direct-vnd-{Guid.NewGuid():N}.json");
    }

    /// <summary>Cleans up temporary store file.</summary>
    [TearDown]
    public void TearDown()
    {
        if (File.Exists(this._tempFile))
        {
            File.Delete(this._tempFile);
        }
    }

    /// <summary>Ensures Direct P2P VND stays blocked unless BOTH Enabled and ComplianceAcknowledged are true.</summary>
    [Test]
    public void ComplianceGate_RequiresEnabledAndLegalAcknowledgement()
    {
        var cfg = new EscrowConfiguration { Enabled = true, DirectVndEnabled = true, DirectVndComplianceAcknowledged = false };
        Assert.That(EscrowDirectVndEngine.IsCompliantAndEnabled(cfg), Is.False);

        var engine = new EscrowDirectVndEngine(cfg, EscrowStore.Open(this._tempFile));
        var res = engine.CreateDirectVndContract(
            "seller1",
            "CharS",
            string.Empty,
            [new EscrowItemSnapshot { Group = 0, Number = 1, Level = 9, NameEn = "Kris" }],
            0,
            null,
            500_000,
            "970436",
            "Vietcombank",
            "0123456789",
            "NGUYEN VAN A",
            0,
            null,
            24,
            confirmHighValue: true,
            DateTime.UtcNow);
        Assert.That(res.Error, Is.EqualTo("DirectVndDisabledOrUnacknowledged"));
    }

    /// <summary>Ensures seller bank account is redacted until buyer reserves the contract.</summary>
    [Test]
    public void PrivacyRedaction_HidesBankDetailsUntilAccepted()
    {
        var cfg = new EscrowConfiguration
        {
            Enabled = true,
            DirectVndEnabled = true,
            DirectVndComplianceAcknowledged = true,
            DirectVndServiceFeeCoins = 10,
            DirectVndFeePayer = EscrowFeePayer.Split,
        };
        var engine = new EscrowDirectVndEngine(cfg, EscrowStore.Open(this._tempFile), new TestSecretProtector());
        var now = new DateTime(2026, 11, 18, 12, 0, 0, DateTimeKind.Utc);

        var created = engine.CreateDirectVndContract(
            "seller1",
            "CharS",
            string.Empty,
            [new EscrowItemSnapshot { Group = 0, Number = 22, Level = 13, NameEn = "Bone Blade" }],
            0,
            null,
            500_000,
            "970436",
            "Vietcombank",
            "0998877665",
            "NGUYEN VAN A",
            50,
            "whsec-123",
            24,
            confirmHighValue: true,
            now).Contract!;

        var publicBefore = EscrowDirectVndEngine.ProjectForViewer(created, "otherBuyer", isAdmin: false);
        Assert.That(publicBefore.DirectVnd!.BankAccountNumber, Is.Empty);
        Assert.That(publicBefore.DirectVnd.PaymentReference, Is.Empty);
        Assert.That(publicBefore.DirectVnd.WebhookSecret, Is.Empty);

        var reserved = engine.ReserveForPayment("buyer1", "CharB", created.ContractId, now, _ => true);
        Assert.That(reserved.Error, Is.EqualTo("Ok"));
        Assert.That(reserved.Contract!.Status, Is.EqualTo(EscrowContractStatus.ReservedForPayment));

        var buyerAfter = EscrowDirectVndEngine.ProjectForViewer(reserved.Contract, "buyer1", isAdmin: false);
        Assert.That(buyerAfter.DirectVnd!.BankAccountNumber, Is.EqualTo("0998877665"));
        Assert.That(buyerAfter.DirectVnd.PaymentReference, Does.StartWith("HNMO-"));
        Assert.That(buyerAfter.DirectVnd.WebhookSecret, Is.Empty);
    }

    /// <summary>Verifies single payment-window extension, image magic-byte validation, and manual seller completion.</summary>
    [Test]
    public void PaymentWindow_ExtendOnce_ReceiptValidation_And_ManualConfirm()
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

        var c = engine.CreateDirectVndContract(
            "seller1",
            "CharS",
            string.Empty,
            [new EscrowItemSnapshot { Group = 7, Number = 1, Level = 11, NameEn = "Dragon Helm" }],
            0,
            null,
            300_000,
            "970407",
            "Techcombank",
            "190300011122",
            "TRAN THI B",
            25,
            null,
            24,
            confirmHighValue: true,
            now).Contract!;

        engine.ReserveForPayment("buyer1", "CharB", c.ContractId, now, _ => true);
        Assert.That(engine.ExtendPaymentWindowOnce("buyer1", c.ContractId, now.AddMinutes(10)).Error, Is.EqualTo("Ok"));
        Assert.That(engine.ExtendPaymentWindowOnce("buyer1", c.ContractId, now.AddMinutes(12)).Error, Is.EqualTo("AlreadyExtended"));

        // Reject spoofed EXE disguised as image/png
        var badImg = Convert.ToBase64String(new byte[] { 0x4D, 0x5A, 0x90, 0x00, 1, 2, 3, 4, 5, 6, 7, 8, 9 });
        Assert.That(engine.MarkBuyerPaid("buyer1", c.ContractId, "image/png", badImg, "paid", now).Error, Is.EqualTo("InvalidReceiptImage"));

        // Valid PNG magic header succeeds
        var validPng = Convert.ToBase64String(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3, 4, 5, 6 });
        Assert.That(engine.MarkBuyerPaid("buyer1", c.ContractId, "image/png", validPng, "paid", now).Error, Is.EqualTo("Ok"));

        var done = engine.SellerConfirmMoneyReceived("seller1", c.ContractId, now.AddMinutes(15));
        Assert.That(done.Error, Is.EqualTo("Ok"));
        Assert.That(done.Contract!.Status, Is.EqualTo(EscrowContractStatus.Completed));

        var core = new EscrowEngine(cfg, EscrowStore.Open(this._tempFile));
        Assert.That(core.PeekOwedDeliveries("buyer1").Any(o => o.Items.Count == 1), Is.True);
        Assert.That(core.PeekOwedDeliveries("seller1").Any(o => o.Coins == 25), Is.True);
    }

    /// <summary>Verifies signed HMAC webhook checks signature, timestamp skew, replay nonce, amount, and reference.</summary>
    [Test]
    public void SignedWebhook_EnforcesHmacReplayAmountAndReference()
    {
        var cfg = new EscrowConfiguration
        {
            Enabled = true,
            DirectVndEnabled = true,
            DirectVndComplianceAcknowledged = true,
        };
        var engine = new EscrowDirectVndEngine(cfg, EscrowStore.Open(this._tempFile), new TestSecretProtector());
        var now = new DateTime(2026, 11, 18, 12, 0, 0, DateTimeKind.Utc);

        var c = engine.CreateDirectVndContract(
            "seller1",
            "CharS",
            string.Empty,
            [new EscrowItemSnapshot { Group = 0, Number = 5, Level = 9, NameEn = "Blade" }],
            0,
            null,
            250_000,
            "970422",
            "MB Bank",
            "0011223344",
            "LE VAN C",
            0,
            "super-secret-key",
            24,
            confirmHighValue: true,
            now).Contract!;

        engine.ReserveForPayment("buyer1", "CharB", c.ContractId, now, _ => true);
        var payRef = c.DirectVnd!.PaymentReference;
        var ts = new DateTimeOffset(now).ToUnixTimeSeconds();
        var body = $"{{\"amount\":250000,\"reference\":\"{payRef}\"}}";
        var validSig = EscrowDirectVndEngine.ComputeWebhookSignature("super-secret-key", ts, "nonce-1", body);

        Assert.That(engine.VerifyAndCompleteWebhook(c.ContractId, body, "bad-sig", ts, "nonce-1", 250_000, payRef, now).Error, Is.EqualTo("InvalidSignature"));
        Assert.That(engine.VerifyAndCompleteWebhook(c.ContractId, body, validSig, ts, "nonce-1", 200_000, payRef, now).Error, Is.EqualTo("AmountOrReferenceMismatch"));
        Assert.That(engine.VerifyAndCompleteWebhook(c.ContractId, body, validSig, ts, "nonce-1", 250_000, "WRONG", now).Error, Is.EqualTo("AmountOrReferenceMismatch"));
        Assert.That(engine.VerifyAndCompleteWebhook(c.ContractId, body, validSig, ts, "nonce-1", 250_000, payRef, now).Error, Is.EqualTo("Ok"));

        // Replay / duplicate after completion must fail
        var replay = engine.VerifyAndCompleteWebhook(c.ContractId, body, validSig, ts, "nonce-1", 250_000, payRef, now);
        Assert.That(replay.Error, Is.AnyOf("ReplayDetected", "InvalidState"));
    }

    /// <summary>Verifies admin dispute decision forfeits seller bond on buyer award and penalizes losing party reputation.</summary>
    [Test]
    public void DisputeResolution_ForfeitsBondAndPenalizesLoserReputation()
    {
        var cfg = new EscrowConfiguration
        {
            Enabled = true,
            DirectVndEnabled = true,
            DirectVndComplianceAcknowledged = true,
            DirectVndAutoDisputeHours = 2,
        };
        var engine = new EscrowDirectVndEngine(cfg, EscrowStore.Open(this._tempFile));
        var now = new DateTime(2026, 11, 18, 12, 0, 0, DateTimeKind.Utc);

        var c = engine.CreateDirectVndContract(
            "seller1",
            "CharS",
            string.Empty,
            [new EscrowItemSnapshot { Group = 8, Number = 1, Level = 13, NameEn = "Dragon Armor" }],
            0,
            null,
            900_000,
            "970436",
            "Vietcombank",
            "0111222333",
            "PHAM D",
            100,
            null,
            24,
            confirmHighValue: true,
            now).Contract!;

        engine.ReserveForPayment("buyer1", "CharB", c.ContractId, now, _ => true);
        var validPng = Convert.ToBase64String(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3, 4, 5, 6 });
        engine.MarkBuyerPaid("buyer1", c.ContractId, "image/png", validPng, "transferred", now.AddMinutes(5));

        // Auto-escalates after 2 hours
        Assert.That(engine.ProcessTimeouts(now.AddHours(3)), Is.EqualTo(1));

        var resolved = engine.ResolveDispute(c.ContractId, awardToBuyer: true, "Valid receipt confirmed", now.AddHours(4));
        Assert.That(resolved.Error, Is.EqualTo("Ok"));
        Assert.That(resolved.LosingLogin, Is.EqualTo("seller1"));
        Assert.That(resolved.Contract!.DirectVnd!.BondForfeited, Is.True);

        var core = new EscrowEngine(cfg, EscrowStore.Open(this._tempFile));
        Assert.That(core.PeekOwedDeliveries("seller1"), Is.Empty);
        Assert.That(core.PeekOwedDeliveries("buyer1").Any(o => o.Items.Count == 1), Is.True);
        Assert.That(core.GetReputation("seller1").DisputesLost, Is.EqualTo(1));

        // BondForfeited (100 coins) is recorded in FeeLedger / CumulativeFeeTotals so fee totals reflect forfeited bond.
        Assert.That(core.Store.Read(d => d.FeeLedger.Any(f => f.ContractId == c.ContractId && f.FeeAmount == 100 && f.Mode == "DirectVnd-BondForfeit")), Is.True);
        Assert.That(core.GetCumulativeFeeTotals()["WCoinC"], Is.GreaterThanOrEqualTo(100));
    }

    /// <summary>Verifies an unpaid reservation timeout preserves collected non-refundable buyer reservation fee in FeeLedger.</summary>
    [Test]
    public void ReservationTimeout_KeepsCollectedBuyerFeeInFeeLedgerAndCumulativeTotals()
    {
        var cfg = new EscrowConfiguration
        {
            Enabled = true,
            DirectVndEnabled = true,
            DirectVndComplianceAcknowledged = true,
            DirectVndServiceFeeCoins = 20,
            DirectVndFeePayer = EscrowFeePayer.Buyer,
            DirectVndPaymentWindowMinutes = 10,
        };
        var engine = new EscrowDirectVndEngine(cfg, EscrowStore.Open(this._tempFile));
        var now = new DateTime(2026, 11, 18, 12, 0, 0, DateTimeKind.Utc);

        var c = engine.CreateDirectVndContract(
            "seller1",
            "CharS",
            string.Empty,
            [new EscrowItemSnapshot { Group = 8, Number = 1, Level = 13, NameEn = "Dragon Armor" }],
            0,
            null,
            500_000,
            "970436",
            "Vietcombank",
            "0111222333",
            "PHAM D",
            0,
            null,
            24,
            confirmHighValue: true,
            now).Contract!;

        Assert.That(engine.ReserveForPayment("buyer1", "CharB", c.ContractId, now, _ => true).Error, Is.EqualTo("Ok"));
        Assert.That(engine.ProcessTimeouts(now.AddMinutes(15)), Is.EqualTo(1));

        var core = new EscrowEngine(cfg, EscrowStore.Open(this._tempFile));
        Assert.That(core.Store.Read(d => d.FeeLedger.Any(f => f.ContractId == c.ContractId && f.FeeAmount == 20)), Is.True);
        Assert.That(core.GetCumulativeFeeTotals()["WCoinC"], Is.EqualTo(20));
    }

    /// <summary>
    /// A buyer whose reservation ran out opens a dispute within a day: it runs with the old transfer text, and the admin can
    /// give the goods to this buyer.
    /// </summary>
    [Test]
    public void BuyerCanDisputeAfterTheReservationEnded()
    {
        var (engine, contract, reference, now) = this.CreateLapsedReservation();
        Assert.That(contract.DirectVnd!.PaymentReference, Is.Not.EqualTo(reference));

        Assert.That(engine.OpenDispute("someone", contract.ContractId, "x", now.AddHours(1)).Error, Is.EqualTo("NotParticipant"));
        var (error, disputed) = engine.OpenDispute("BUYER1", contract.ContractId, "money sent", now.AddHours(23));

        Assert.That(error, Is.EqualTo("Ok"));
        Assert.That((disputed!.Status, disputed.AcceptedByLogin, disputed.AcceptedByCharacter), Is.EqualTo((EscrowContractStatus.Disputed, "buyer1", "CharB")));
        Assert.That((disputed.DirectVnd!.PaymentReference, disputed.DirectVnd.DisputeReason), Is.EqualTo((reference, "money sent")));
        Assert.That(disputed.DirectVnd.LapsedReservations, Is.Empty);
        Assert.That(engine.ProcessTimeouts(now.AddHours(48)), Is.Zero, "the dispute waits for the admin");
        Assert.That(engine.ResolveDispute(contract.ContractId, awardToBuyer: true, "seen on the statement", now.AddHours(49)).Error, Is.EqualTo("Ok"));
        Assert.That(new EscrowEngine(new EscrowConfiguration(), EscrowStore.Open(this._tempFile)).PeekOwedDeliveries("buyer1").Any(o => o.Items.Count == 1), Is.True);
    }

    /// <summary>After a day the former buyer can't dispute any more, and the entry is gone.</summary>
    [Test]
    public void DisputeOfAFormerBuyerEndsAfterADay()
    {
        var (engine, contract, _, now) = this.CreateLapsedReservation();

        Assert.That(engine.OpenDispute("buyer1", contract.ContractId, "late", now.AddHours(24)).Error, Is.EqualTo("NotParticipant"));
        engine.ProcessTimeouts(now.AddHours(24));
        Assert.That(EscrowStore.Open(this._tempFile).Read(d => d.Contracts.Single().DirectVnd!.LapsedReservations), Is.Empty);
        Assert.That(EscrowStore.Open(this._tempFile).Read(d => d.Contracts.Single().Status), Is.EqualTo(EscrowContractStatus.Open));
    }

    /// <summary>
    /// Somebody else reserved it meanwhile: the dispute is noted once, doesn't disturb that buyer, and starts when the contract
    /// is free again.
    /// </summary>
    [Test]
    public void DisputeOfAFormerBuyerWaitsForTheNextOne()
    {
        var (engine, contract, reference, now) = this.CreateLapsedReservation();
        Assert.That(engine.ReserveForPayment("buyer2", "CharC", contract.ContractId, now.AddMinutes(1), _ => true).Error, Is.EqualTo("Ok"));

        Assert.That(engine.OpenDispute("buyer1", contract.ContractId, "money sent", now.AddMinutes(2)).Error, Is.EqualTo("ClaimNoted"));
        Assert.That(engine.OpenDispute("buyer1", contract.ContractId, "again", now.AddMinutes(3)).Error, Is.EqualTo("ClaimNoted"));
        var store = EscrowStore.Open(this._tempFile);
        Assert.That(store.Read(d => (d.Contracts.Single().Status, d.Contracts.Single().AcceptedByLogin)), Is.EqualTo((EscrowContractStatus.ReservedForPayment, "buyer2")));

        engine.ProcessTimeouts(now.AddHours(30));
        var disputed = store.Read(d => d.Contracts.Single());
        Assert.That((disputed.Status, disputed.AcceptedByLogin, disputed.DirectVnd!.PaymentReference), Is.EqualTo((EscrowContractStatus.Disputed, "buyer1", reference)));
        Assert.That(disputed.DirectVnd.DisputeReason, Is.EqualTo("money sent"));
        Assert.That(disputed.DirectVnd.LapsedReservations.Single().BuyerLogin, Is.EqualTo("buyer2"), "the second buyer has the same day");
    }

    /// <summary>
    /// The contract ended together with the reservation: the former buyer's dispute is noted for the admin, who settles it only
    /// with a reason.
    /// </summary>
    [Test]
    public void DisputeAboutAnEndedContractIsNotedForTheAdmin()
    {
        var (engine, contract, _, now) = this.CreateLapsedReservation(lapseAfter: TimeSpan.FromHours(25));
        Assert.That(contract.Status, Is.EqualTo(EscrowContractStatus.Expired));

        Assert.That(engine.OpenDispute("buyer1", contract.ContractId, "money sent", now.AddHours(1)).Error, Is.EqualTo("ClaimNoted"));
        engine.ProcessTimeouts(now.AddHours(48));
        var store = EscrowStore.Open(this._tempFile);
        var id = store.Read(d => d.Contracts.Single().DirectVnd!.LapsedReservations.Single().Id);
        Assert.That(engine.SettleLapsedReservation(contract.ContractId, id, " "), Is.EqualTo("ReasonRequired"));
        Assert.That(engine.SettleLapsedReservation(contract.ContractId, id, "paid back by the seller"), Is.EqualTo("Ok"));
        Assert.That(store.Read(d => d.Contracts.Single().DirectVnd!.LapsedReservations), Is.Empty);
        Assert.That(store.Read(d => d.OwedDeliveries.Count(o => o.RecipientLogin == "seller1")), Is.EqualTo(1), "the goods went back once");
    }

    /// <summary>Neither the seller nor another player gets the former buyers with the contract.</summary>
    [Test]
    public void FormerBuyersAreNotShownToPlayers()
    {
        var (_, contract, reference, _) = this.CreateLapsedReservation();

        foreach (var viewer in new[] { "seller1", "someone", "buyer1", string.Empty })
        {
            var json = System.Text.Json.JsonSerializer.Serialize(EscrowDirectVndEngine.ProjectForViewer(contract, viewer).WithoutOtherLogins(viewer));
            Assert.That(json, Does.Not.Contain(reference).And.Not.Contain("CharB"), viewer);
        }
    }

    /// <summary>Reserves a contract for buyer1 and lets the time run out.</summary>
    private (EscrowDirectVndEngine Engine, EscrowContract Contract, string Reference, DateTime LapsedAt) CreateLapsedReservation(TimeSpan? lapseAfter = null)
    {
        var configuration = new EscrowConfiguration { Enabled = true, DirectVndEnabled = true, DirectVndComplianceAcknowledged = true, DirectVndPaymentWindowMinutes = 10 };
        var engine = new EscrowDirectVndEngine(configuration, EscrowStore.Open(this._tempFile));
        var now = new DateTime(2026, 11, 18, 12, 0, 0, DateTimeKind.Utc);
        var contract = engine.CreateDirectVndContract("seller1", "CharS", string.Empty, [new EscrowItemSnapshot { Group = 8, Number = 1, Level = 13, NameEn = "Dragon Armor" }], 0, null, 500_000, "970436", "Vietcombank", "0111222333", "PHAM D", 0, null, 24, confirmHighValue: true, now).Contract!;
        Assert.That(engine.ReserveForPayment("buyer1", "CharB", contract.ContractId, now, _ => true).Error, Is.EqualTo("Ok"));
        var store = EscrowStore.Open(this._tempFile);
        var reference = store.Read(d => d.Contracts.Single().DirectVnd!.PaymentReference);
        var lapsedAt = now + (lapseAfter ?? TimeSpan.FromMinutes(15));
        Assert.That(engine.ProcessTimeouts(lapsedAt), Is.EqualTo(1));
        return (engine, store.Read(d => d.Contracts.Single()), reference, lapsedAt);
    }

    private sealed class TestSecretProtector : HNMO.Interfaces.IWebhookSecretProtector
    {
        public bool IsProtected(string? storedValue) => HNMO.Interfaces.WebhookSecretProtection.IsProtected(storedValue);

        public string Protect(string? plaintext, string context)
        {
            if (string.IsNullOrWhiteSpace(plaintext))
            {
                return string.Empty;
            }

            var data = System.Text.Encoding.UTF8.GetBytes($"{context}|{plaintext.Trim()}");
            return HNMO.Interfaces.WebhookSecretProtection.ProtectedPrefix + Convert.ToBase64String(data);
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

            var decoded = System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(storedValue[HNMO.Interfaces.WebhookSecretProtection.ProtectedPrefix.Length..]));
            var prefix = $"{context}|";
            if (!decoded.StartsWith(prefix, StringComparison.Ordinal))
            {
                throw new System.Security.Cryptography.CryptographicException("Context mismatch.");
            }

            return decoded[prefix.Length..];
        }

        public bool TryUnprotect(string? storedValue, string context, out string plaintext)
        {
            try
            {
                plaintext = this.Unprotect(storedValue, context);
                return true;
            }
            catch
            {
                plaintext = string.Empty;
                return false;
            }
        }
    }
}
