// <copyright file="ArenaAnswerTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Text.Json.Nodes;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns.Arena;
using HNMO.GameServer.MessageHandler;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>The answers of the Arena window (F5 53) as the desktop game's window tests read them.</summary>
[TestFixture]
public sealed class ArenaAnswerTest
{
    /// <summary>In the Arena, before any battle: a player waits in both queues and is signed up for the battle royale.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TheArenaBeforeABattleAsync()
    {
        var (_, players) = await PlayersAsync(1).ConfigureAwait(false);
        var player = players[0];
        var configuration = new ArenaConfiguration();
        var duels = new ArenaDuels(null);
        var teams = new ArenaTeams(configuration);
        var royale = new ArenaRoyale(configuration);
        var war = new ArenaGuildWar(configuration, ArenaStore.Open(null));
        duels.Join(player);
        teams.Join(player);
        royale.ForceStart(TimeSpan.FromMinutes(1), DateTime.UtcNow);
        var (message, _) = royale.Join(player);

        var answer = Answer(message, duels.StateOf(player), teams.StateOf(player), royale.StateOf(player), war.StateOf(player));
        Set(answer["royale"]!, ("next", "2026-12-24T11:00:00Z"), ("nextSydney", "22:00"), ("secondsToStart", 65));
        Set(answer["guildWar"]!, ("nextSydney", "Sat 20:00"), ("secondsToStart", 125));
        DesktopAnswerFiles.Check("arena-waiting", answer.ToJsonString());
    }

    /// <summary>A team battle and a battle royale which are being fought.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TheArenaDuringBattlesAsync()
    {
        var (context, players) = await PlayersAsync(6).ConfigureAwait(false);
        var configuration = new ArenaConfiguration { TeamSize = 3, TeamMinSize = 3 };
        var duels = new ArenaDuels(null);
        var teams = new ArenaTeams(configuration);
        players.ForEach(p => teams.Join(p));
        await teams.TickAsync(context, duels, NullLogger.Instance).ConfigureAwait(false);
        Assert.That(teams.SideOf(players[0]), Is.Not.Zero);

        var royale = new ArenaRoyale(configuration);
        royale.ForceStart(TimeSpan.FromMinutes(1), DateTime.UtcNow);
        players.ForEach(p => royale.Join(p));
        royale.ForceStart(TimeSpan.FromSeconds(-1), DateTime.UtcNow);
        await royale.TickAsync(context, new ArenaTeams(), duels, NullLogger.Instance).ConfigureAwait(false);
        Assert.That(royale.IsAlive(players[0]), Is.True);

        var answer = Answer(null, duels.StateOf(players[0]), teams.StateOf(players[0]), royale.StateOf(players[0]), null);
        Set(answer["team"]!, ("side", 1), ("secondsLeft", 125));
        Set(answer["team"]!, ("teamA", Fighters(answer["team"]!["teamA"]!, 0)), ("teamB", Fighters(answer["team"]!["teamB"]!, 3)));
        Set(answer["royale"]!, ("secondsLeft", 300), ("zoneX", 130), ("zoneY", 120), ("zoneRadius", 60), ("finalX", 140), ("finalY", 110));
        Set(answer["royale"]!, ("next", "2026-12-24T11:00:00Z"), ("nextSydney", "22:00"), ("secondsToStart", 65));
        DesktopAnswerFiles.Check("arena-fighting", answer.ToJsonString());
    }

    // Who fights on which side is drawn by lot: the file names them in order.
    private static JsonNode Fighters(JsonNode team, int first)
    {
        var fighters = team.DeepClone().AsArray();
        for (var i = 0; i < fighters.Count; i++)
        {
            Set(fighters[i]!, ("name", $"Fighter{first + i}"));
        }

        return fighters;
    }

    private static JsonNode Answer(string? message, object? ranked, object? team, object? royale, object? guildWar) =>
        JsonNode.Parse(HnmoArenaTravelRequestHandlerPlugIn.WriteState(true, "arena0", string.Empty, message, ranked, team, royale, guildWar, null))!;

    // Fixes a value which differs in every run; the name must be one the server wrote.
    private static void Set(JsonNode node, params (string Name, JsonNode Value)[] values)
    {
        foreach (var (name, value) in values)
        {
            Assert.That(node.AsObject().ContainsKey(name), Is.True, name);
            node[name] = value;
        }
    }

    private static async ValueTask<(IGameContext Context, List<Player> Players)> PlayersAsync(int count)
    {
        var context = GameContextTestHelper.CreateGameContext();
        var players = new List<Player>();
        for (var i = 0; i < count; i++)
        {
            var player = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
            player.Account = new HNMO.Persistence.BasicModel.Account { LoginName = $"arena{i}", VaultPassword = string.Empty };
            player.SelectedCharacter!.Name = $"Fighter{i}";
            await player.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);
            player.IsAlive = true;
            players.Add(player);
        }

        return (context, players);
    }
}
