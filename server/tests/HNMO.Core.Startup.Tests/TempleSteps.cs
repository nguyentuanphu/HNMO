// <copyright file="TempleSteps.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup.Tests;

using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.NPC;
using HNMO.Network.Packets.ClientToServer;
using static HNMO.Startup.Tests.EventSteps;
using static HNMO.Startup.Tests.JourneySteps;
using MiniGameType = HNMO.DataModel.Configuration.MiniGameType;
using ToClient = HNMO.Network.Packets.ServerToClient;

/// <summary>What two clients do in the first illusion temple.</summary>
internal static class TempleSteps
{
    private const byte FirstBagSlot = 12;
    private const short Protection = 210;
    private const int SkillCosts = 5;
    private const int WantedPoints = 2;
    private const short DeviasMap = 2;

    private static readonly TimeSpan PhaseDuration = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan BattleDuration = TimeSpan.FromMinutes(10);

    /// <summary>One brings two relics to the storage of its team. The other one leaves the game, and so the first one wins.</summary>
    /// <param name="client">The client of the winner.</param>
    /// <param name="player">The winner.</param>
    /// <param name="otherClient">The client of the other one.</param>
    /// <param name="other">The other one.</param>
    /// <param name="leaveAsync">Lets the other one leave the game.</param>
    /// <returns>The task.</returns>
    public static async Task BringRelicsAsync(TestClient client, Player player, TestClient otherClient, Player other, Func<Task> leaveAsync)
    {
        var (definition, running) = await OpenAsync(client, player, MiniGameType.IllusionTemple, PhaseDuration, BattleDuration).ConfigureAwait(false);
        var game = (IllusionTempleGame)running;
        await EnterAsync(client, player).ConfigureAwait(false);
        await EnterAsync(otherClient, other).ConfigureAwait(false);
        await WaitForPhaseAsync(client, () => game.IsBattleRunning, "The battle doesn't begin.", PingAsync).ConfigureAwait(false);
        Assert.That(new[] { game.GetTeam(player), game.GetTeam(other) }, Is.EquivalentTo(new[] { IllusionTempleTeam.AlliedForces, IllusionTempleTeam.IllusionForces }));

        var points = game.GetSkillPoints(player);
        await client.Connection.SendIllusionTempleSkillRequestAsync((ushort)Protection, player.Id, 0).ConfigureAwait(false);
        Assert.That((await client.WaitForAsync("BF02").ConfigureAwait(false))[4], Is.EqualTo(1), "The result of the skill");
        Assert.That(game.GetSkillPoints(player), Is.EqualTo(points - SkillCosts));

        var team = game.GetTeam(player)!.Value;
        for (var i = 1; i <= WantedPoints; i++)
        {
            await WaitForPhaseAsync(client, () => Find(IllusionTempleGame.StatueNumber) is not null, "There is no statue.", PingAsync).ConfigureAwait(false);
            await TalkAsync(IllusionTempleGame.StatueNumber).ConfigureAwait(false);
            await WaitUntilAsync(client, () => player.Inventory!.Items.Any(IsRelic), "The relic isn't in the bag.").ConfigureAwait(false);
            await TalkAsync(team == IllusionTempleTeam.AlliedForces ? IllusionTempleGame.AlliedStorageNumber : IllusionTempleGame.IllusionStorageNumber).ConfigureAwait(false);
            await WaitUntilAsync(client, () => game.GetPoints(team) == i, "The team has no point for the relic.").ConfigureAwait(false);
            Assert.That(player.Inventory!.Items.Where(IsRelic), Is.Empty);
        }

        var experience = player.SelectedCharacter!.Experience;
        await leaveAsync().ConfigureAwait(false);
        ToClient.IllusionTempleResult table = (await client.WaitForAsync("BF04").ConfigureAwait(false)).AsMemory();
        var row = table[0];
        Assert.Multiple(() =>
        {
            Assert.That((team == IllusionTempleTeam.AlliedForces ? table.Team1Points : table.Team2Points, table.PlayerCount, row.Name), Is.EqualTo(((byte)WantedPoints, (byte)1, player.Name)));
            Assert.That(row.AddedExperience, Is.Positive);
            Assert.That(player.SelectedCharacter.Experience, Is.EqualTo(experience + row.AddedExperience));
            Assert.That(game.Winner, Is.EqualTo(player));
        });

        await client.Connection.SendIllusionTempleRewardRequestAsync().ConfigureAwait(false);
        await client.WaitForAsync("1C").ConfigureAwait(false);
        await ArriveAsync(client, player, DeviasMap).ConfigureAwait(false);
        Assert.That(player.CurrentMiniGame, Is.Null);

        NonPlayerCharacter? Find(short number) => game.Map.GetObjects().OfType<NonPlayerCharacter>().FirstOrDefault(x => x.Definition.Number == number);

        Task PingAsync() => otherClient.PingAsync().AsTask();

        async Task TalkAsync(short number)
        {
            var npc = Find(number)!;
            await GoToAsync(client, player, npc.Position, PingAsync).ConfigureAwait(false);
            await client.Connection.SendTalkToNpcRequestAsync(npc.Id).ConfigureAwait(false);
        }

        async Task EnterAsync(TestClient oneClient, Player one)
        {
            await EmptyBagAsync(one).ConfigureAwait(false);
            var ticket = await GiveTicketAsync(one, definition).ConfigureAwait(false);
            var money = one.Money;
            await oneClient.Connection.SendIllusionTempleEnterRequestAsync(definition.GameLevel, (byte)(ticket.ItemSlot + FirstBagSlot)).ConfigureAwait(false);
            Assert.That((await oneClient.WaitForAsync("BF00").ConfigureAwait(false))[4], Is.Zero, "The result of entering");
            await ArriveAsync(oneClient, one, game.Map.Definition.Number).ConfigureAwait(false);
            Assert.That(one.Money, Is.EqualTo(money - definition.EntranceFee));
        }
    }

    private static bool IsRelic(Item item) => item.Definition is { Group: 14, Number: 64 };
}
