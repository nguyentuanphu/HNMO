// <copyright file="EscrowAcceptOperationIdTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.GameLogic.PlugIns.Escrow;
using NUnit.Framework;

/// <summary>
/// The Jewel Bank debit of an escrow accept is idempotent per operation id. An id made from the contract and the buyer
/// alone made the next attempt after a rolled-back one look "already committed", so it accepted the contract unpaid (i014).
/// </summary>
[TestFixture]
public class EscrowAcceptOperationIdTests
{
    /// <summary>Two accept attempts of the same buyer on the same contract never share the debit or the rollback id.</summary>
    [Test]
    public void TwoAttemptsWithoutARequestIdGetDifferentDebitAndRollbackIds()
    {
        var first = EscrowContractsPlugIn.AcceptAttemptScope("C-1", "buyer", null);
        var second = EscrowContractsPlugIn.AcceptAttemptScope("C-1", "buyer", null);

        Assert.That(second, Is.Not.EqualTo(first));
        Assert.That(
            EscrowContractsPlugIn.DeterministicOperationId($"escrow:accept:{second}"),
            Is.Not.EqualTo(EscrowContractsPlugIn.DeterministicOperationId($"escrow:accept:{first}")));
        Assert.That(
            EscrowContractsPlugIn.DeterministicOperationId($"escrow:accept-rollback:{second}"),
            Is.Not.EqualTo(EscrowContractsPlugIn.DeterministicOperationId($"escrow:accept-rollback:{first}")));
    }

    /// <summary>A retry of the same request (same client request id) keeps its id, so it is never charged twice.</summary>
    [Test]
    public void ARetryOfTheSameRequestKeepsItsId()
    {
        var first = EscrowContractsPlugIn.AcceptAttemptScope("C-1", "buyer", "req-7");
        var retry = EscrowContractsPlugIn.AcceptAttemptScope("C-1", "buyer", "req-7");

        Assert.That(retry, Is.EqualTo(first));
        Assert.That(
            EscrowContractsPlugIn.DeterministicOperationId($"escrow:accept:{retry}"),
            Is.EqualTo(EscrowContractsPlugIn.DeterministicOperationId($"escrow:accept:{first}")));
    }

    /// <summary>An empty request id counts as none: a new id per attempt.</summary>
    [Test]
    public void AnEmptyRequestIdCountsAsNone()
    {
        Assert.That(
            EscrowContractsPlugIn.AcceptAttemptScope("C-1", "buyer", string.Empty),
            Is.Not.EqualTo(EscrowContractsPlugIn.AcceptAttemptScope("C-1", "buyer", string.Empty)));
    }
}
