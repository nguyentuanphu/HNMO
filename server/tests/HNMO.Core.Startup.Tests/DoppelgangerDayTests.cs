// <copyright file="DoppelgangerDayTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup.Tests;

using static HNMO.Startup.Tests.JourneySteps;

/// <summary>The doppelganger event through the real port and with the real rows.</summary>
[TestFixture]
[NonParallelizable]
internal sealed class DoppelgangerDayTests
{
    private const string Knight = "quest3Dk";

    /// <summary>A player holds out once, and loses once.</summary>
    /// <param name="season">The key of the realm.</param>
    /// <param name="port">The port of the client's version at the first realm.</param>
    /// <param name="version">The version of the client.</param>
    /// <returns>The task.</returns>
    [TestCase("s6", 45901, "10404")]
    [TestCase("s9", 45902, "20404")]
    public async Task DoppelgangerAsync(string season, int port, string version)
    {
        var offset = RunningRealm.FindPortOffset();
        var extensions = GetRealContent(offset);
        await using var database = await TestRealmDatabase.CreateAsync(season).ConfigureAwait(false);
        await using var realm = await RunningRealm.StartAsync(season, extensions, offset, database.ConnectionSettings, args: "-autostart").ConfigureAwait(false);
        await using var client = await ConnectAsync(realm, port, version).ConfigureAwait(false);
        var player = await EnterAsync(realm, client, "quest3", Knight).ConfigureAwait(false);
        EventSteps.Strengthen(player);
        await DoppelgangerSteps.HoldOutAsync(client, player).ConfigureAwait(false);
        await DoppelgangerSteps.LoseAsync(client, player).ConfigureAwait(false);
        await LeaveAsync(client, realm, Knight).ConfigureAwait(false);
        Assert.That(await realm.EndAsync().ConfigureAwait(false), Is.Zero);
        CheckProblems(extensions);
    }
}
