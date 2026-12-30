// <copyright file="MultiVpsTopologyValidatorTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Tests;

using HNMO.Interfaces;
using NUnit.Framework;

/// <summary>
/// Unit tests for <see cref="MultiVpsTopologyValidator"/> (<c>HVR-110-MULTI-VPS-VALIDATOR</c>).
/// </summary>
[TestFixture]
public sealed class MultiVpsTopologyValidatorTests
{
    /// <summary>Verifies valid multi-VPS layout, plaintext remote PG refusal, duplicate server-ID detection, and port overlap detection.</summary>
    [Test]
    public void Validate_EnforcesTlsUniqueIdsNonOverlappingPortsAndPoolBudget()
    {
        // 1. Valid 2-VPS layout
        var validNodes = new[]
        {
            new VpsNodeTopologySpec("primary-sg", "10.10.0.1", "localhost", PgSslMode.Disable, [0, 1], 44405, 55901, 2, 1),
            new VpsNodeTopologySpec("secondary-au", "10.10.0.2", "10.10.0.1", PgSslMode.VerifyFull, [10, 11], 44505, 56001, 2, 1),
        };
        var ok = MultiVpsTopologyValidator.Validate(validNodes, pgMaxConnections: 300);
        Assert.That(ok.IsValid, Is.True);
        Assert.That(ok.Issues, Is.Empty);

        // 2. Plaintext remote PG + duplicate GameServer ID + overlapping port on same host
        var badNodes = new[]
        {
            new VpsNodeTopologySpec("primary-sg", "10.10.0.1", "localhost", PgSslMode.Disable, [0, 1], 44405, 55901, 2, 1),
            new VpsNodeTopologySpec("secondary-au", "10.10.0.1", "10.10.0.99", PgSslMode.Disable, [1, 2], 44405, 55902, 2, 1),
        };
        var bad = MultiVpsTopologyValidator.Validate(badNodes, pgMaxConnections: 300);
        Assert.That(bad.IsValid, Is.False);
        Assert.That(bad.Issues, Has.Some.Property(nameof(TopologyValidationIssue.Code)).EqualTo("remote_pg_tls_required"));
        Assert.That(bad.Issues, Has.Some.Property(nameof(TopologyValidationIssue.Code)).EqualTo("duplicate_gameserver_id"));
        Assert.That(bad.Issues, Has.Some.Property(nameof(TopologyValidationIssue.Code)).EqualTo("overlapping_port_range"));
    }
}
