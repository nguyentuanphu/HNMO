// <copyright file="EventSteps.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup.Tests;

using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.PeriodicTasks;
using HNMO.GameServer;
using HNMO.Network.Packets.ClientToServer;
using HNMO.Pathfinding;
using HNMO.Persistence;
using static HNMO.Startup.Tests.JourneySteps;
using MiniGameType = HNMO.DataModel.Configuration.MiniGameType;

/// <summary>What a client does in each of the events with an entrance.</summary>
internal static class EventSteps
{
    private const float Strength = 5_000;
    private const float Health = 50_000;
    private const byte FirstBagSlot = 12;

    /// <summary>An entrance is open for at least a minute, and the countdown lasts another one.</summary>
    private static readonly TimeSpan LongestWait = TimeSpan.FromMinutes(4);

    /// <summary>Opens the entrance of the first level, as an administrator can do it.</summary>
    /// <param name="client">The client.</param>
    /// <param name="player">Its player.</param>
    /// <param name="type">The event.</param>
    /// <param name="phaseDuration">How long the entrance is open, and how long the players may stay afterwards.</param>
    /// <param name="gameDuration">How long the fight takes.</param>
    /// <returns>The definition and the game.</returns>
    public static async Task<(MiniGameDefinition Definition, MiniGameContext Game)> OpenAsync(TestClient client, Player player, MiniGameType type, TimeSpan phaseDuration, TimeSpan gameDuration)
    {
        var context = player.GameContext;
        var definition = context.Configuration.MiniGameDefinitions.Single(x => x is { GameLevel: 1 } && x.Type == type);
        var start = (IPeriodicMiniGameStartPlugIn)context.PlugInManager.GetStrategy<MiniGameType, IPeriodicMiniGameStartPlugIn>(type)!;
        if (start.GetType().GetProperty(nameof(PeriodicTaskBasePlugIn<PeriodicTaskConfiguration, PeriodicTaskGameServerState>.Configuration))?.GetValue(start) is PeriodicTaskConfiguration config)
        {
            config.Timetable.Clear();
        }

        // A game opened by the timetable shortly before uses the stored 5-minute enter duration instead of the short test phase.
        await start.DisposeRunningGamesAsync(context).ConfigureAwait(false);
        (definition.EnterDuration, definition.GameDuration, definition.ExitDuration) = (phaseDuration, gameDuration, phaseDuration);
        MiniGameContext? game = null;
        for (var i = 0; i < 10 && game is null; i++)
        {
            // The first one can be too early, if the server has just begun.
            ((IPeriodicTaskPlugIn)start).ForceStart();
            for (var j = 0; j < 30 && game is null; j++)
            {
                await Task.Delay(200).ConfigureAwait(false);
                game = context.MiniGames.TryGetRunningMiniGame(definition, null);
            }

            await client.PingAsync().ConfigureAwait(false);
        }

        Assert.That(game?.State, Is.EqualTo(MiniGameState.Open), "The entrance isn't open.");
        return (definition, game!);
    }

    /// <summary>Puts a ticket into the bag.</summary>
    /// <param name="player">The player.</param>
    /// <param name="definition">The definition of the event.</param>
    /// <returns>The ticket.</returns>
    public static async Task<Item> GiveTicketAsync(Player player, MiniGameDefinition definition)
    {
        var ticket = player.PersistenceContext.CreateNew<Item>();
        (ticket.Definition, ticket.Level, ticket.Durability) = (definition.TicketItem, (byte)definition.TicketItemLevel, 1);
        Assert.That(await player.Inventory!.AddItemAsync(ticket).ConfigureAwait(false), Is.True);
        return player.Inventory.Items.Single(x => x.Definition == definition.TicketItem && x.Level == definition.TicketItemLevel);
    }

    /// <summary>Tells the server that the client has loaded the map, and waits until the character is there.</summary>
    /// <param name="client">The client.</param>
    /// <param name="player">Its player.</param>
    /// <param name="number">The number of the map.</param>
    /// <returns>The task.</returns>
    public static async Task ArriveAsync(TestClient client, Player player, short number)
    {
        await client.Connection.SendClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        await WaitUntilAsync(client, () => player.CurrentMap?.Definition.Number == number, $"The character isn't in map {number}.").ConfigureAwait(false);
    }

    /// <summary>Waits longer than usual, because a phase of an event takes its time.</summary>
    /// <param name="client">The client.</param>
    /// <param name="condition">The condition.</param>
    /// <param name="message">What is wrong if it takes too long.</param>
    /// <param name="act">What the client does meanwhile.</param>
    /// <returns>The task.</returns>
    public static async Task WaitForPhaseAsync(TestClient client, Func<bool> condition, string message, Func<Task>? act = null)
    {
        var end = DateTime.UtcNow + LongestWait;
        while (!condition())
        {
            Assert.That(DateTime.UtcNow, Is.LessThan(end), message);
            await (act?.Invoke() ?? Task.CompletedTask).ConfigureAwait(false);
            await client.PingAsync().ConfigureAwait(false);
            await Task.Delay(200).ConfigureAwait(false);
        }
    }

    /// <summary>Makes a character so strong that the way through an event depends on its rules only.</summary>
    /// <param name="player">The player.</param>
    /// <param name="strength">What is added to its damage, its rates and its defence.</param>
    public static void Strengthen(Player player, float strength = Strength)
    {
        foreach (var stat in new[] { Stats.MinimumPhysBaseDmg, Stats.MaximumPhysBaseDmg, Stats.AttackRatePvm, Stats.AttackRatePvp, Stats.DefensePvm })
        {
            player.Attributes!.AddElement(new SimpleElement(strength, AggregateType.AddRaw), stat);
        }

        AddHealth(player);
    }

    /// <summary>Gives a character so much health that no bad luck can kill it, because even the least damage of twenty monsters adds up.</summary>
    /// <param name="player">The player.</param>
    public static void AddHealth(Player player)
    {
        player.Attributes!.AddElement(new SimpleElement(Health, AggregateType.AddRaw), Stats.MaximumHealth);
        player.Attributes[Stats.CurrentHealth] = player.Attributes[Stats.MaximumHealth];
    }

    /// <summary>Empties the bag, because those of the test accounts have no place for a ticket.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The task.</returns>
    public static async Task EmptyBagAsync(Player player)
    {
        foreach (var item in player.Inventory!.Items.Where(x => x.ItemSlot >= FirstBagSlot).ToList())
        {
            await player.Inventory.RemoveItemAsync(item).ConfigureAwait(false);
        }
    }

    /// <summary>Goes a part of the way to somebody, or hits when it's near.</summary>
    /// <param name="client">The client.</param>
    /// <param name="player">Its player.</param>
    /// <param name="target">The target.</param>
    /// <returns><c>false</c>, if there is no way.</returns>
    public static async Task<bool> ChaseAsync(TestClient client, Player player, IAttackable target)
    {
        await client.PingAsync().ConfigureAwait(false);
        if (GetDistance(target.Position, player.Position) <= 1)
        {
            await HitAsync(client, player, target).ConfigureAwait(false);
            return true;
        }

        return await ApproachAsync(client, player, target.Position).ConfigureAwait(false);
    }

    /// <summary>Hits somebody who is near enough.</summary>
    /// <param name="client">The client.</param>
    /// <param name="player">Its player.</param>
    /// <param name="target">Whom it hits.</param>
    /// <returns>The task.</returns>
    public static async Task HitAsync(TestClient client, Player player, IAttackable target)
    {
        var id = ((GameLogic.IIdentifiable)target).Id;
        await client.SendAsync([0xC1, 0x07, client.HitCode, (byte)(id >> 8), (byte)id, 120, player.Position.GetDirectionTo(target.Position).ToPacketByte()]).ConfigureAwait(false);
        await Task.Delay(200).ConfigureAwait(false);
    }

    /// <summary>Gets the middle of a gate.</summary>
    /// <param name="gate">The gate.</param>
    /// <returns>The place.</returns>
    public static Point GetMiddle(EnterGate gate) => new((byte)((gate.X1 + gate.X2) / 2), (byte)((gate.Y1 + gate.Y2) / 2));

    /// <summary>Walks to a gate and goes through it.</summary>
    /// <param name="client">The client.</param>
    /// <param name="player">Its player.</param>
    /// <param name="gate">The gate.</param>
    /// <param name="act">What happens again and again on the way.</param>
    /// <returns>The task.</returns>
    public static async Task EnterGateAsync(TestClient client, Player player, EnterGate gate, Func<Task>? act = null)
    {
        await GoToAsync(client, player, GetMiddle(gate), act).ConfigureAwait(false);
        await client.Connection.SendEnterGateRequestAsync((ushort)gate.Number, 0, 0).ConfigureAwait(false);
        await client.WaitForAsync("1C").ConfigureAwait(false);
        await ArriveAsync(client, player, gate.TargetGate!.Map!.Number).ConfigureAwait(false);
    }

    /// <summary>Goes a part of the way to a place, which may be one where nobody can stand.</summary>
    /// <param name="client">The client.</param>
    /// <param name="player">Its player.</param>
    /// <param name="target">The place.</param>
    /// <returns><c>false</c>, if there is no way.</returns>
    public static async Task<bool> ApproachAsync(TestClient client, Player player, Point target)
    {
        var places = from x in Enumerable.Range(target.X - 1, 3)
                     from y in Enumerable.Range(target.Y - 1, 3)
                     let place = new Point((byte)x, (byte)y)
                     where place != target && player.CurrentMap!.Terrain.WalkMap[x, y]
                     orderby GetDistance(place, player.Position)
                     select place;
        foreach (var place in places)
        {
            if (place == player.Position)
            {
                return true;
            }

            if (FindWay(player, place) is { Count: > 0 })
            {
                await WalkAsync(client, player, place, true, true).ConfigureAwait(false);
                return true;
            }
        }

        return false;
    }

    /// <summary>Goes to a place, until it's beside it.</summary>
    /// <param name="client">The client.</param>
    /// <param name="player">Its player.</param>
    /// <param name="target">The place.</param>
    /// <param name="act">What happens meanwhile.</param>
    /// <returns>The task.</returns>
    public static async Task GoToAsync(TestClient client, Player player, Point target, Func<Task>? act = null)
    {
        while (GetDistance(player.Position, target) > 1)
        {
            await client.PingAsync().ConfigureAwait(false);
            await (act?.Invoke() ?? Task.CompletedTask).ConfigureAwait(false);
            Assert.That(await ApproachAsync(client, player, target).ConfigureAwait(false), Is.True, $"There is no way from {player.Position} to {target}.");
        }
    }

    /// <summary>Waits until the event has let the character go, and until that one is back at the usual place.</summary>
    /// <param name="client">The client.</param>
    /// <param name="player">Its player.</param>
    /// <param name="map">The map of the event.</param>
    /// <returns>The task.</returns>
    public static async Task ComeBackAsync(TestClient client, Player player, GameMapDefinition map)
    {
        await WaitForPhaseAsync(client, () => player.CurrentMiniGame is null, "The character is still in the event.").ConfigureAwait(false);
        await client.WaitForAsync("1C").ConfigureAwait(false);
        await ArriveAsync(client, player, map.SafezoneMap!.Number).ConfigureAwait(false);
    }
}
