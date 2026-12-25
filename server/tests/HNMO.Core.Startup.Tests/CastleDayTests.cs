// <copyright file="CastleDayTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup.Tests;

using HNMO.GameLogic;
using static HNMO.Startup.Tests.JourneySteps;

/// <summary>The blood castle and the chaos castle through the real port and with the real rows.</summary>
[TestFixture]
[NonParallelizable]
internal sealed class CastleDayTests
{
    private const string Knight = "test4Dk";
    private const string Wizard = "test2Dw";

    /// <summary>Two players spend their time in both castles, where the realm has them.</summary>
    /// <param name="season">The key of the realm.</param>
    /// <param name="port">The port of the client's version at the first realm.</param>
    /// <param name="version">The version of the client.</param>
    /// <returns>The task.</returns>
    [TestCase("s6", 45901, "10404")]
    [TestCase("s9", 45902, "20404")]
    [TestCase("classic", 45902, "20404")]
    public async Task CastlesAsync(string season, int port, string version)
    {
        var offset = RunningRealm.FindPortOffset();
        var extensions = GetRealContent(offset);
        await using var database = await TestRealmDatabase.CreateAsync(season).ConfigureAwait(false);
        await using var realm = await RunningRealm.StartAsync(season, extensions, offset, database.ConnectionSettings, args: "-autostart").ConfigureAwait(false);
        await using var client = await ConnectAsync(realm, port, version).ConfigureAwait(false);
        await using var otherClient = await ConnectAsync(realm, port, version).ConfigureAwait(false);
        var player = await EnterAsync(realm, client, "test4", Knight).ConfigureAwait(false);
        EventSteps.Strengthen(player);
        if (season == "classic")
        {
            await CastleSteps.CheckNoChaosAsync(client, player).ConfigureAwait(false);
        }
        else
        {
            var other = await EnterAsync(realm, otherClient, "test2", Wizard).ConfigureAwait(false);
            await CastleSteps.BeLastAsync(client, player, otherClient, other).ConfigureAwait(false);
            await LeaveAsync(otherClient, realm, Wizard).ConfigureAwait(false);
        }

        Assert.That(await CastleSteps.SaveArchangelAsync(client, player).ConfigureAwait(false), Is.Positive);
        await LeaveAsync(client, realm, Knight).ConfigureAwait(false);
        Assert.That(await realm.EndAsync().ConfigureAwait(false), Is.Zero);
        CheckProblems(extensions);
    }
}
