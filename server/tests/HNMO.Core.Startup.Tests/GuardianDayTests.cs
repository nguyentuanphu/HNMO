// <copyright file="GuardianDayTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup.Tests;

using static HNMO.Startup.Tests.JourneySteps;

/// <summary>The imperial guardian through the real port and with the real rows.</summary>
[TestFixture]
[NonParallelizable]
internal sealed class GuardianDayTests
{
    private const string Knight = "quest3Dk";
    private const string Wizard = "quest1Dw";

    /// <summary>A member of a party wins.</summary>
    /// <param name="season">The key of the realm.</param>
    /// <param name="port">The port of the client's version at the first realm.</param>
    /// <param name="version">The version of the client.</param>
    /// <returns>The task.</returns>
    [TestCase("s6", 45901, "10404")]
    [TestCase("s9", 45902, "20404")]
    public async Task GuardianAsync(string season, int port, string version)
    {
        var offset = RunningRealm.FindPortOffset();
        var extensions = GetRealContent(offset);
        await using var database = await TestRealmDatabase.CreateAsync(season).ConfigureAwait(false);
        await using var realm = await RunningRealm.StartAsync(season, extensions, offset, database.ConnectionSettings, args: "-autostart").ConfigureAwait(false);
        await using var client = await ConnectAsync(realm, port, version).ConfigureAwait(false);
        await using var otherClient = await ConnectAsync(realm, port, version).ConfigureAwait(false);
        var player = await EnterAsync(realm, client, "quest3", Knight).ConfigureAwait(false);
        var other = await EnterAsync(realm, otherClient, "quest1", Wizard).ConfigureAwait(false);

        // The gates have nearly a million points of health.
        EventSteps.Strengthen(player, 500_000);
        await GuardianSteps.MakePartyAsync(client, player, otherClient, other).ConfigureAwait(false);
        await GuardianSteps.WinAsync(client, player, () => otherClient.PingAsync().AsTask()).ConfigureAwait(false);
        await LeaveAsync(client, realm, Knight).ConfigureAwait(false);
        await LeaveAsync(otherClient, realm, Wizard).ConfigureAwait(false);
        Assert.That(await realm.EndAsync().ConfigureAwait(false), Is.Zero);
        CheckProblems(extensions);
    }
}
