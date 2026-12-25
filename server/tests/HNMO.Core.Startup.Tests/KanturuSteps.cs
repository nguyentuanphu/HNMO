// <copyright file="KanturuSteps.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup.Tests;

using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.PeriodicTasks;
using HNMO.Network.Packets;
using HNMO.Network.Packets.ClientToServer;
using HNMO.Pathfinding;
using static HNMO.Startup.Tests.EventSteps;
using static HNMO.Startup.Tests.JourneySteps;
using MiniGameType = HNMO.DataModel.Configuration.MiniGameType;
using ToClient = HNMO.Network.Packets.ServerToClient;

/// <summary>What a client does in the refinery tower of Kanturu.</summary>
internal static class KanturuSteps
{
    private const short RelicsMap = 38;
    private const short Gateway = 367;
    private const short Nightmare = 361;

    /// <summary>It's worn like a ring.</summary>
    private const byte PendantSlot = 10;

    private const byte PendantGroup = 13;
    private const short PendantNumber = 38;
    private const int WantedKills = 3;
    private static readonly TimeSpan LongestFight = TimeSpan.FromMinutes(15);

    /// <summary>Goes to the tower, beats both hands of Maya and the Nightmare, sees the open tower, and comes back when it closes.</summary>
    /// <param name="client">The client.</param>
    /// <param name="player">Its player.</param>
    /// <returns>The task.</returns>
    public static async Task WinAsync(TestClient client, Player player)
    {
        await PutOnPendantAsync(client, player).ConfigureAwait(false);
        var warp = player.GameContext.Configuration.WarpList.Single(x => x.Gate?.Map?.Number == RelicsMap);
        await client.Connection.SendWarpCommandRequestAsync(0, (ushort)warp.Index).ConfigureAwait(false);
        await client.WaitForAsync("1C").ConfigureAwait(false);
        await ArriveAsync(client, player, RelicsMap).ConfigureAwait(false);
        var npc = player.CurrentMap!.GetObjects().OfType<NonPlayerCharacter>().Single(x => x.Definition.Number == Gateway);

        // It stands behind a chasm. The players talk to it from the edge.
        var edge = new Point(npc.Position.X, (byte)(npc.Position.Y - 5));
        while (player.Position != edge)
        {
            await client.PingAsync().ConfigureAwait(false);
            await WalkAsync(client, player, edge, true).ConfigureAwait(false);
        }

        var start = (KanturuStartPlugIn)player.GameContext.PlugInManager.GetStrategy<MiniGameType, IPeriodicMiniGameStartPlugIn>(MiniGameType.Kanturu)!;
        Shorten(start);
        await client.Connection.SendTalkToNpcRequestAsync(npc.Id).ConfigureAwait(false);
        ToClient.KanturuStateInfo closed = (await client.WaitForAsync("D100").ConfigureAwait(false)).AsMemory();
        Assert.That(closed.CanEnter, Is.False, "The tower is closed.");
        var (_, opened) = await OpenAsync(client, player, MiniGameType.Kanturu, TimeSpan.FromSeconds(10), TimeSpan.FromMinutes(30)).ConfigureAwait(false);
        await client.Connection.SendKanturuInfoRequestAsync().ConfigureAwait(false);
        ToClient.KanturuStateInfo open = (await client.WaitForAsync("D100").ConfigureAwait(false)).AsMemory();
        Assert.That(open.CanEnter, Is.True, "The tower is open.");
        await client.Connection.SendKanturuEnterRequestAsync().ConfigureAwait(false);
        await WaitUntilAsync(client, () => player.CurrentMiniGame == opened, "The character can't enter.").ConfigureAwait(false);
        var game = (KanturuGame)opened;
        await ArriveAsync(client, player, game.Map.Definition.Number).ConfigureAwait(false);
        await WaitForPhaseAsync(client, () => game.IsEventRunning, "The event doesn't begin.").ConfigureAwait(false);

        var barrier = start.Configuration!.EventDefinition!.BarrierAreas.First();
        Assert.That(game.Map.Terrain.WalkMap[barrier.StartX, barrier.StartY], Is.False, "The barrier is closed.");
        await FightAsync(client, player, game, () => start.Configuration.TowerOpenUntilUtc is not null).ConfigureAwait(false);

        ToClient.KanturuBattleResult result = (await client.WaitForAsync("D104").ConfigureAwait(false)).AsMemory();
        Assert.That(result.Result, Is.EqualTo(ToClient.KanturuBattleResult.BattleResult.Victory));
        await WaitUntilAsync(client, () => game.Map.Terrain.WalkMap[barrier.StartX, barrier.StartY], "The barrier is still closed.").ConfigureAwait(false);
        Assert.That(start.Configuration.TowerOpenUntilUtc, Is.Not.Null, "How long the tower is open is stored.");
        await ComeBackAsync(client, player, game.Map.Definition).ConfigureAwait(false);
        Assert.That(start.Configuration.TowerOpenUntilUtc, Is.Null, "The tower is closed again.");
    }

    /// <summary>The course stays, but every step is short.</summary>
    private static void Shorten(KanturuStartPlugIn start)
    {
        var settings = start.Configuration!;
        settings.TowerOpenDuration = TimeSpan.FromSeconds(40);
        settings.EventDefinition!.TowerClosingWarningOffset = TimeSpan.FromSeconds(5);
        foreach (var phase in settings.EventDefinition.Phases)
        {
            phase.KillTarget = Math.Min(phase.KillTarget, WantedKills);
            phase.StandbyDuration = phase.StandbyDuration > TimeSpan.Zero ? TimeSpan.FromSeconds(2) : TimeSpan.Zero;
        }
    }

    /// <summary>Without the pendant, nobody survives on that map.</summary>
    private static async Task PutOnPendantAsync(TestClient client, Player player)
    {
        await EmptyBagAsync(player).ConfigureAwait(false);
        if (player.Inventory!.GetItem(PendantSlot) is { } old)
        {
            Assert.That(await player.Inventory.RemoveItemAsync(old).ConfigureAwait(false), Is.True);
        }

        var pendant = player.PersistenceContext.CreateNew<Item>();
        pendant.Definition = player.GameContext.Configuration.Items.Single(x => x is { Group: PendantGroup, Number: PendantNumber });
        pendant.Durability = pendant.Definition.Durability;
        Assert.That(await player.Inventory.AddItemAsync(pendant).ConfigureAwait(false), Is.True);
        var slot = player.Inventory.Items.Single(x => x.Definition == pendant.Definition).ItemSlot;
        await MoveItemAsync(client, ItemStorageKind.Inventory, slot, ItemStorageKind.Inventory, PendantSlot).ConfigureAwait(false);
        await WaitUntilAsync(client, () => player.Inventory.GetItem(PendantSlot)?.Definition == pendant.Definition, "The pendant isn't worn.").ConfigureAwait(false);
    }

    private static async Task FightAsync(TestClient client, Player player, KanturuGame game, Func<bool> isWon)
    {
        var end = DateTime.UtcNow + LongestFight;
        var hasSeenNightmare = false;
        while (!isWon())
        {
            var targets = game.Map.GetObjects().OfType<Monster>().Where(x => x is { IsAlive: true, Kind: CombatantKind.Monster })
                .OrderBy(x => x.Definition.Number != Nightmare).ThenBy(x => GetDistance(x.Position, player.Position)).ToList();
            hasSeenNightmare |= targets.Exists(x => x.Definition.Number == Nightmare);
            Assert.That(DateTime.UtcNow, Is.LessThan(end), () => $"The fight takes too long. {player.Position}, left: {string.Join(' ', targets.Select(x => $"{x.Definition.Number}@{x.Position}"))}");
            Assert.That((player.IsAlive, player.CurrentMiniGame), Is.EqualTo((true, game)), "The character died in the event.");
            player.Attributes![Stats.CurrentHealth] = player.Attributes[Stats.MaximumHealth];
            var isBusy = false;
            foreach (var target in targets)
            {
                if (await ChaseAsync(client, player, target).ConfigureAwait(false))
                {
                    isBusy = true;
                    break;
                }
            }

            if (!isBusy)
            {
                await client.PingAsync().ConfigureAwait(false);
                await Task.Delay(200).ConfigureAwait(false);
            }
        }

        Assert.That(hasSeenNightmare, Is.True, "The Nightmare never came.");
    }
}
