// <copyright file="CloudflareTunnelConfigHelperTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Tests;

using HNMO.Interfaces;
using NUnit.Framework;

/// <summary>
/// Unit tests for <see cref="CloudflareTunnelConfigHelper"/> (<c>HVR-110-TUNNEL-HELPER</c>).
/// </summary>
[TestFixture]
public sealed class CloudflareTunnelConfigHelperTests
{
    /// <summary>Verifies valid YAML generation, DB-port exposure refusal, and invalid hostname rejection.</summary>
    [Test]
    public void GenerateIngressYaml_GeneratesValidConfigAndRefusesDbOrInvalidHost()
    {
        var valid = CloudflareTunnelConfigHelper.GenerateIngressYaml("tun-1234", "play.hnmo.example", 11080, databasePort: 56932);
        Assert.That(valid.Succeeded, Is.True);
        Assert.That(valid.IngressYaml, Does.Contain("hostname: play.hnmo.example"));
        Assert.That(valid.IngressYaml, Does.Contain("service: http://127.0.0.1:11080"));
        Assert.That(valid.IngressYaml, Does.Contain("http_status:404"));

        // Refuse default 5432 and custom DB port
        var db5432 = CloudflareTunnelConfigHelper.GenerateIngressYaml("tun-1234", "play.hnmo.example", 5432);
        Assert.That(db5432.Succeeded, Is.False);
        Assert.That(db5432.ErrorCode, Is.EqualTo("forbidden_db_or_internal_port"));
        Assert.That(db5432.MessageEn, Does.Contain("PostgreSQL"));
        Assert.That(db5432.MessageVi, Does.Contain("PostgreSQL"));

        var customDb = CloudflareTunnelConfigHelper.GenerateIngressYaml("tun-1234", "play.hnmo.example", 55432, databasePort: 55432);
        Assert.That(customDb.Succeeded, Is.False);
        Assert.That(customDb.ErrorCode, Is.EqualTo("forbidden_db_or_internal_port"));

        // Reject invalid hostname
        var badHost = CloudflareTunnelConfigHelper.GenerateIngressYaml("tun-1234", "not a valid host!", 11080);
        Assert.That(badHost.Succeeded, Is.False);
        Assert.That(badHost.ErrorCode, Is.EqualTo("invalid_hostname"));
    }
}
