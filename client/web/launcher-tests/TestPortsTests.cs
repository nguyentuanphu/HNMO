// <copyright file="TestPortsTests.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

using HNMO.Interfaces;
using NUnit.Framework;

namespace HNMO.Launcher.Tests;

/// <summary>
/// Tests for <see cref="TestPorts"/>.
/// </summary>
[TestFixture]
public class TestPortsTests
{
    /// <summary>No season has a port of another season, of an admin panel or of the database.</summary>
    [Test]
    public void ThePortsOfAllSeasonsAreDifferent()
    {
        for (var i = 0; i < 20; i++)
        {
            var (connect, admin, database, web) = TestPorts.FindForAllSeasonsAndWeb();
            int[] ports =
            [
                connect, connect + HnmoSeasonInstance.SeasonNinePortOffset, connect + HnmoSeasonInstance.ArenaPortOffset, connect + HnmoSeasonInstance.ClassicPortOffset,
                admin, admin + 1, admin + 2, admin + 3,
                database,
                web,
            ];
            Assert.That(ports, Is.Unique);
            Assert.That(ports, Has.All.LessThan(32_768));
        }
    }
}
