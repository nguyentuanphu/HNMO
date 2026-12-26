// <copyright file="SiegeDayTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup.Tests;

using HNMO.GameLogic.CastleSiege;
using HNMO.GameLogic.PlugIns;
using static HNMO.Startup.Tests.GuildSteps;
using static HNMO.Startup.Tests.JourneySteps;

/// <summary>The castle siege through the real port, with the rows of the base data.</summary>
[TestFixture]
internal sealed class SiegeDayTests
{
    private const string GuildName = "Siege";
    private static readonly (string Account, string Character)[] Members = [("quest3", "quest3Dk"), ("test400", "test400Dk"), ("test300", "test300Dk")];

    /// <summary>A guild registers, breaks the gates and holds the crown. It still owns the castle after a restart.</summary>
    /// <param name="season">The key of the realm.</param>
    /// <param name="port">The port of the game server at the first realm.</param>
    /// <param name="version">The version of the client.</param>
    /// <returns>The task.</returns>
    [TestCase("s6", 45901, "10404")]
    [TestCase("s9", 45902, "20404")]
    public async Task CastleSiegeAsync(string season, int port, string version)
    {
        var offset = RunningRealm.FindPortOffset();
        var extensions = GetRealContent(offset);
        await using var database = await TestRealmDatabase.CreateAsync(season).ConfigureAwait(false);
        await using (var realm = await RunningRealm.StartAsync(season, extensions, offset, database.ConnectionSettings, args: "-autostart").ConfigureAwait(false))
        {
            var members = new List<(TestClient Client, GameLogic.Player Player)>();
            foreach (var (account, character) in Members)
            {
                var client = await ConnectAsync(realm, port, version).ConfigureAwait(false);
                members.Add((client, await EnterAsync(realm, client, account, character).ConfigureAwait(false)));
                EventSteps.Strengthen(members[^1].Player, 200_000);
            }

            var (master, masterPlayer) = members[0];
            await FoundAsync(master, masterPlayer, version, GuildName, true).ConfigureAwait(false);
            foreach (var ((client, player), index) in members.Skip(1).Select((x, i) => (x, i)))
            {
                await GoToGuildMasterAsync(client, player).ConfigureAwait(false);
                await WalkNearAsync(master, masterPlayer, player).ConfigureAwait(false);
                await JoinAsync(master, masterPlayer, client, player, [.. members.Skip(1).Take(index).Select(x => x.Player.Name)]).ConfigureAwait(false);
            }

            var steps = new SiegeSteps([.. members], GuildName);
            await steps.RegisterAsync().ConfigureAwait(false);
            await steps.ConquerAsync().ConfigureAwait(false);
            foreach (var ((client, player), index) in members.Select((x, i) => (x, i)))
            {
                await LeaveAsync(client, realm, Members[index].Character).ConfigureAwait(false);
                await client.DisposeAsync().ConfigureAwait(false);
            }

            Assert.That(await realm.EndAsync().ConfigureAwait(false), Is.Zero);
        }

        await using (var realm = await RunningRealm.StartAsync(season, extensions, offset, database.ConnectionSettings, args: "-autostart").ConfigureAwait(false))
        {
            await using var client = await ConnectAsync(realm, port, version).ConfigureAwait(false);
            var player = await EnterAsync(realm, client, Members[0].Account, Members[0].Character).ConfigureAwait(false);
            await EventSteps.WaitForPhaseAsync(client, () => CastleSiegePlugIn.GetContext(player.GameContext) is { IsReady: true }, "There is no siege.").ConfigureAwait(false);
            await SiegeSteps.CheckOwnerAsync(client, GuildName, Members[0].Character).ConfigureAwait(false);
            await LeaveAsync(client, realm, Members[0].Character).ConfigureAwait(false);
            Assert.That(await realm.EndAsync().ConfigureAwait(false), Is.Zero);
        }

        CheckProblems(extensions);
    }
}
