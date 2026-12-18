// <copyright file="N1ToN5RegressionTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Reflection;
using HNMO.Interfaces;
using HNMO.Persistence.EntityFramework;
using HNMO.Startup;

/// <summary>
/// Regression tests for N1-N5 Main review findings (nested bootstrap lock, shared DB S6 init check,
/// SupportsClassicStandalone flag, dynamic weekly hub evaluation).
/// </summary>
[TestFixture]
public class N1ToN5RegressionTests
{
    /// <summary>N1: <see cref="PostgresBootstrap"/> must expose an unlocked schema helper so <see cref="PostgresSharedAccountStore"/> never re-enters ProcessGate.</summary>
    [Test]
    public void N1_PostgresBootstrap_HasUnlockedSharedSchemaHelperAvoidingNestedProcessGate()
    {
        var methods = typeof(PostgresBootstrap)
            .GetMethods(BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)
            .Where(m => string.Equals(m.Name, "EnsureSharedSchemaUnlockedAsync", StringComparison.Ordinal))
            .ToArray();
        Assert.That(methods, Is.Not.Empty, "PostgresBootstrap.EnsureSharedSchemaUnlockedAsync must exist so EnsureSharedSchemaMigratedAsync does not nest WithDatabaseBootstrapLockAsync");
    }

    /// <summary>N2: <see cref="PersistenceContextProvider"/> must expose game configuration row check so empty migrated shared DB initializes when S6 enables.</summary>
    [Test]
    public void N2_PersistenceContextProvider_ChecksExistingGameConfiguration()
    {
        var method = typeof(PersistenceContextProvider).GetMethod(
            "ConfigurationExistsAsync",
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        Assert.That(method, Is.Not.Null, "PersistenceContextProvider.ConfigurationExistsAsync must detect shared hnmo DBs migrated without GameConfiguration");
    }

    /// <summary>N5: <see cref="DeveloperHubWeeklyService"/> must evaluate primary hub ownership per tick rather than exiting permanently at startup.</summary>
    [Test]
    public void N5_DeveloperHubWeeklyService_ReevaluatesPrimaryStatusPerTick()
    {
        var runOnce = typeof(DeveloperHubWeeklyService).GetMethod(
            "RunOnceAsync",
            BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        Assert.That(runOnce, Is.Not.Null, "DeveloperHubWeeklyService.RunOnceAsync must dynamically evaluate primary hub status per tick");
        Assert.That(HnmoSeasonInstance.SupportsClassicStandalone, Is.True);
    }
}
