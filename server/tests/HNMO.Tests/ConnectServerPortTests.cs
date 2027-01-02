// <copyright file="ConnectServerPortTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.Interfaces;
using HNMO.Startup;

/// <summary>
/// The web connect server's port follows the host settings' ConnectServerPort plus the season's offset, the port the
/// launcher and seasons.json expect for Season 6.3, Season 9 and the Arena.
/// </summary>
[TestFixture]
public class ConnectServerPortTests
{
    /// <summary>
    /// A non-default host port moves every season's web connect server: Season 6.3's, Season 9's (+100), Arena's (+200),
    /// and Classic 0.97d's (+300).
    /// </summary>
    /// <param name="season">The season key.</param>
    /// <param name="stored">The definition's port in that season's database.</param>
    /// <param name="expected">The port the launcher waits for.</param>
    [TestCase(HnmoSeasonInstance.SeasonSix, 44406, 44436)]
    [TestCase(HnmoSeasonInstance.SeasonNine, 44506, 44536)]
    [TestCase(HnmoSeasonInstance.Arena, 44606, 44636)]
    [TestCase(HnmoSeasonInstance.Classic, 44706, 44736)]
    public void ANonDefaultHostPortAppliesWithTheSeasonsOffset(string season, int stored, int expected)
    {
        var offset = HnmoSeasonInstance.PortOffsetFor(season);
        Assert.That(ConnectServerContainer.ResolveClientListenerPort(stored, 44436, offset), Is.EqualTo(expected));
    }

    /// <summary>With the default host port, no host settings or a port an administrator set on the definition, the definition's port stays.</summary>
    [Test]
    public void TheDefinitionsPortStaysOtherwise()
    {
        var s9 = HnmoSeasonInstance.SeasonNinePortOffset;
        Assert.That(ConnectServerContainer.ResolveClientListenerPort(44506, 44406, s9), Is.EqualTo(44506));
        Assert.That(ConnectServerContainer.ResolveClientListenerPort(44506, null, s9), Is.EqualTo(44506));
        Assert.That(ConnectServerContainer.ResolveClientListenerPort(44506, 0, s9), Is.EqualTo(44506));

        // The classic (desktop) connect server and a port changed in the admin panel aren't touched.
        Assert.That(ConnectServerContainer.ResolveClientListenerPort(44505, 44436, s9), Is.EqualTo(44505));
        Assert.That(ConnectServerContainer.ResolveClientListenerPort(45000, 44436, s9), Is.EqualTo(45000));

        // Season 9's database before its first-start move still has 44406: that one is not Season 9's web port.
        Assert.That(ConnectServerContainer.ResolveClientListenerPort(44406, 44436, s9), Is.EqualTo(44406));
    }

    /// <summary>Synthesized Shared Host ConnectServer definitions apply <see cref="HostSettings.PortOffset"/> without touching the database.</summary>
    [Test]
    public void BuildSharedHostDefinitions_AppliesPortOffsetToSynthesizedListeners()
    {
        var previousEnv = Environment.GetEnvironmentVariable(DeveloperFolderPortPlanner.EnvironmentVariableName);
        try
        {
            Environment.SetEnvironmentVariable(DeveloperFolderPortPlanner.EnvironmentVariableName, null);

            var withoutOffset = ConnectServerContainer.BuildSharedHostDefinitions(
                new HostSettings { ConnectServerPort = 44406, PortOffset = 0, SeasonSixEnabled = true },
                []);
            Assert.That(
                withoutOffset.Select(d => d.Definition.ClientListenerPort).OrderBy(p => p),
                Is.EqualTo(new[] { 44405, 44406 }));

            var withOffset = ConnectServerContainer.BuildSharedHostDefinitions(
                new HostSettings { ConnectServerPort = 44406, PortOffset = 4000, SeasonSixEnabled = true },
                []);
            Assert.That(
                withOffset.Select(d => d.Definition.ClientListenerPort).OrderBy(p => p),
                Is.EqualTo(new[] { 48405, 48406 }));
        }
        finally
        {
            Environment.SetEnvironmentVariable(DeveloperFolderPortPlanner.EnvironmentVariableName, previousEnv);
        }
    }
}
