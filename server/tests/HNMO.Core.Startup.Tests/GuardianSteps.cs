// <copyright file="GuardianSteps.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup.Tests;

using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlugIns;
using HNMO.Network.Packets.ClientToServer;
using HNMO.Pathfinding;
using static HNMO.Startup.Tests.EventSteps;
using static HNMO.Startup.Tests.JourneySteps;
using MiniGameType = HNMO.DataModel.Configuration.MiniGameType;
using ToClient = HNMO.Network.Packets.ServerToClient;

/// <summary>What a client does in the fortress of the imperial guardian.</summary>
internal static class GuardianSteps
{
    private const short EntranceNpc = 522;
    private const byte TicketGroup = 14;
    private const short TicketNumber = 102;
    private const short FragmentNumber = 103;
    private const byte Monday = 1;
    private const int MondayZones = 3;

    private static readonly TimeSpan LongestFight = TimeSpan.FromMinutes(20);

    /// <summary>Two characters become a party.</summary>
    /// <param name="client">The client of the leader.</param>
    /// <param name="player">The leader.</param>
    /// <param name="otherClient">The client of the other one.</param>
    /// <param name="other">The other one.</param>
    /// <returns>The task.</returns>
    public static async Task MakePartyAsync(TestClient client, Player player, TestClient otherClient, Player other)
    {
        await WalkNearAsync(client, player, other).ConfigureAwait(false);
        await client.Connection.SendPartyInviteRequestAsync(other.Id).ConfigureAwait(false);
        await otherClient.WaitForAsync("40").ConfigureAwait(false);
        await otherClient.Connection.SendPartyInviteResponseAsync(true, player.Id).ConfigureAwait(false);
        await WaitUntilAsync(client, () => player.Party is not null && player.Party == other.Party, "There is no party.").ConfigureAwait(false);
    }

    /// <summary>Goes in on a Monday, kills everything in all zones, and wins.</summary>
    /// <param name="client">The client.</param>
    /// <param name="player">Its player.</param>
    /// <param name="act">What happens meanwhile.</param>
    /// <returns>The task.</returns>
    public static async Task WinAsync(TestClient client, Player player, Func<Task> act)
    {
        var settings = ((GameContext)player.GameContext).FeaturePlugIns.GetPlugIn<ImperialGuardianFeaturePlugIn>()!.Configuration!;
        (settings.FixedDay, settings.StandbyDuration) = (Monday, TimeSpan.FromSeconds(3));
        var definition = player.GameContext.Configuration.MiniGameDefinitions.Single(x => x is { Type: MiniGameType.ImperialGuardian, GameLevel: Monday });
        (definition.EnterDuration, definition.ExitDuration) = (TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(20));
        var game = await EnterAsync(client, player).ConfigureAwait(false);
        Assert.That(game.ZoneCount, Is.EqualTo(MondayZones));
        await WaitForPhaseAsync(client, () => game.IsEventRunning, "The event doesn't begin.", act).ConfigureAwait(false);

        var end = DateTime.UtcNow + LongestFight;
        var state = string.Empty;
        while (game.IsEventRunning)
        {
            state = $"Zone {game.Zone}, {player.Position}, left: {string.Join(' ', GetTargets().Select(x => $"{x.Definition.Number}@{x.Position}"))}";
            Assert.That(DateTime.UtcNow, Is.LessThan(end), () => $"The fight takes too long. {state}");
            Assert.That(player.IsAlive, Is.True, "The character died in the event.");
            await act().ConfigureAwait(false);
            var isBusy = false;
            foreach (var target in GetTargets())
            {
                if (await ChaseAsync(client, player, target).ConfigureAwait(false))
                {
                    isBusy = true;
                    break;
                }
            }

            // The next zone is behind a gate of the map.
            if (!isBusy && !await GoThroughGateAsync(client, player).ConfigureAwait(false))
            {
                await Task.Delay(200).ConfigureAwait(false);
            }
        }

        for (var i = 1; i < MondayZones; i++)
        {
            Assert.That((await GetResultAsync().ConfigureAwait(false)).Result, Is.EqualTo(ToClient.ImperialGuardianResult.ResultType.ZoneCleared), state);
        }

        var result = await GetResultAsync().ConfigureAwait(false);
        Assert.That(result.Result, Is.EqualTo(ToClient.ImperialGuardianResult.ResultType.Success), state);
        Assert.That(result.Experience, Is.EqualTo((uint)ImperialGuardianGame.GetExperience(settings, (int)player.Attributes![GameLogic.Attributes.Stats.Level], Monday)));
        Assert.That(game.Map.GetObjects().OfType<DroppedItem>().Any(x => x.Item.Definition is { Group: TicketGroup, Number: FragmentNumber }), Is.True, "There is no fragment.");
        await ComeBackAsync(client, player, game.Map.Definition).ConfigureAwait(false);

        // The gates come last, those which only fall after a victory at the very end. The next zone can begin while one of them still stands. The statues don't matter.
        List<AttackableNpcBase> GetTargets()
            => game.Map.GetObjects().OfType<AttackableNpcBase>().Where(x => x.IsAlive && (IsGate(x) || !IsLate(x)))
                .OrderBy(x => !IsGate(x) ? 0 : IsLate(x) ? 2 : 1).ThenBy(x => GetDistance(x.Position, player.Position)).ToList();

        bool IsLate(AttackableNpcBase npc) => settings.LateAttackableGateNumbers.Contains(npc.Definition.Number);

        bool IsGate(AttackableNpcBase npc) => settings.BlockingGateNumbers.Contains(npc.Definition.Number);

        async Task<ToClient.ImperialGuardianResult> GetResultAsync() => (await client.WaitForAsync("F706").ConfigureAwait(false)).AsMemory();
    }

    private static async Task<bool> GoThroughGateAsync(TestClient client, Player player)
    {
        foreach (var gate in player.CurrentMap!.Definition.EnterGates)
        {
            var place = new Point((byte)((gate.X1 + gate.X2) / 2), (byte)((gate.Y1 + gate.Y2) / 2));
            if (GetDistance(place, player.Position) <= 1)
            {
                var before = player.Position;
                await client.Connection.SendEnterGateRequestAsync((ushort)gate.Number, 0, 0).ConfigureAwait(false);
                await WaitUntilAsync(client, () => GetDistance(before, player.Position) > 3, "The gate doesn't work.").ConfigureAwait(false);
                await client.Connection.SendClientReadyAfterMapChangeAsync().ConfigureAwait(false);
                await WaitUntilAsync(client, () => player.CurrentMap is not null, "The character isn't back in the map.").ConfigureAwait(false);
                return true;
            }

            if (await ApproachAsync(client, player, place).ConfigureAwait(false))
            {
                return true;
            }
        }

        return false;
    }

    private static async Task<ImperialGuardianGame> EnterAsync(TestClient client, Player player)
    {
        await EmptyBagAsync(player).ConfigureAwait(false);
        var kind = player.GameContext.Configuration.Items.Single(x => x is { Group: TicketGroup, Number: TicketNumber });
        var ticket = player.PersistenceContext.CreateNew<Item>();
        (ticket.Definition, ticket.Durability) = (kind, 1);
        Assert.That(await player.Inventory!.AddItemAsync(ticket).ConfigureAwait(false), Is.True);
        var npc = player.CurrentMap!.GetObjects().OfType<NonPlayerCharacter>().Single(x => x.Definition.Number == EntranceNpc);
        await GoToAsync(client, player, npc.Position).ConfigureAwait(false);
        await client.Connection.SendTalkToNpcRequestAsync(npc.Id).ConfigureAwait(false);
        await WaitUntilAsync(client, () => player.OpenedNpc == npc, "The dialog isn't open.").ConfigureAwait(false);
        await client.Connection.SendEnterEmpireGuardianEventAsync().ConfigureAwait(false);
        await WaitUntilAsync(client, () => player.CurrentMiniGame is ImperialGuardianGame, "The character can't enter.").ConfigureAwait(false);
        var game = (ImperialGuardianGame)player.CurrentMiniGame!;
        await ArriveAsync(client, player, game.Map.Definition.Number).ConfigureAwait(false);
        ToClient.ImperialGuardianEnterResult result = (await client.WaitForAsync("F702").ConfigureAwait(false)).AsMemory();
        Assert.That((result.Day, result.Zone), Is.EqualTo((Monday, (byte)1)), "The client counts the zones from 1.");
        Assert.That(player.Inventory.Items.Any(x => x.Definition == kind), Is.False, "The ticket is still there.");
        return game;
    }
}
