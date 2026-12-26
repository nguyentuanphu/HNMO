// <copyright file="JourneySteps.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup.Tests;

using System.Text;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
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

/// <summary>What the tests with a real client have in common.</summary>
internal static class JourneySteps
{
    private const int StepsAtOnce = 12;

    /// <summary>Connects a client of a version, which has the encryption of this version.</summary>
    /// <param name="realm">The realm.</param>
    /// <param name="port">The port at the first realm.</param>
    /// <param name="version">The version as the server tells it.</param>
    /// <returns>The client.</returns>
    public static Task<TestClient> ConnectAsync(RunningRealm realm, int port, string version)
    {
        return TestClient.ConnectAsync(port + realm.PortOffset, GetEncryption(realm, version), version);
    }

    /// <summary>Gets the encryption of a version.</summary>
    /// <param name="realm">The realm.</param>
    /// <param name="version">The version as the server tells it.</param>
    /// <returns>The encryption.</returns>
    public static INetworkEncryptionFactoryPlugIn GetEncryption(RunningRealm realm, string version)
    {
        var plugIns = realm.Services.GetRequiredService<PlugInManager>();
        var key = version switch
        {
            "20404" => new ClientVersion(106, 3, ClientLanguage.English),
            "10404" => new ClientVersion(6, 3, ClientLanguage.English),
            _ => new ClientVersion(0, 97, ClientLanguage.English),
        };
        return plugIns.GetStrategy<ClientVersion, INetworkEncryptionFactoryPlugIn>(key) ?? plugIns.GetStrategy<ClientVersion, INetworkEncryptionFactoryPlugIn>(default)!;
    }

    /// <summary>Looks for a character in all game servers.</summary>
    /// <param name="realm">The realm.</param>
    /// <param name="name">The name of the character.</param>
    /// <returns>Its player, or <c>null</c>.</returns>
    public static async Task<Player?> FindPlayerAsync(RunningRealm realm, string name)
    {
        foreach (var server in realm.Services.GetRequiredService<IServerProvider>().Servers.OfType<GameServer>())
        {
            if ((await server.Context.GetPlayersAsync().ConfigureAwait(false)).FirstOrDefault(x => x.Name == name) is { } player)
            {
                return player;
            }
        }

        return null;
    }

    /// <summary>Waits until a character is in the game.</summary>
    /// <param name="realm">The realm.</param>
    /// <param name="name">The name of the character.</param>
    /// <returns>Its player.</returns>
    public static async Task<Player> GetPlayerAsync(RunningRealm realm, string name)
    {
        Player? result = null;
        await WaitUntilAsync(async () => (result = await FindPlayerAsync(realm, name).ConfigureAwait(false)) is { CurrentMap: not null, IsAlive: true }, "The character isn't in the game.").ConfigureAwait(false);
        return result!;
    }

    /// <summary>Closes the game and waits until the character is gone from the server.</summary>
    /// <param name="client">The client.</param>
    /// <param name="realm">The realm.</param>
    /// <param name="name">The name of the character.</param>
    /// <returns>The task.</returns>
    public static async Task LeaveAsync(TestClient client, RunningRealm realm, string name)
    {
        await client.Connection.SendLogOutAsync(LogOutType.CloseGame).ConfigureAwait(false);
        Assert.That((await client.WaitForAsync("F102").ConfigureAwait(false))[4], Is.EqualTo((byte)LogOutType.CloseGame), "The last answer");
        await WaitUntilAsync(() => Task.FromResult(!client.Connection.Connected), "The connection didn't end.").ConfigureAwait(false);
        await WaitUntilAsync(async () => await FindPlayerAsync(realm, name).ConfigureAwait(false) is null, "The character is still in the game.").ConfigureAwait(false);
    }

    /// <summary>Waits for something, but not forever.</summary>
    /// <param name="condition">What should become true.</param>
    /// <param name="message">What is wrong if it doesn't.</param>
    /// <returns>The task.</returns>
    public static async Task WaitUntilAsync(Func<Task<bool>> condition, string message) => await WaitUntilAsync(condition, () => message).ConfigureAwait(false);

    /// <summary>Waits for something which a client asked for, but not forever.</summary>
    /// <param name="client">The client. Its messages tell why something was refused.</param>
    /// <param name="condition">What should become true.</param>
    /// <param name="message">What is wrong if it doesn't.</param>
    /// <returns>The task.</returns>
    public static Task WaitUntilAsync(TestClient client, Func<bool> condition, string message)
        => WaitUntilAsync(() => Task.FromResult(condition()), () => $"{message} The messages: {client.Messages}. The packets: {client.History}");

    /// <summary>Finds the way of a player to a place.</summary>
    /// <param name="player">The player.</param>
    /// <param name="target">The place.</param>
    /// <returns>The steps, or <c>null</c>.</returns>
    public static IList<PathResultNode>? FindWay(Player player, Point target)
    {
        var finder = new PathFinder(new FullGridNetwork(true)) { SearchLimit = 100_000 };
        var costs = new byte[GameMapTerrain.SideLength, GameMapTerrain.SideLength];
        for (var x = 0; x < GameMapTerrain.SideLength; x++)
        {
            for (var y = 0; y < GameMapTerrain.SideLength; y++)
            {
                costs[x, y] = player.CurrentMap!.Terrain.WalkMap[x, y] ? (byte)1 : (byte)0;
            }
        }

        return finder.FindPath(player.Position, target, costs, true);
    }

    /// <summary>Walks a part of the way to a place, as far as one packet can tell it.</summary>
    /// <param name="client">The client.</param>
    /// <param name="player">The player at the server.</param>
    /// <param name="target">The place.</param>
    /// <param name="isExact">A value indicating whether it ends at the place. Otherwise it ends beside it.</param>
    /// <param name="isAttempt">A value indicating whether it's fine when the player stays where it is, because monsters stun it or push it back again and again.</param>
    /// <returns>The task.</returns>
    public static async Task WalkAsync(TestClient client, Player player, Point target, bool isExact = false, bool isAttempt = false)
    {
        var from = player.Position;
        var path = FindWay(player, target);
        Assert.That(path, Is.Not.Null.And.Not.Empty, $"There is no way from {from} to {target}.");
        var steps = path!.Take(StepsAtOnce).SkipLast(!isExact && path!.Count <= StepsAtOnce ? 1 : 0).ToList();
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

        // Who is frozen can't walk. Players click again then.
        var next = DateTime.MinValue;
        var (last, lastMove) = (from, DateTime.UtcNow);
        await WaitUntilAsync(async () => await WalkAgainAsync().ConfigureAwait(false) || player.Position == steps[^1].Point || !player.IsAlive || HasLeftTheWay() || IsHeld(), () => $"The walk from {from} to {steps[^1].Point} ended at {player.Position}.").ConfigureAwait(false);

        async Task<bool> WalkAgainAsync()
        {
            if (player.Position == from && player.IsAlive && DateTime.UtcNow >= next)
            {
                next = DateTime.UtcNow + TimeSpan.FromSeconds(3);
                await client.SendAsync(packet).ConfigureAwait(false);
            }

            return false;
        }

        // Who is stunned on the way stays there. The next walk begins from there.
        bool IsHeld()
        {
            if (player.Position is var position && position != last)
            {
                (last, lastMove) = (position, DateTime.UtcNow);
            }

            return (isAttempt || position != from) && DateTime.UtcNow - lastMove > TimeSpan.FromSeconds(3);
        }

        // An event can take the character somewhere else.
        bool HasLeftTheWay() => player.Position is var position && position != from && !steps.Exists(x => x.Point == position);
    }

    /// <summary>Logs in and enters the game with a character which exists.</summary>
    /// <param name="realm">The realm.</param>
    /// <param name="client">The client.</param>
    /// <param name="account">The name of the account.</param>
    /// <param name="character">The name of the character.</param>
    /// <returns>Its player.</returns>
    public static async Task<Player> EnterAsync(RunningRealm realm, TestClient client, string account, string character)
    {
        Assert.That(await client.LogInAsync(account).ConfigureAwait(false), Is.EqualTo(1), "The login");
        Assert.That(Encoding.ASCII.GetString(await client.GetCharactersAsync().ConfigureAwait(false)), Does.Contain(character));
        await client.EnterAsync(character).ConfigureAwait(false);
        return await GetPlayerAsync(realm, character).ConfigureAwait(false);
    }

    /// <summary>Asks to move an item, in the way of the version.</summary>
    /// <param name="client">The client.</param>
    /// <param name="from">Where it is.</param>
    /// <param name="fromSlot">Its slot.</param>
    /// <param name="to">Where it should go.</param>
    /// <param name="toSlot">The slot there.</param>
    /// <returns>The task.</returns>
    public static async Task MoveItemAsync(TestClient client, ItemStorageKind from, byte fromSlot, ItemStorageKind to, byte toSlot)
    {
        if (client.IsExtended)
        {
            await client.Connection.SendItemMoveRequestExtendedAsync(from, fromSlot, to, toSlot).ConfigureAwait(false);
            return;
        }

        // The data of the item is as long as this version writes it. The server doesn't look at it.
        var length = client.ItemLength;
        await client.SendAsync([0xC3, (byte)(7 + length), 0x24, (byte)from, fromSlot, .. new byte[length], (byte)to, toSlot]).ConfigureAwait(false);
    }

    /// <summary>Walks until a target is near enough to talk with it.</summary>
    /// <param name="client">The client.</param>
    /// <param name="player">The player at the server.</param>
    /// <param name="target">The target.</param>
    /// <returns>The task.</returns>
    public static async Task WalkNearAsync(TestClient client, Player player, ILocateable target)
    {
        while (GetDistance(player.Position, target.Position) > 3)
        {
            await client.PingAsync().ConfigureAwait(false);
            await WalkAsync(client, player, target.Position).ConfigureAwait(false);
        }
    }

    /// <summary>Makes the real rows of a realm available, as they stand in the folder of the variable HNMO_GAME_DATA.</summary>
    /// <param name="offset">The offset of the ports.</param>
    /// <returns>The extensions of the host; the test is ignored if there is no such folder.</returns>
    public static TestExtensions GetRealContent(int offset)
    {
        if (Environment.GetEnvironmentVariable("HNMO_GAME_DATA") is not { Length: > 0 } folder)
        {
            throw new IgnoreException("HNMO_GAME_DATA isn't set.");
        }

        return new(x => new TableGameContent(name => Path.Combine(folder, x, name) is var path && File.Exists(path) ? File.ReadAllBytes(path) : null, _ => TestContent.Serial)) { DatabasePortOffset = offset };
    }

    /// <summary>Checks that the log has only the three warnings which every start with these rows has. One is about the values of five monsters, whose attributes are missing in them.</summary>
    /// <param name="extensions">The extensions.</param>
    public static void CheckProblems(TestExtensions extensions) => Assert.That(
        extensions.Problems.Where(x => !x.Contains("stored plug-ins aren't in this program", StringComparison.Ordinal) && !x.Contains("HNMO_PORT_OFFSET is ignored", StringComparison.Ordinal)
            && !x.StartsWith("35 stored rows of \"MonsterAttribute\" have no valid \"AttributeDefinition\"", StringComparison.Ordinal)).Distinct(),
        Is.Empty);

    /// <summary>Gets the number of steps between two places when nothing is in the way.</summary>
    /// <param name="one">The first place.</param>
    /// <param name="two">The second place.</param>
    /// <returns>The distance.</returns>
    public static int GetDistance(Point one, Point two) => Math.Max(Math.Abs(one.X - two.X), Math.Abs(one.Y - two.Y));

    private static async Task WaitUntilAsync(Func<Task<bool>> condition, Func<string> getMessage)
    {
        var end = DateTime.UtcNow + TimeSpan.FromSeconds(20);
        while (!await condition().ConfigureAwait(false))
        {
            Assert.That(DateTime.UtcNow, Is.LessThan(end), getMessage);
            await Task.Delay(50).ConfigureAwait(false);
        }
    }
}
