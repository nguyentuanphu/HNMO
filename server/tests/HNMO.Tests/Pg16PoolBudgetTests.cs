// <copyright file="Pg16PoolBudgetTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Tests;

using HNMO.Interfaces;
using NUnit.Framework;

/// <summary>
/// Tests for <see cref="DatabaseConnectionLimits.EvaluatePg16PoolBudget"/> covering <c>PG16-POOL-FIX</c>.
/// </summary>
[TestFixture]
public sealed class Pg16PoolBudgetTests
{
    /// <summary>
    /// Verifies PG16 pool budgeting across <c>1, 4, 5, 6, 8, 12</c> realms and <c>100, 300, 500</c> <c>max_connections</c>
    /// with zero pool exhaustion regressions and fail-fast EN/VI diagnostics when capacity is exceeded.
    /// </summary>
    [TestCase(1, 100, false, false)]
    [TestCase(4, 100, false, false)]
    [TestCase(5, 100, false, false)]
    [TestCase(6, 100, false, false)]
    [TestCase(8, 100, true, true)]
    [TestCase(12, 100, false, true)]
    [TestCase(12, 100, true, true)]
    [TestCase(1, 300, true, false)]
    [TestCase(4, 300, true, false)]
    [TestCase(5, 300, true, false)]
    [TestCase(6, 300, true, false)]
    [TestCase(8, 300, true, false)]
    [TestCase(12, 300, true, false)]
    [TestCase(1, 500, true, false)]
    [TestCase(4, 500, true, false)]
    [TestCase(5, 500, true, false)]
    [TestCase(6, 500, true, false)]
    [TestCase(8, 500, true, false)]
    [TestCase(12, 500, true, false)]
    public void EvaluatePg16PoolBudget_RespectsHeadroomAndEmitsFailFastDiagnosticWhenExceeded(
        int realms,
        int pgMaxConnections,
        bool includeSharedHost,
        bool expectedExceeded)
    {
        var result = DatabaseConnectionLimits.EvaluatePg16PoolBudget(realms, pgMaxConnections, includeSharedHost);

        Assert.That(result.ConfiguredRealms, Is.EqualTo(realms));
        Assert.That(result.PgMaxConnections, Is.EqualTo(pgMaxConnections));
        Assert.That(result.Headroom, Is.EqualTo(DatabaseConnectionLimits.Pg16FixedHeadroom));
        Assert.That(result.ExceedsCapacity, Is.EqualTo(expectedExceeded));

        if (!expectedExceeded)
        {
            Assert.That(result.TotalAllocatedConnections + result.Headroom, Is.LessThanOrEqualTo(pgMaxConnections));
            Assert.That(result.PerRealmBudget, Is.InRange(DatabaseConnectionLimits.MinConnectionsPerRealm, DatabaseConnectionLimits.MaxConnectionsPerRealm));
            Assert.That(result.WarningEn, Is.Null);
            Assert.That(result.WarningVi, Is.Null);
        }
        else
        {
            Assert.That(result.TotalAllocatedConnections + result.Headroom, Is.GreaterThan(pgMaxConnections));
            Assert.That(result.RecommendedPgMaxConnections, Is.GreaterThan(pgMaxConnections));
            Assert.That(result.MaxSafeConcurrentRealms, Is.LessThan(realms));
            Assert.That(result.WarningEn, Is.Not.Null.And.Contains("max_connections"));
            Assert.That(result.WarningVi, Is.Not.Null.And.Contains("max_connections"));
        }
    }
}
