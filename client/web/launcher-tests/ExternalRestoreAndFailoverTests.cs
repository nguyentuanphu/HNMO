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
}
