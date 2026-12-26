// <copyright file="OldRowsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup.Tests;

using System.Threading;
using HNMO.Interfaces;
using Microsoft.Extensions.DependencyInjection;
using static HNMO.Startup.Tests.JourneySteps;

/// <summary>Starts with a real database whose rows are from an older version, or damaged. The program says which rows are wrong and goes on, or it says why it can't start.</summary>
[TestFixture]
[NonParallelizable]
internal sealed class OldRowsTests
{
    private const string Wrong = "11111111-2222-3333-4444-555555555555";

    /// <summary>A row with an unknown attribute, one without its reference and an empty table are named. All servers run, and a player can enter.</summary>
    /// <param name="season">The key of the realm.</param>
    /// <param name="port">The port of the first game server for the client.</param>
    /// <param name="version">The version of the client.</param>
    /// <returns>The task.</returns>
    [TestCase("s6", 45901, "10404")]
    [TestCase("classic", 45901, "09704")]
    public async Task WrongRowsAreNamedAsync(string season, int port, string version)
    {
        var offset = RunningRealm.FindPortOffset();
        var extensions = GetRealContent(offset);
        await using var database = await StartOnceAsync(season, extensions, offset).ConfigureAwait(false);
        var attribute = await database.ExecuteAsync($"""
            UPDATE config."MonsterAttribute" SET "AttributeDefinitionId" = '{Wrong}'
            WHERE "Id" = (SELECT x."Id" FROM config."MonsterAttribute" x JOIN config."MonsterDefinition" m ON m."Id" = x."MonsterDefinitionId" WHERE m."Number" = 3 ORDER BY x."Id" LIMIT 1)
            RETURNING "Id"
            """).ConfigureAwait(false);
        var warp = await database.ExecuteAsync("""UPDATE config."WarpInfo" SET "GateId" = NULL WHERE "Id" = (SELECT "Id" FROM config."WarpInfo" WHERE "Index" = 3) RETURNING "Id" """).ConfigureAwait(false);
        await database.ExecuteAsync("""DELETE FROM config."JewelMix" """).ConfigureAwait(false);

        await using var realm = await RunningRealm.StartAsync(season, extensions, offset, database.ConnectionSettings, args: "-autostart").ConfigureAwait(false);
        Assert.That(realm.Services.GetRequiredService<IServerProvider>().Servers.Select(x => x.ServerState), Is.All.EqualTo(ServerState.Started));
        var problems = extensions.Problems.Where(x => x.Contains("stored rows", StringComparison.Ordinal) || x.Contains("stored configuration", StringComparison.Ordinal)).ToList();
        Assert.Multiple(() =>
        {
            Assert.That(problems, Has.Count.EqualTo(3));
            Assert.That(problems, Has.One.StartsWith("36 stored rows of \"MonsterAttribute\" have no valid \"AttributeDefinition\".").And.One.Contains($"MonsterAttribute ({attribute}): there is no {Wrong}"));
            Assert.That(problems, Has.One.StartsWith("1 stored rows of \"WarpInfo\" have no valid \"Gate\".").And.One.Contains($"({warp})"));
            Assert.That(problems, Has.One.EqualTo("The stored configuration has nothing in: \"JewelMix\". The game runs without it."));
        });

        await using var client = await ConnectAsync(realm, port, version).ConfigureAwait(false);
        var player = await EnterAsync(realm, client, "test0", "test0Dk").ConfigureAwait(false);
        Assert.That(player.CurrentMap, Is.Not.Null);
        Assert.That(await realm.EndAsync().ConfigureAwait(false), Is.Zero);
    }

    /// <summary>Without its configuration, the rest of a game isn't mixed with new data. The program says why it ends, and changes nothing.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task GameWithoutConfigurationIsRefusedAsync()
    {
        var offset = RunningRealm.FindPortOffset();
        var extensions = GetRealContent(offset);
        await using var database = await StartOnceAsync("s6", extensions, offset).ConfigureAwait(false);
        await database.ExecuteAsync("""DELETE FROM config."GameConfiguration" """).ConfigureAwait(false);
        const string Count = """SELECT (SELECT count(*) FROM config."GameConfiguration") * 1000000 + (SELECT count(*) FROM config."ItemDefinition")""";
        var before = await database.ExecuteAsync(Count).ConfigureAwait(false);

        var host = new RealmHost(extensions)
        {
            GetVariable = x => x == "HNMO_SEASON" ? "s6" : null,
            ConnectionSettingsPath = database.ConnectionSettings,
            SettingsFolder = TestContext.CurrentContext.WorkDirectory,
        };
        Assert.That(await host.RunAsync(["-autostart", "-resolveIP:loopback"], CancellationToken.None).ConfigureAwait(false), Is.EqualTo(1));
        Assert.That(extensions.Problems.Single(), Does.Contain("its table GameConfiguration is empty. Nothing was changed.").And.Contain("Chưa có gì thay đổi."));
        Assert.That(await database.ExecuteAsync(Count).ConfigureAwait(false), Is.EqualTo(before));
    }

    private static async Task<TestRealmDatabase> StartOnceAsync(string season, TestExtensions extensions, int offset)
    {
        var result = await TestRealmDatabase.CreateAsync(season).ConfigureAwait(false);
        await using var realm = await RunningRealm.StartAsync(season, extensions, offset, result.ConnectionSettings, args: "-autostart").ConfigureAwait(false);
        Assert.That(await realm.EndAsync().ConfigureAwait(false), Is.Zero);
        CheckProblems(extensions);
        extensions.Log.Clear();
        return result;
    }
}
