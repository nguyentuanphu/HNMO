// <copyright file="ClientJourneyTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup.Tests;

using System.Text;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.NPC;
using HNMO.GameServer;
using HNMO.Network.Packets;
using HNMO.Network.Packets.ClientToServer;
using static HNMO.Startup.Tests.JourneySteps;

/// <summary>The whole way of a player in the real game: from an empty database to a character which is still there after the next start.</summary>
[TestFixture]
[NonParallelizable]
internal sealed class ClientJourneyTests
{
    private const string AccountName = "test0";
    private const string CharacterName = "Wanderer";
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
        var offset = RunningRealm.FindPortOffset();
        var extensions = GetRealContent(offset);
        await using var database = await TestRealmDatabase.CreateAsync(season).ConfigureAwait(false);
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
                var player = await GetPlayerAsync(realm, CharacterName).ConfigureAwait(false);
                await FightAsync(client, player).ConfigureAwait(false);
                experience = player.SelectedCharacter!.Experience;
                await LeaveAsync(client, realm, CharacterName).ConfigureAwait(false);
            }

            await CheckReturnAsync(realm, port, version, experience).ConfigureAwait(false);
            Assert.That(await realm.EndAsync().ConfigureAwait(false), Is.Zero);
        }

        await using (var realm = await RunningRealm.StartAsync(season, extensions, offset, database.ConnectionSettings, args: "-autostart").ConfigureAwait(false))
        {
            await CheckReturnAsync(realm, port, version, experience).ConfigureAwait(false);
            Assert.That(await realm.EndAsync().ConfigureAwait(false), Is.Zero);
        }

        CheckProblems(extensions);
    }

    private static bool HasCharacter(byte[] list) => Encoding.ASCII.GetString(list).Contains(CharacterName, StringComparison.Ordinal);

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
            target = target is { IsAlive: true } && !(player.CurrentMap?.Terrain.IsSafe(target.Position) ?? true) ? target : FindTarget(player);
            if (!player.IsAlive)
            {
                // The way goes through monsters which can be stronger. Who dies comes back at a safe place.
                await WaitUntilAsync(() => Task.FromResult(player.IsAlive), "The character didn't come back to life.").ConfigureAwait(false);
                await client.Connection.SendClientReadyAfterMapChangeAsync().ConfigureAwait(false);
                await WaitUntilAsync(() => Task.FromResult(player.CurrentMap is not null), "The character isn't in a map.").ConfigureAwait(false);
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

    private static Monster? FindTarget(Player player) => player.CurrentMap?.GetObjects().OfType<Monster>()
        .Where(x => x.IsAlive && x.Definition.ObjectKind == NpcObjectKind.Monster && x.Attributes[Stats.Level] <= WeakLevel && !player.CurrentMap.Terrain.IsSafe(x.Position))
        .MinBy(x => GetDistance(x.Position, player.Position));

    private static async Task CheckReturnAsync(RunningRealm realm, int port, string version, long experience)
    {
        await using var client = await ConnectAsync(realm, port, version).ConfigureAwait(false);
        Assert.That(await client.LogInAsync(AccountName).ConfigureAwait(false), Is.EqualTo(1), "The next login");
        Assert.That(HasCharacter(await client.GetCharactersAsync().ConfigureAwait(false)), Is.True);
        await client.EnterAsync(CharacterName).ConfigureAwait(false);
        var player = await GetPlayerAsync(realm, CharacterName).ConfigureAwait(false);
        Assert.That(player.SelectedCharacter!.Experience, Is.EqualTo(experience).And.GreaterThan(0));
        await LeaveAsync(client, realm, CharacterName).ConfigureAwait(false);
    }
}
