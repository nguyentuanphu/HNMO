// <copyright file="EscrowHoldTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using HNMO.GameLogic.PlugIns.Escrow;

/// <summary>
/// Tests that the time of an escrow contract stands still while an admin holds it.
/// </summary>
[TestFixture]
public class EscrowHoldTests
{
    private static readonly DateTime Now = new(2026, 12, 25, 0, 0, 0, DateTimeKind.Utc);

    private static readonly TimeSpan Hold = TimeSpan.FromHours(3);

    private readonly EscrowConfiguration _configuration = new()
    {
        Enabled = true,
        DirectVndEnabled = true,
        DirectVndComplianceAcknowledged = true,
        DirectVndPaymentWindowMinutes = 30,
        DirectVndServiceFeeCoins = 0,
        DirectVndAutoDisputeHours = 2,
        HostVndEnabled = true,
        HostVndComplianceAcknowledged = true,
        HostVndBankAccountNumber = "99998888",
        HostVndPaymentWindowMinutes = 30,
    };

    private string _file = string.Empty;
    private EscrowStore _store = null!;
    private EscrowEngine _engine = null!;
    private EscrowDirectVndEngine _direct = null!;
    private EscrowHostVndEngine _host = null!;

    /// <summary>Creates an own state file for each test.</summary>
    [SetUp]
    public void SetUp()
    {
        this._file = Path.Combine(Path.GetTempPath(), $"hnmo-escrow-hold-{Guid.NewGuid():N}.json");
        this._store = EscrowStore.Open(this._file);
        this._engine = new EscrowEngine(this._configuration, this._store);
        this._direct = new EscrowDirectVndEngine(this._configuration, this._store);
        this._host = new EscrowHostVndEngine(this._configuration, this._store);
    }

    /// <summary>Removes the state file.</summary>
    [TearDown]
    public void TearDown() => File.Delete(this._file);

    /// <summary>The buyer of a direct contract still has the time which was left when the hold began, and no more.</summary>
    [Test]
    public void TheBuyerOfADirectContractKeepsTheTimeLeft()
    {
        var id = this.CreateReservedDirect(24);
        this.HoldFor(id, Now.AddMinutes(10));

        var released = Now.AddMinutes(10) + Hold;
        this._direct.ProcessTimeouts(released);
        var contract = this.Get(id);
        Assert.Multiple(() =>
        {
            Assert.That(contract.Status, Is.EqualTo(EscrowContractStatus.ReservedForPayment));
            Assert.That(contract.AcceptedByLogin, Is.EqualTo("b1"));
            Assert.That(contract.DirectVnd!.PaymentDeadlineUtc, Is.EqualTo(released.AddMinutes(20)));
            Assert.That(contract.DirectVnd!.PaymentDeadlineSydney, Is.EqualTo(EscrowEngine.ToSydneyText(released.AddMinutes(20))));
            Assert.That(this._direct.MarkBuyerPaid("b1", id, null, null, "paid", released.AddMinutes(21)).Error, Is.EqualTo("PaymentWindowExpired"));
            Assert.That(this._direct.MarkBuyerPaid("b1", id, null, null, "paid", released.AddMinutes(19)).Error, Is.EqualTo("Ok"));
        });
    }

    /// <summary>The seller of a direct contract keeps the time to answer that the money arrived.</summary>
    [Test]
    public void TheSellerOfADirectContractKeepsTheTimeToAnswer()
    {
        var id = this.CreateReservedDirect(24);
        Assert.That(this._direct.MarkBuyerPaid("b1", id, null, null, "paid", Now.AddMinutes(5)).Error, Is.EqualTo("Ok"));
        this.HoldFor(id, Now.AddMinutes(65));

        var released = Now.AddMinutes(65) + Hold;
        this._direct.ProcessTimeouts(released.AddMinutes(59));
        Assert.That(this.Get(id).Status, Is.EqualTo(EscrowContractStatus.BuyerMarkedPaid));

        this._direct.ProcessTimeouts(released.AddMinutes(60));
        Assert.That(this.Get(id).Status, Is.EqualTo(EscrowContractStatus.Disputed));
    }

    /// <summary>The buyer of a contract which is paid to the host keeps the time left.</summary>
    [Test]
    public void TheBuyerOfAHostContractKeepsTheTimeLeft()
    {
        var id = this._host.CreateHostVndContract("s1", "S1", string.Empty, CreateItems(), 0, null, 200_000, "970436", "VCB", "123", "S1", 24, true, Now).Contract!.ContractId;
        Assert.That(this._host.ReserveForHostPayment("b1", "B1", id, Now).Error, Is.EqualTo("Ok"));
        this.HoldFor(id, Now.AddMinutes(10));

        var released = Now.AddMinutes(10) + Hold;
        this._host.ProcessHostTimeouts(released.AddMinutes(19));
        var contract = this.Get(id);
        Assert.Multiple(() =>
        {
            Assert.That(contract.Status, Is.EqualTo(EscrowContractStatus.ReservedForPayment));
            Assert.That(contract.AcceptedByLogin, Is.EqualTo("b1"));
            Assert.That(contract.HostVnd!.PaymentDeadlineUtc, Is.EqualTo(released.AddMinutes(20)));
            Assert.That(contract.HostVnd!.PaymentDeadlineSydney, Is.EqualTo(EscrowEngine.ToSydneyText(released.AddMinutes(20))));
        });

        this._host.ProcessHostTimeouts(released.AddMinutes(20));
        Assert.That(this.Get(id).Status, Is.EqualTo(EscrowContractStatus.Open));
    }

    /// <summary>The end of the offer itself moves, too, so a hold over it doesn't end the offer.</summary>
    [Test]
    public void TheEndOfTheOfferMoves()
    {
        var id = this.CreateReservedDirect(1);
        var expires = this.Get(id).ExpiresAtUtc;
        this.HoldFor(id, Now.AddMinutes(10));

        var contract = this.Get(id);
        Assert.Multiple(() =>
        {
            Assert.That(contract.ExpiresAtUtc, Is.EqualTo(expires + Hold));
            Assert.That(contract.ExpiresAtSydney, Is.EqualTo(EscrowEngine.ToSydneyText(expires + Hold)));
        });
    }

    /// <summary>A second "freeze" doesn't start the hold again, and each hold counts once.</summary>
    [Test]
    public void EachHoldCountsOnce()
    {
        var id = this.CreateReservedDirect(24);
        this._engine.SetFrozen(id, freeze: true, "check", Now.AddMinutes(10));
        this._engine.SetFrozen(id, freeze: true, "still", Now.AddMinutes(100));
        this._engine.SetFrozen(id, freeze: false, "ok", Now.AddMinutes(10) + Hold);
        this.HoldFor(id, Now.AddMinutes(15) + Hold);

        Assert.That(this.Get(id).DirectVnd!.PaymentDeadlineUtc, Is.EqualTo(Now.AddMinutes(30) + Hold + Hold));
    }

    /// <summary>A second "unfreeze" (e.g. by another admin) doesn't put a reserved contract back on sale.</summary>
    [Test]
    public void ASecondReleaseChangesNothing()
    {
        var id = this.CreateReservedDirect(24);
        this.HoldFor(id, Now.AddMinutes(10));
        Assert.Multiple(() =>
        {
            Assert.That(this._engine.SetFrozen(id, freeze: false, "again", Now.AddMinutes(20) + Hold), Is.False);
            Assert.That(this.Get(id).Status, Is.EqualTo(EscrowContractStatus.ReservedForPayment));
            Assert.That(this.Get(id).DirectVnd!.PaymentDeadlineUtc, Is.EqualTo(Now.AddMinutes(30) + Hold));
        });
    }

    /// <summary>A contract which was held before the time was noted is released with its old times.</summary>
    [Test]
    public void AHoldWithoutANotedTimeMovesNothing()
    {
        var id = this.CreateReservedDirect(24);
        this._engine.SetFrozen(id, freeze: true, "check", Now.AddMinutes(10));
        this._store.Mutate(data =>
        {
            data.Contracts.Single().FrozenAtUtc = null;
            return (true, true);
        });
        this._engine.SetFrozen(id, freeze: false, "ok", Now.AddMinutes(20));

        Assert.That(this.Get(id).DirectVnd!.PaymentDeadlineUtc, Is.EqualTo(Now.AddMinutes(30)));
    }

    private static EscrowItemSnapshot[] CreateItems() => [new EscrowItemSnapshot { Group = 0, Number = 1, Level = 9, NameEn = "Sword" }];

    private string CreateReservedDirect(int deadlineHours)
    {
        var id = this._direct.CreateDirectVndContract("s1", "S1", string.Empty, CreateItems(), 0, null, 200_000, "970436", "VCB", "123", "S1", 0, null, deadlineHours, true, Now).Contract!.ContractId;
        Assert.That(this._direct.ReserveForPayment("b1", "B1", id, Now, _ => true).Error, Is.EqualTo("Ok"));
        return id;
    }

    private void HoldFor(string contractId, DateTime start)
    {
        Assert.That(this._engine.SetFrozen(contractId, freeze: true, "check", start), Is.True);
        Assert.That(this._engine.SetFrozen(contractId, freeze: false, "ok", start + Hold), Is.True);
    }

    private EscrowContract Get(string contractId) => this._store.Read(data => data.Contracts.Single(c => c.ContractId == contractId));
}
