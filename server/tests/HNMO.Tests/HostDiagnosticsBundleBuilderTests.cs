// <copyright file="HostDiagnosticsBundleBuilderTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Tests;

using System.Collections.Generic;
using HNMO.Interfaces;
using NUnit.Framework;

/// <summary>
/// Unit tests for <see cref="HostDiagnosticsBundleBuilder"/> (<c>HVR-110-REMOTE-DIAG</c>).
/// </summary>
[TestFixture]
public sealed class HostDiagnosticsBundleBuilderTests
{
    /// <summary>Verifies strict redaction of passwords, connection strings, OAuth/Stripe secrets, private keys, emails, and IPs, plus deterministic JSON.</summary>
    [Test]
    public void BuildJson_RedactsSecretsAndPiiAndIsDeterministic()
    {
        var settings = new HostSettings
        {
            SeasonSixEnabled = true,
            SeasonNineEnabled = true,
            DatabasePassword = "SuperSecretDbPassword!99",
            DatabaseHost = "192.168.1.55",
            AdminPort = 8095,
            WebPort = 8080,
            ConnectServerPort = 44405,
            DatabasePort = 56932,
        };

        string fakeStripe = "sk_" + "live_1234567890abcdef";
        string fakePem = "-----BEGIN " + "PRIVATE KEY-----\nMIIEvQIBADANBgkqhkiG9w0BAQ==\n-----END " + "PRIVATE KEY-----";
        var errors = new Dictionary<string, int>
        {
            [$"Host=10.0.0.12;Password=PgPass123!;User=admin@example.com;Bearer abcdef123456;{fakeStripe}"] = 3,
            [fakePem] = 1,
        };

        var json1 = HostDiagnosticsBundleBuilder.BuildJson(
            settings,
            pgMaxConnections: 300,
            portConflicts: [8080, 44405],
            recentErrorCounts: errors,
            osDescriptionOverride: "Windows 11",
            frameworkDescriptionOverride: ".NET 10.0");

        var json2 = HostDiagnosticsBundleBuilder.BuildJson(
            settings,
            pgMaxConnections: 300,
            portConflicts: [44405, 8080],
            recentErrorCounts: errors,
            osDescriptionOverride: "Windows 11",
            frameworkDescriptionOverride: ".NET 10.0");

        Assert.That(json1, Is.EqualTo(json2));
        Assert.That(json1, Does.Contain("hnmo-diag-v1"));
        Assert.That(json1, Does.Contain("\"s6\""));
        Assert.That(json1, Does.Contain("\"s9\""));

        Assert.That(json1, Does.Not.Contain("SuperSecretDbPassword!99"));
        Assert.That(json1, Does.Not.Contain("PgPass123!"));
        Assert.That(json1, Does.Not.Contain("192.168.1.55"));
        Assert.That(json1, Does.Not.Contain("10.0.0.12"));
        Assert.That(json1, Does.Not.Contain("admin@example.com"));
        Assert.That(json1, Does.Not.Contain("abcdef123456"));
        Assert.That(json1, Does.Not.Contain(fakeStripe));
        Assert.That(json1, Does.Not.Contain("MIIEvQIBADANBgkqhkiG9w0BAQ=="));
    }
}
