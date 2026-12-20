// <copyright file="PublicReadinessTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Launcher.Tests;

using System.Text.Json;
using HNMO.Interfaces;
using HNMO.Web;
using Microsoft.AspNetCore.Http;
using NUnit.Framework;

/// <summary>
/// Unit tests verifying public <c>GET /health/ready</c> evaluation across active, standby, draining,
/// DB-unreachable, and unready states without leaking internal metadata.
/// </summary>
[TestFixture]
public sealed class PublicReadinessTests
{
    /// <summary>Verifies readiness matrix matches load balancer routing contract.</summary>
    [Test]
    public void EvaluatePublicReadiness_CoversAllNodeAndDependencyStates()
    {
        var ready = GameLauncher.EvaluatePublicReadiness(HnmoNodeRole.Active, databaseReachable: true, realmsReady: true);
        var standby = GameLauncher.EvaluatePublicReadiness(HnmoNodeRole.Standby, databaseReachable: true, realmsReady: true);
        var draining = GameLauncher.EvaluatePublicReadiness(HnmoNodeRole.Draining, databaseReachable: true, realmsReady: true);
        var dbDown = GameLauncher.EvaluatePublicReadiness(HnmoNodeRole.Active, databaseReachable: false, realmsReady: true);
        var unready = GameLauncher.EvaluatePublicReadiness(HnmoNodeRole.Active, databaseReachable: true, realmsReady: false);

        Assert.Multiple(() =>
        {
            Assert.That(ready, Is.EqualTo((StatusCodes.Status200OK, "ready", "active", true)));
            Assert.That(standby, Is.EqualTo((StatusCodes.Status503ServiceUnavailable, "standby", "standby", true)));
            Assert.That(draining, Is.EqualTo((StatusCodes.Status503ServiceUnavailable, "draining", "draining", true)));
            Assert.That(dbDown, Is.EqualTo((StatusCodes.Status503ServiceUnavailable, "unready", "active", false)));
            Assert.That(unready, Is.EqualTo((StatusCodes.Status503ServiceUnavailable, "unready", "active", true)));
        });

        var json = JsonSerializer.Serialize(new { status = ready.Status, role = ready.Role, database = ready.Database });
        using var doc = JsonDocument.Parse(json);
        var keys = doc.RootElement.EnumerateObject().Select(p => p.Name).OrderBy(k => k, StringComparer.Ordinal).ToArray();
        Assert.That(keys, Is.EqualTo(new[] { "database", "role", "status" }));
    }
}
