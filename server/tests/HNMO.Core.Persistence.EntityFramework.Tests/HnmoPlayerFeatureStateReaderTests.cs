// <copyright file="HnmoPlayerFeatureStateReaderTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework.Tests;

using HNMO.Persistence.EntityFramework.Originals;
using Npgsql;

/// <summary>Unit tests for <see cref="HnmoPlayerFeatureStateReader"/> SQL contracts and missing-table handling.</summary>
[TestFixture]
internal sealed class HnmoPlayerFeatureStateReaderTests
{
    /// <summary>Verifies parameterized SQL queries target <c>hnmo.player_feature_state</c> safely and recognize SQLSTATE <c>42P01</c>.</summary>
    [Test]
    public void SqlContractsAndMissingTableDetectionAreValid()
    {
        Assert.Multiple(() =>
        {
            Assert.That(HnmoPlayerFeatureStateReader.SelectByFeatureAndScopeSql, Does.Contain("hnmo.player_feature_state"));
            Assert.That(HnmoPlayerFeatureStateReader.SelectByFeatureAndScopeSql, Does.Contain("@feature"));
            Assert.That(HnmoPlayerFeatureStateReader.SelectByFeatureAndScopeSql, Does.Contain("@scopeId"));
            Assert.That(HnmoPlayerFeatureStateReader.SelectByFeatureSql, Does.Contain("@feature"));

            var missing = new PostgresException("relation does not exist", "ERROR", "ERROR", HnmoPlayerFeatureStateReader.MissingTableSqlState);
            var other = new PostgresException("syntax error", "ERROR", "ERROR", "42601");
            Assert.That(HnmoPlayerFeatureStateReader.IsMissingTableError(missing), Is.True);
            Assert.That(HnmoPlayerFeatureStateReader.IsMissingTableError(other), Is.False);
            Assert.That(HnmoPlayerFeatureStateReader.IsMissingTableError(new InvalidOperationException("boom")), Is.False);
        });
    }
}
