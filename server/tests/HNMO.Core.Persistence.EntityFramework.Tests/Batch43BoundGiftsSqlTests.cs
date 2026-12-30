// <copyright file="Batch43BoundGiftsSqlTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework.Tests;

/// <summary>Non-PostgreSQL unit tests for Batch #43 bound gift serial loading SQL.</summary>
[TestFixture]
public class Batch43BoundGiftsSqlTests
{
    /// <summary>BuildLoadBoundGiftSerialsSql selects Serial from data.GiftItemTag where IsBound = true and is strictly read-only.</summary>
    [Test]
    public void BuildLoadBoundGiftSerialsSqlIsReadOnlyAndFiltersBoundRows()
    {
        var sql = LegacyDatabaseUpgrade.BuildLoadBoundGiftSerialsSql();
        Assert.Multiple(() =>
        {
            Assert.That(sql, Does.Contain("SELECT \"Serial\""));
            Assert.That(sql, Does.Contain("FROM data.\"GiftItemTag\""));
            Assert.That(sql, Does.Contain("WHERE \"IsBound\" = true"));
            Assert.That(sql, Does.Not.Contain("UPDATE").IgnoreCase);
            Assert.That(sql, Does.Not.Contain("DELETE").IgnoreCase);
            Assert.That(sql, Does.Not.Contain("DROP").IgnoreCase);
            Assert.That(sql, Does.Not.Contain("ALTER").IgnoreCase);
            Assert.That(sql, Does.Not.Contain("INSERT").IgnoreCase);
        });
    }
}
