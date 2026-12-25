// <copyright file="TempleDayTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup.Tests;

using HNMO.GameLogic.Attributes;
using static HNMO.Startup.Tests.JourneySteps;

/// <summary>The illusion temple through the real port and with the real rows.</summary>
[TestFixture]
[NonParallelizable]
internal sealed class TempleDayTests
{
    private const string Knight = "quest2Dk";
    private const string Wizard = "quest1Dw";
    private const int TempleLevel = 220;

    /// <summary>Two players fight for the relics.</summary>
    /// <param name="season">The key of the realm.</param>
    /// <param name="port">The port of the client's version at the first realm.</param>
    /// <param name="version">The version of the client.</param>
    /// <returns>The task.</returns>
    [TestCase("s6", 45901, "10404")]
    [TestCase("s9", 45902, "20404")]
    public async Task TempleAsync(string season, int port, string version)
    {
        var offset = RunningRealm.FindPortOffset();
        var extensions = GetRealContent(offset);
        await using var database = await TestRealmDatabase.CreateAsync(season).ConfigureAwait(false);
        await using var realm = await RunningRealm.StartAsync(season, extensions, offset, database.ConnectionSettings, args: "-autostart").ConfigureAwait(false);
        await using var client = await ConnectAsync(realm, port, version).ConfigureAwait(false);
        await using var otherClient = await ConnectAsync(realm, port, version).ConfigureAwait(false);
        var player = await EnterAsync(realm, client, "quest2", Knight).ConfigureAwait(false);
        var other = await EnterAsync(realm, otherClient, "quest1", Wizard).ConfigureAwait(false);

        // Only one of the test accounts has characters of the right level.
        other.Attributes![Stats.Level] = TempleLevel;
        EventSteps.Strengthen(player);
        EventSteps.AddHealth(other);
        await TempleSteps.BringRelicsAsync(client, player, otherClient, other, () => LeaveAsync(otherClient, realm, Wizard)).ConfigureAwait(false);
        await LeaveAsync(client, realm, Knight).ConfigureAwait(false);
        Assert.That(await realm.EndAsync().ConfigureAwait(false), Is.Zero);
        CheckProblems(extensions);
    }
}
