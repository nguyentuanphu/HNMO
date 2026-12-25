// <copyright file="ClientJourneyTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup.Tests;

using System.IO;
using System.Text;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.NPC;
using HNMO.GameServer;
using HNMO.Interfaces;
using HNMO.Network.Packets;
using HNMO.Network.Packets.ClientToServer;
using HNMO.Network.PlugIns;
using HNMO.Pathfinding;
using HNMO.Persistence.Initialization.Tables;
using HNMO.Persistence.Initialization.Tests;
using Microsoft.Extensions.DependencyInjection;
using GameServer = HNMO.GameServer.GameServer;

/// <summary>The whole way of a player in the real game: from an empty database to a character which is still there after the next start.</summary>
[TestFixture]
[NonParallelizable]
internal sealed class ClientJourneyTests
{
    private const string AccountName = "test0";
    private const string CharacterName = "Wanderer";
    private const int StepsAtOnce = 12;
    private const int WeakLevel = 6;

    /// <summary>A player logs in, makes a character, walks, fights, leaves and comes back, also after the realm started again.</summary>
    /// <param name="season">The key of the realm.</param>
    /// <param name="port">The port of the client's version at the first realm.</param>
    /// <param name="version">The version of the client.</param>
    /// <returns>The task.</returns>
    [TestCase("s6", 45901, "10404")]
    [TestCase("s6", 45902, "20404")]
    [TestCase("s9", 45901, "10404")]
    [TestCase("s9", 45902, "20404")]
    [TestCase("arena", 45901, "10404")]
    [TestCase("arena", 45902, "20404")]
    [TestCase("classic", 45901, "09704")]
    [TestCase("classic", 45902, "20404")]
    public async Task WholeWayAsync(string season, int port, string version)
    {
        if (Environment.GetEnvironmentVariable("HNMO_GAME_DATA") is not { Length: > 0 } folder)
        {
            Assert.Ignore("HNMO_GAME_DATA isn't set.");
            return;
        }

        await using var database = await TestRealmDatabase.CreateAsync(season).ConfigureAwait(false);
        var offset = RunningRealm.FindPortOffset();
        var extensions = new TestExtensions(x => new TableGameContent(name => Path.Combine(folder, x, name) is var path && File.Exists(path) ? File.ReadAllBytes(path) : null, _ => TestContent.Serial)) { DatabasePortOffset = offset };
        long experience;
        await using (var realm = await RunningRealm.StartAsync(season, extensions, offset, database.ConnectionSettings, args: "-autostart").ConfigureAwait(false))
        {
            await using (var client = await ConnectAsync(realm, port, version).ConfigureAwait(false))
            {
                Assert.That(await client.LogInAsync(AccountName).ConfigureAwait(false), Is.EqualTo(1), "The login");
                Assert.That(HasCharacter(await client.GetCharactersAsync().ConfigureAwait(false)), Is.False);
                await client.Connection.SendCreateCharacterAsync(CharacterName, CharacterClassNumber.DarkKnight).ConfigureAwait(false);
                Assert.That((await client.WaitForAsync("F301").ConfigureAwait(false))[4], Is.EqualTo(1), "The new character");
                await client.EnterAsync(CharacterName).ConfigureAwait(false);
                var player = await GetPlayerAsync(realm).ConfigureAwait(false);
                await FightAsync(client, player).ConfigureAwait(false);
                experience = player.SelectedCharacter!.Experience;
                await LeaveAsync(client, realm).ConfigureAwait(false);
            }

            await CheckReturnAsync(realm, port, version, experience).ConfigureAwait(false);
            Assert.That(await realm.EndAsync().ConfigureAwait(false), Is.Zero);
        }

        await using (var realm = await RunningRealm.StartAsync(season, extensions, offset, database.ConnectionSettings, args: "-autostart").ConfigureAwait(false))
        {
            await CheckReturnAsync(realm, port, version, experience).ConfigureAwait(false);
            Assert.That(await realm.EndAsync().ConfigureAwait(false), Is.Zero);
        }

        var problems = extensions.Problems.Where(x => !x.Contains("stored plug-ins aren't in this program", StringComparison.Ordinal) && !x.Contains("HNMO_PORT_OFFSET is ignored", StringComparison.Ordinal));
        Assert.That(problems.Distinct(), Is.Empty);
    }

    private static Task<TestClient> ConnectAsync(RunningRealm realm, int port, string version)
    {
        var plugIns = realm.Services.GetRequiredService<PlugInManager>();
        var key = version switch
        {
            "20404" => new ClientVersion(106, 3, ClientLanguage.English),
            "10404" => new ClientVersion(6, 3, ClientLanguage.English),
            _ => new ClientVersion(0, 97, ClientLanguage.English),
        };
        var encryption = plugIns.GetStrategy<ClientVersion, INetworkEncryptionFactoryPlugIn>(key) ?? plugIns.GetStrategy<ClientVersion, INetworkEncryptionFactoryPlugIn>(default)!;
        return TestClient.ConnectAsync(port + realm.PortOffset, encryption, version);
    }

    private static bool HasCharacter(byte[] list) => Encoding.ASCII.GetString(list).Contains(CharacterName, StringComparison.Ordinal);

    private static async Task<Player?> FindPlayerAsync(RunningRealm realm)
    {
        foreach (var server in realm.Services.GetRequiredService<IServerProvider>().Servers.OfType<GameServer>())
        {
            if ((await server.Context.GetPlayersAsync().ConfigureAwait(false)).FirstOrDefault(x => x.Name == CharacterName) is { } player)
            {
                return player;
            }
        }

        return null;
    }

    private static async Task<Player> GetPlayerAsync(RunningRealm realm)
    {
        Player? result = null;
        await WaitUntilAsync(async () => (result = await FindPlayerAsync(realm).ConfigureAwait(false)) is { CurrentMap: not null, IsAlive: true }, "The character isn't in the game.").ConfigureAwait(false);
        return result!;
    }

    private static async Task WaitUntilAsync(Func<Task<bool>> condition, string message)
    {
        var end = DateTime.UtcNow + TimeSpan.FromSeconds(20);
        while (!await condition().ConfigureAwait(false))
        {
            Assert.That(DateTime.UtcNow, Is.LessThan(end), message);
            await Task.Delay(50).ConfigureAwait(false);
        }
    }

    /// <summary>Goes to the nearest of the weakest monsters and hits it until it's dead.</summary>
    private static async Task FightAsync(TestClient client, Player player)
    {
        var start = player.Position;
        var experience = player.SelectedCharacter!.Experience;
        var end = DateTime.UtcNow + TimeSpan.FromMinutes(5);
        Monster? target = null;
        while (player.SelectedCharacter!.Experience == experience)
        {
            await client.PingAsync().ConfigureAwait(false);
            Assert.That(DateTime.UtcNow, Is.LessThan(end), $"No monster died. The character stands at {player.Position}, alive: {player.IsAlive}. The client got: {client.History}");

            // It stays with one monster. The nearest one changes on the way, so the character could go back and forth.
            target = target is { IsAlive: true } && !player.CurrentMap!.Terrain.IsSafe(target.Position) ? target : FindTarget(player);
            if (!player.IsAlive)
            {
                // The way goes through monsters which can be stronger. Who dies comes back at a safe place.
                await WaitUntilAsync(() => Task.FromResult(player.IsAlive), "The character didn't come back to life.").ConfigureAwait(false);
                await client.Connection.SendClientReadyAfterMapChangeAsync().ConfigureAwait(false);
                target = null;
            }
            else if (target is null)
            {
                await Task.Delay(200).ConfigureAwait(false);
            }
            else if (GetDistance(target.Position, player.Position) <= 1)
            {
                await client.SendAsync([0xC1, 0x07, client.HitCode, (byte)(target.Id >> 8), (byte)target.Id, 120, player.Position.GetDirectionTo(target.Position).ToPacketByte()]).ConfigureAwait(false);
                await Task.Delay(300).ConfigureAwait(false);
            }
            else
            {
                await WalkAsync(client, player, target.Position).ConfigureAwait(false);
            }
        }

        Assert.That(player.Position, Is.Not.EqualTo(start));
    }

    private static Monster? FindTarget(Player player) => player.CurrentMap!.GetObjects().OfType<Monster>()
        .Where(x => x.IsAlive && x.Definition.ObjectKind == NpcObjectKind.Monster && x.Attributes[Stats.Level] <= WeakLevel && !player.CurrentMap.Terrain.IsSafe(x.Position))
        .MinBy(x => GetDistance(x.Position, player.Position));

    private static async Task WalkAsync(TestClient client, Player player, Point target)
    {
        var finder = new PathFinder(new FullGridNetwork(true)) { SearchLimit = 100_000 };
        var from = player.Position;
        var costs = new byte[GameMapTerrain.SideLength, GameMapTerrain.SideLength];
        for (var x = 0; x < GameMapTerrain.SideLength; x++)
        {
            for (var y = 0; y < GameMapTerrain.SideLength; y++)
            {
                costs[x, y] = player.CurrentMap!.Terrain.WalkMap[x, y] ? (byte)1 : (byte)0;
            }
        }

        var path = finder.FindPath(from, target, costs, true);
        Assert.That(path, Is.Not.Null.And.Not.Empty, $"There is no way from {from} to {target}.");
        var steps = path!.Take(StepsAtOnce).SkipLast(path!.Count <= StepsAtOnce ? 1 : 0).ToList();
        var directions = steps.Select((x, i) => (i == 0 ? from : steps[i - 1].Point).GetDirectionTo(x.Point).ToPacketByte()).ToList();
        var packet = new byte[6 + ((directions.Count + 1) / 2)];
        packet[0] = 0xC1;
        packet[1] = (byte)packet.Length;
        packet[2] = client.WalkCode;
        packet[3] = from.X;
        packet[4] = from.Y;
        packet[5] = (byte)((directions[^1] << 4) | directions.Count);
        for (var i = 0; i < directions.Count; i++)
        {
            packet[6 + (i / 2)] |= (byte)(i % 2 == 0 ? directions[i] << 4 : directions[i]);
        }

        await client.SendAsync(packet).ConfigureAwait(false);
        await WaitUntilAsync(() => Task.FromResult(player.Position == steps[^1].Point || !player.IsAlive), $"The walk from {from} to {steps[^1].Point} ended at {player.Position}.").ConfigureAwait(false);
    }

    private static int GetDistance(Point one, Point two) => Math.Max(Math.Abs(one.X - two.X), Math.Abs(one.Y - two.Y));

    private static async Task LeaveAsync(TestClient client, RunningRealm realm)
    {
        await client.Connection.SendLogOutAsync(LogOutType.CloseGame).ConfigureAwait(false);

        // The answer isn't checked: the connection ends directly after it, so it can get lost on its way.
        await WaitUntilAsync(() => Task.FromResult(!client.Connection.Connected), "The connection didn't end.").ConfigureAwait(false);
        await WaitUntilAsync(async () => await FindPlayerAsync(realm).ConfigureAwait(false) is null, "The character is still in the game.").ConfigureAwait(false);
    }

    private static async Task CheckReturnAsync(RunningRealm realm, int port, string version, long experience)
    {
        await using var client = await ConnectAsync(realm, port, version).ConfigureAwait(false);
        Assert.That(await client.LogInAsync(AccountName).ConfigureAwait(false), Is.EqualTo(1), "The next login");
        Assert.That(HasCharacter(await client.GetCharactersAsync().ConfigureAwait(false)), Is.True);
        await client.EnterAsync(CharacterName).ConfigureAwait(false);
        var player = await GetPlayerAsync(realm).ConfigureAwait(false);
        Assert.That(player.SelectedCharacter!.Experience, Is.EqualTo(experience).And.GreaterThan(0));
        await LeaveAsync(client, realm).ConfigureAwait(false);
    }
}
