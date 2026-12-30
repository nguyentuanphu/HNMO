// <copyright file="SharedDbTopologyValidatorTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Tests;

using HNMO.Interfaces;
using NUnit.Framework;

/// <summary>
/// Unit tests for <see cref="SharedDbTopologyValidator"/> (<c>HVR-110-SHARED-DB-TOPOLOGY</c>).
/// </summary>
[TestFixture]
public sealed class SharedDbTopologyValidatorTests
{
    /// <summary>Verifies single-DB S6.3 (2PC optional) vs multi-DB S9/Arena with max_prepared_transactions=0 vs 64.</summary>
    [Test]
    public void Validate_DistinguishesSameDbFromSeparateDb2PcRequirements()
    {
        // 1. Single-DB S6.3 with max_prepared_transactions=0 -> Valid, 2PC not required
        var singleDb = SharedDbTopologyValidator.Validate(
            [new RealmDatabaseSpec("s6", "hnmo", "hnmo")],
            maxPreparedTransactions: 0);

        Assert.That(singleDb.Mode, Is.EqualTo(SharedDbTopologyMode.SameDatabase));
        Assert.That(singleDb.RequiresTwoPhaseCommit, Is.False);
        Assert.That(singleDb.IsValid, Is.True);
        Assert.That(singleDb.SeparateDatabaseRealms, Is.Empty);

        // 2. Multi-DB S6 + S9 + Arena with max_prepared_transactions=0 -> Invalid with postgresql.conf remediation
        var multiRealms = new[]
        {
            new RealmDatabaseSpec("s6", "hnmo", "hnmo"),
            new RealmDatabaseSpec("s9", "hnmo_s9", "hnmo"),
            new RealmDatabaseSpec("arena", "hnmo_arena", "hnmo"),
        };

        var multiZero = SharedDbTopologyValidator.Validate(multiRealms, maxPreparedTransactions: 0);
        Assert.That(multiZero.Mode, Is.EqualTo(SharedDbTopologyMode.SeparateDatabaseSharedCoins));
        Assert.That(multiZero.RequiresTwoPhaseCommit, Is.True);
        Assert.That(multiZero.IsValid, Is.False);
        Assert.That(multiZero.SeparateDatabaseRealms, Is.EqualTo(new[] { "arena", "s9" }));
        Assert.That(multiZero.RemediationEn, Does.Contain("postgresql.conf"));
        Assert.That(multiZero.RemediationVi, Does.Contain("postgresql.conf"));

        // 3. Multi-DB with max_prepared_transactions=64 -> Valid
        var multiOk = SharedDbTopologyValidator.Validate(multiRealms, maxPreparedTransactions: 64);
        Assert.That(multiOk.IsValid, Is.True);
        Assert.That(multiOk.RemediationEn, Is.Null);
    }
}
