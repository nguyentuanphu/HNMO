// <copyright file="SeasonLoginsLogCheckTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

/// <summary>
/// Unit tests for PostgreSQL log error-code matching used by <see cref="SeasonLoginsPostgresTests"/>.
/// </summary>
[TestFixture]
public sealed class SeasonLoginsLogCheckTests
{
    /// <summary>Verifies timestamp digits such as <c>07:11:52.842501+00</c> do not trigger a false 42501 alarm.</summary>
    [Test]
    public void ContainsPermissionDeniedErrorCode_IgnoresTimestampsAndDetectsSqlState()
    {
        Assert.Multiple(() =>
        {
            Assert.That(SeasonLoginsPostgresTests.ContainsPermissionDeniedErrorCode("2027-01-02 07:11:52.842501+00 LOG: checkpoint complete"), Is.False);
            Assert.That(SeasonLoginsPostgresTests.ContainsPermissionDeniedErrorCode("2027-01-02 07:11:52.842501+00 ERROR: permission denied"), Is.False);
            Assert.That(SeasonLoginsPostgresTests.ContainsPermissionDeniedErrorCode("SQLSTATE 42501: permission denied for table Account"), Is.True);
            Assert.That(SeasonLoginsPostgresTests.ContainsPermissionDeniedErrorCode("SqlState: 42501"), Is.True);
            Assert.That(SeasonLoginsPostgresTests.ContainsPermissionDeniedErrorCode("ERROR: 42501 permission denied"), Is.True);
            Assert.That(SeasonLoginsPostgresTests.ContainsPermissionDeniedErrorCode("2027-01-02,42501,permission denied"), Is.True);
        });
    }
}
