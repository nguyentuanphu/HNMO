// <copyright file="ExternalRestoreAndFailoverTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Launcher.Tests;

using HNMO.Web;
using NUnit.Framework;

/// <summary>
/// Unit tests verifying external PostgreSQL destructive restore refusal guard.
/// </summary>
[TestFixture]
public sealed class ExternalRestoreAndFailoverTests
{
    /// <summary>Verifies destructive local DB restore throws actionable PITR error for external DBs and allows local DBs.</summary>
    [Test]
    public void EnsureLocalDatabaseRestoreAllowed_RefusesExternalAndAllowsLocal()
    {
        Assert.DoesNotThrow(() => DatabaseRestoreCoordinator.EnsureLocalDatabaseRestoreAllowed(isExternalDatabase: false));

        var ex = Assert.Throws<InvalidOperationException>(
            () => DatabaseRestoreCoordinator.EnsureLocalDatabaseRestoreAllowed(isExternalDatabase: true));
        Assert.That(ex!.Message, Does.Contain("externalDatabaseRestoreRequiresExternalTool"));
        Assert.That(ex.Message, Does.Contain("PITR"));
    }

    /// <summary>Verifies <c>hnmo_s6</c> is allowlisted for restore/discovery and resolved by <see cref="GameLauncher.SeasonDatabaseName"/>.</summary>
    [Test]
    public void DatabaseRestoreCoordinator_AllowsSplitSeasonSixDatabase()
    {
        Assert.Multiple(() =>
        {
            Assert.That(DatabaseRestoreCoordinator.IsSafeDatabaseIdentifier("hnmo_s6"), Is.True);
            Assert.That(GameLauncher.SeasonDatabaseName(HNMO.Interfaces.HnmoSeasonInstance.SeasonSix, splitSeasonSix: false), Is.EqualTo("hnmo"));
            Assert.That(GameLauncher.SeasonDatabaseName(HNMO.Interfaces.HnmoSeasonInstance.SeasonSix, splitSeasonSix: true), Is.EqualTo("hnmo_s6"));
        });
    }
}
