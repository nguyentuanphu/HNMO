// <copyright file="RaklionSteps.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup.Tests;

using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Raklion;
using HNMO.Network.Packets.ClientToServer;
using HNMO.Pathfinding;
using static HNMO.Startup.Tests.EventSteps;
using static HNMO.Startup.Tests.JourneySteps;
using ToClient = HNMO.Network.Packets.ServerToClient;

/// <summary>What a client does in the hatchery of Raklion.</summary>
internal static class RaklionSteps
{
    private const short Snowfield = 57;
    private const short Hatchery = 58;
    private const short Selupan = 459;
    private static readonly short[] Eggs = [460, 461, 462];
    private static readonly TimeSpan LongestFight = TimeSpan.FromMinutes(15);

    /// <summary>Goes to the hatchery, breaks the eggs and beats Selupan. Then the hatchery is closed.</summary>
    /// <param name="client">The client.</param>
    /// <param name="player">Its player.</param>
    /// <returns>The task.</returns>
    public static async Task WinAsync(TestClient client, Player player)
    {
        var game = player.GameContext;
        var warp = game.Configuration.WarpList.First(x => x.Gate?.Map?.Number == Snowfield);
        await client.Connection.SendWarpCommandRequestAsync(0, (ushort)warp.Index).ConfigureAwait(false);
        await client.WaitForAsync("1C").ConfigureAwait(false);
        await ArriveAsync(client, player, Snowfield).ConfigureAwait(false);
        await GoThroughAsync(client, player, Hatchery).ConfigureAwait(false);
        await WaitForPhaseAsync(client, () => RaklionPlugIn.GetContext(game) is { IsEventRunning: true }, "The event doesn't begin.").ConfigureAwait(false);
        var context = RaklionPlugIn.GetContext(game)!;
        var map = player.CurrentMap!;
        Assert.That(map.GetObjects().OfType<Monster>().Count(x => Eggs.Contains(x.Definition.Number)), Is.EqualTo(15));

        var end = DateTime.UtcNow + LongestFight;
        var hasSeenSelupan = false;
        while (context.State != RaklionState.Notify4)
        {
            var targets = map.GetObjects().OfType<Monster>().Where(x => x.IsAlive).OrderBy(x => x.Definition.Number != Selupan).ThenBy(x => GetDistance(x.Position, player.Position)).ToList();
            hasSeenSelupan |= targets.Exists(x => x.Definition.Number == Selupan);
            Assert.That(DateTime.UtcNow, Is.LessThan(end), () => $"The fight takes too long. {context.State}, {player.Position}, left: {string.Join(' ', targets.Select(x => $"{x.Definition.Number}@{x.Position}"))}");
            Assert.That((player.IsAlive, player.CurrentMap), Is.EqualTo((true, map)), "The character died in the event.");
            player.Attributes![Stats.CurrentHealth] = player.Attributes[Stats.MaximumHealth];
            await client.PingAsync().ConfigureAwait(false);
            foreach (var target in targets)
            {
                if (await ChaseAsync(client, player, target).ConfigureAwait(false))
                {
                    break;
                }
            }
        }

        Assert.That(hasSeenSelupan, Is.True);
        ToClient.RaklionBattleResult result = (await client.WaitForAsync("D113").ConfigureAwait(false)).AsMemory();
        Assert.That(result.Result, Is.EqualTo(ToClient.RaklionBattleResult.BattleResult.Success));
        Assert.That(context.CanEnterHatchery, Is.False, "It's closed.");
        Assert.That(context.RemainingTime, Is.GreaterThan(TimeSpan.FromHours(11)));

        // The time is stored, so a restart of the server doesn't open it.
        using var storage = game.PersistenceContextProvider.CreateNewTypedContext(typeof(PlugInConfiguration), false);
        var settings = (await storage.GetAsync<PlugInConfiguration>().ConfigureAwait(false)).Single(x => x.TypeId == typeof(RaklionPlugIn).GUID);
        Assert.That(settings.CustomConfiguration, Does.Match($"\"{nameof(RaklionEventDefinition.HatcheryClosedUntilUtc)}\":\\s*\"20"));
    }

    private static async Task GoThroughAsync(TestClient client, Player player, short target)
    {
        var gate = player.CurrentMap!.Definition.EnterGates.Single(x => x.TargetGate!.Map!.Number == target);
        await GoToAsync(client, player, new Point((byte)((gate.X1 + gate.X2) / 2), (byte)((gate.Y1 + gate.Y2) / 2))).ConfigureAwait(false);
        await client.Connection.SendEnterGateRequestAsync((ushort)gate.Number, 0, 0).ConfigureAwait(false);
        await client.WaitForAsync("1C").ConfigureAwait(false);
        await ArriveAsync(client, player, target).ConfigureAwait(false);
    }
}
