// <copyright file="FirewallRuleScriptGeneratorTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Tests;

using HNMO.Interfaces;
using NUnit.Framework;

/// <summary>
/// Unit tests for <see cref="FirewallRuleScriptGenerator"/> (<c>HVR-110-FIREWALL-GEN</c>).
/// </summary>
[TestFixture]
public sealed class FirewallRuleScriptGeneratorTests
{
    /// <summary>Verifies 1-realm vs 4-realm script generation and strict refusal of DB, AdminPanel, and WebBridge ports.</summary>
    [Test]
    public void Generate_CoversOneAndFourRealmsAndRefusesDbOrInternalPorts()
    {
        var oneRealm = new HostSettings
        {
            SeasonSixEnabled = true,
            WebPort = 8080,
            AdminPort = 8095,
            DatabasePort = 56932,
        };

        var r1 = FirewallRuleScriptGenerator.Generate(oneRealm);
        Assert.That(r1.Succeeded, Is.True);
        Assert.That(r1.AllowedPublicPorts, Is.EqualTo(new[] { 8080, 44405, 45901 }));
        Assert.That(r1.PowerShellScript, Does.Contain("New-NetFirewallRule"));
        Assert.That(r1.UfwScript, Does.Contain("sudo ufw allow 44405/tcp"));
        Assert.That(r1.PowerShellScript, Does.Not.Contain("56932"));
        Assert.That(r1.PowerShellScript, Does.Not.Contain("8095"));

        var fourRealms = new HostSettings
        {
            SeasonSixEnabled = true,
            SeasonNineEnabled = true,
            ArenaEnabled = true,
            ClassicEnabled = true,
            WebPort = 8080,
            AdminPort = 8095,
            DatabasePort = 56932,
        };

        var r4 = FirewallRuleScriptGenerator.Generate(fourRealms);
        Assert.That(r4.Succeeded, Is.True);
        Assert.That(r4.AllowedPublicPorts.Count, Is.EqualTo(9)); // Web + 4*(CS + GS)

        // Refuse DB, AdminPanel, and WebBridge ports explicitly
        foreach (var forbiddenPort in new[] { 5432, 56932, 8095, 47390 })
        {
            var denied = FirewallRuleScriptGenerator.Generate(oneRealm, [8080, forbiddenPort]);
            Assert.That(denied.Succeeded, Is.False);
            Assert.That(denied.ErrorCode, Is.EqualTo("forbidden_internal_or_db_port"));
            Assert.That(denied.MessageEn, Does.Contain("Refused"));
            Assert.That(denied.MessageVi, Does.Contain("Từ chối"));
        }
    }
}
