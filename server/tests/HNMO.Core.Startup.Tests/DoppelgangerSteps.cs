// <copyright file="DoppelgangerSteps.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup.Tests;

using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlugIns;
using HNMO.Network.Packets.ClientToServer;
using static HNMO.Startup.Tests.EventSteps;
using static HNMO.Startup.Tests.JourneySteps;
using MiniGameType = HNMO.DataModel.Configuration.MiniGameType;
using ToClient = HNMO.Network.Packets.ServerToClient;

/// <summary>What a client does in the doppelganger event.</summary>
internal static class DoppelgangerSteps
{
    private const short EntranceNpc = 540;
    private const short BossNumber = 530;
    private const short IceWalkerNumber = 531;
    private const short InterimChestNumber = 541;
    private const short FinalChestNumber = 542;
    private const byte TicketGroup = 14;
    private const short TicketNumber = 111;
    private const byte FirstBagSlot = 12;
    private const byte PlayingState = 2;

    /// <summary>Kills the boss and the ice walker, opens a chest, holds out until the end, and opens the last chest.</summary>
    /// <param name="client">The client.</param>
    /// <param name="player">Its player.</param>
    /// <returns>The task.</returns>
    public static async Task HoldOutAsync(TestClient client, Player player)
    {
        var settings = Shorten(player, TimeSpan.FromMinutes(2));
        settings.MaximumGoalCount = byte.MaxValue;
        settings.LarvaChance = 0;
        settings.IceWalkerSpawnTime = TimeSpan.FromSeconds(10);
        settings.AdditionalSpawns[0].SpawnTime = TimeSpan.FromSeconds(1);
        var game = await EnterAsync(client, player).ConfigureAwait(false);

        await KillAsync(BossNumber).ConfigureAwait(false);
        await OpenChestAsync(InterimChestNumber).ConfigureAwait(false);
        await WaitForPhaseAsync(client, () => Find(IceWalkerNumber) is not null, "There is no ice walker.").ConfigureAwait(false);
        await KillAsync(IceWalkerNumber).ConfigureAwait(false);
        await WaitForPhaseAsync(client, () => !game.IsEventRunning, "The event doesn't end.").ConfigureAwait(false);
        await CheckResultAsync(client, ToClient.DoppelgangerResult.ResultType.Success).ConfigureAwait(false);
        await OpenChestAsync(FinalChestNumber).ConfigureAwait(false);
        await ComeBackAsync(client, player, game.Map.Definition).ConfigureAwait(false);

        NonPlayerCharacter? Find(short number) => game.Map.GetObjects().OfType<NonPlayerCharacter>().FirstOrDefault(x => x.Definition.Number == number && x is not IAttackable { IsAlive: false });

        async Task KillAsync(short number)
        {
            await WaitUntilAsync(client, () => Find(number) is not null, $"There is no monster {number}.").ConfigureAwait(false);
            var monster = (IAttackable)Find(number)!;
            await WaitForPhaseAsync(client, () => !monster.IsAlive, $"The monster {number} doesn't die.", async () =>
            {
                Assert.That(player.IsAlive, Is.True, "The character died in the event.");
                await ChaseAsync(client, player, monster).ConfigureAwait(false);
            }).ConfigureAwait(false);
        }

        async Task OpenChestAsync(short number)
        {
            await WaitUntilAsync(client, () => Find(number) is not null, $"There is no chest {number}.").ConfigureAwait(false);
            var chest = Find(number)!;
            await GoToAsync(client, player, chest.Position).ConfigureAwait(false);
            var before = GetDrops().ToHashSet();
            await client.Connection.SendTalkToNpcRequestAsync(chest.Id).ConfigureAwait(false);
            await WaitUntilAsync(client, () => GetDrops().Any(x => !before.Contains(x)), $"The chest {number} is empty.").ConfigureAwait(false);
            await WaitUntilAsync(client, () => Find(number) is null, $"The opened chest {number} doesn't go.").ConfigureAwait(false);
        }

        IEnumerable<DroppedItem> GetDrops() => game.Map.GetObjects().OfType<DroppedItem>();
    }

    /// <summary>Does nothing, until too many monsters have reached the magic circle.</summary>
    /// <param name="client">The client.</param>
    /// <param name="player">Its player.</param>
    /// <returns>The task.</returns>
    public static async Task LoseAsync(TestClient client, Player player)
    {
        var settings = Shorten(player, TimeSpan.FromMinutes(10));
        settings.MaximumGoalCount = 1;
        var game = await EnterAsync(client, player).ConfigureAwait(false);
        await WaitForPhaseAsync(client, () => !game.IsEventRunning, "No monster reaches the magic circle.").ConfigureAwait(false);
        await CheckResultAsync(client, ToClient.DoppelgangerResult.ResultType.MonstersReachedMagicCircle).ConfigureAwait(false);
        Assert.That(game.GoalCount, Is.EqualTo(1));
        await ComeBackAsync(client, player, game.Map.Definition).ConfigureAwait(false);
    }

    private static DoppelgangerEventDefinition Shorten(Player player, TimeSpan duration)
    {
        foreach (var definition in player.GameContext.Configuration.MiniGameDefinitions.Where(x => x.Type == MiniGameType.Doppelganger))
        {
            (definition.EnterDuration, definition.GameDuration, definition.ExitDuration) = (TimeSpan.FromSeconds(5), duration, TimeSpan.FromSeconds(20));
        }

        return ((GameContext)player.GameContext).FeaturePlugIns.GetPlugIn<DoppelgangerFeaturePlugIn>()!.Configuration!;
    }

    private static async Task<DoppelgangerGame> EnterAsync(TestClient client, Player player)
    {
        await EmptyBagAsync(player).ConfigureAwait(false);
        var kind = player.GameContext.Configuration.Items.Single(x => x is { Group: TicketGroup, Number: TicketNumber });
        var ticket = player.PersistenceContext.CreateNew<Item>();
        (ticket.Definition, ticket.Durability) = (kind, 1);
        Assert.That(await player.Inventory!.AddItemAsync(ticket).ConfigureAwait(false), Is.True);
        var stored = player.Inventory.Items.Single(x => x.Definition == kind);

        var npc = player.CurrentMap!.GetObjects().OfType<NonPlayerCharacter>().Single(x => x.Definition.Number == EntranceNpc);
        await GoToAsync(client, player, npc.Position).ConfigureAwait(false);
        await client.Connection.SendTalkToNpcRequestAsync(npc.Id).ConfigureAwait(false);
        await WaitUntilAsync(client, () => player.OpenedNpc == npc, "The dialog isn't open.").ConfigureAwait(false);
        await client.Connection.SendDoppelgangerEnterRequestAsync((byte)(stored.ItemSlot - FirstBagSlot)).ConfigureAwait(false);
        Assert.That((await client.WaitForAsync("BF0E").ConfigureAwait(false))[4], Is.Zero, "The result of entering");
        var game = (DoppelgangerGame)player.CurrentMiniGame!;
        await ArriveAsync(client, player, game.Map.Definition.Number).ConfigureAwait(false);
        Assert.That(player.Inventory.Items.Any(x => x.Definition == kind), Is.False, "The ticket is still there.");
        await WaitForPhaseAsync(client, () => game.IsEventRunning, "The event doesn't begin.").ConfigureAwait(false);
        ToClient.DoppelgangerStateUpdate state = (await client.WaitForAsync("BF10").ConfigureAwait(false)).AsMemory();
        Assert.That((byte)state.State, Is.EqualTo(PlayingState));
        return game;
    }

    private static async Task CheckResultAsync(TestClient client, ToClient.DoppelgangerResult.ResultType expected)
    {
        ToClient.DoppelgangerResult result = (await client.WaitForAsync("BF13").ConfigureAwait(false)).AsMemory();
        Assert.That(result.Result, Is.EqualTo(expected));
    }
}
