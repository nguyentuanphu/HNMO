// <copyright file="DevilSquareSteps.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup.Tests;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.DataModel.Statistics;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.PeriodicTasks;
using HNMO.GameServer;
using HNMO.Network.Packets;
using HNMO.Network.Packets.ClientToServer;
using HNMO.Network.Packets.ServerToClient;
using HNMO.Persistence;
using static HNMO.Startup.Tests.JourneySteps;
using MiniGameType = HNMO.DataModel.Configuration.MiniGameType;

/// <summary>What a client does to take part in the first devil square.</summary>
internal static class DevilSquareSteps
{
    private const short SquareMap = 9;
    private const short NoriaMap = 3;
    private const byte FailedResult = 1;
    private const int SpentStrength = 180;
    private const int PotionStacks = 20;
    private const byte SwordLevel = 9;

    private static readonly TimeSpan PhaseDuration = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan FightDuration = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan LongestWait = TimeSpan.FromMinutes(2);

    /// <summary>Goes in with a ticket, kills monsters until the time is over, and comes back to Noria with the reward.</summary>
    /// <param name="client">The client.</param>
    /// <param name="player">Its player.</param>
    /// <returns>The score.</returns>
    public static async Task<int> TakePartAsync(TestClient client, Player player)
    {
        var (definition, game) = await OpenAsync(client, player).ConfigureAwait(false);
        var ticket = await GiveTicketAsync(player, definition).ConfigureAwait(false);
        await UsePointsAsync(client, player).ConfigureAwait(false);
        await TakeSwordAsync(client, player).ConfigureAwait(false);
        await GivePotionsAsync(player).ConfigureAwait(false);
        await WaitForPhaseAsync(client, () => IsHealthy(player), "The potions don't help.", () => DrinkAsync(client, player)).ConfigureAwait(false);
        await client.Connection.SendDevilSquareEnterRequestAsync(0, ticket.ItemSlot).ConfigureAwait(false);
        await client.WaitForAsync("1C").ConfigureAwait(false);
        Assert.That((await client.WaitForAsync("90").ConfigureAwait(false))[3], Is.Zero, "The result of entering");
        await ArriveAsync(client, player, SquareMap).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(player.CurrentMiniGame, Is.EqualTo(game));
            Assert.That(player.Inventory!.Items, Has.No.Member(ticket), "The ticket is used up.");
        });
        var (experience, money) = (player.SelectedCharacter!.Experience, player.Money);
        await WaitForPhaseAsync(client, () => game.State == MiniGameState.Playing, "The game doesn't begin.").ConfigureAwait(false);
        await FightAsync(client, player, game).ConfigureAwait(false);
        MiniGameScoreTable table = (await client.WaitForAsync("93").ConfigureAwait(false)).AsMemory();
        var entry = table[0];
        Assert.Multiple(() =>
        {
            Assert.That((table.PlayerRank, table.ResultCount, entry.PlayerName), Is.EqualTo(((byte)1, (byte)1, player.Name)));
            Assert.That(player.SelectedCharacter.Experience, Is.GreaterThanOrEqualTo(experience + entry.BonusExperience), "The reward");
            Assert.That(player.Money, Is.EqualTo(money + entry.BonusMoney), "The money");
        });

        var score = (int)entry.TotalScore;
        Assert.That(score, Is.Positive);
        await WaitForPhaseAsync(client, () => player.CurrentMiniGame is null, "The character is still in the event.").ConfigureAwait(false);
        await client.WaitForAsync("1C").ConfigureAwait(false);
        await ArriveAsync(client, player, NoriaMap).ConfigureAwait(false);
        Assert.That(player.CurrentMiniGame, Is.Null);
        return score;
    }

    /// <summary>Tries to go in where the realm forbids it.</summary>
    /// <param name="client">The client.</param>
    /// <param name="player">Its player.</param>
    /// <returns>The task.</returns>
    public static async Task CheckRefusalAsync(TestClient client, Player player)
    {
        var (definition, _) = await OpenAsync(client, player).ConfigureAwait(false);
        var ticket = await GiveTicketAsync(player, definition).ConfigureAwait(false);
        await client.Connection.SendDevilSquareEnterRequestAsync(0, ticket.ItemSlot).ConfigureAwait(false);
        Assert.That((await client.WaitForAsync("90").ConfigureAwait(false))[3], Is.EqualTo(FailedResult), "The result of entering");
        Assert.Multiple(() =>
        {
            Assert.That(player.CurrentMiniGame, Is.Null);
            Assert.That(player.Inventory!.Items, Has.Member(ticket), "The ticket is still there.");
        });
    }

    /// <summary>Checks that the ranking is in the database.</summary>
    /// <param name="player">The player who took part.</param>
    /// <param name="score">The score.</param>
    /// <returns>The task.</returns>
    public static async Task CheckRankingAsync(Player player, int score)
    {
        using var context = player.GameContext.PersistenceContextProvider.CreateNewTypedContext(typeof(MiniGameRankingEntry), false, player.GameContext.Configuration);
        var entries = (await context.GetAsync<MiniGameRankingEntry>().ConfigureAwait(false)).ToList();
        Assert.That(entries.Select(x => (x.Rank, x.Score, x.Character?.Name, x.MiniGame?.GameLevel)), Is.EqualTo(new (int, int, string?, byte?)[] { (1, score, player.Name, 1) }));
    }

    /// <summary>Opens the entrance, as an administrator can do it. Each part takes the shortest time.</summary>
    private static async Task<(MiniGameDefinition Definition, MiniGameContext Game)> OpenAsync(TestClient client, Player player)
    {
        var context = player.GameContext;
        var definition = context.Configuration.MiniGameDefinitions.Single(x => x is { Type: MiniGameType.DevilSquare, GameLevel: 1 });
        (definition.EnterDuration, definition.GameDuration, definition.ExitDuration) = (PhaseDuration, FightDuration, PhaseDuration);
        var start = (IPeriodicTaskPlugIn)context.PlugInManager.GetStrategy<MiniGameType, IPeriodicMiniGameStartPlugIn>(MiniGameType.DevilSquare)!;
        MiniGameContext? game = null;
        for (var i = 0; i < 10 && game is null; i++)
        {
            // The first one can be too early, if the server has just begun.
            start.ForceStart();
            for (var j = 0; j < 20 && game is null; j++)
            {
                await Task.Delay(200).ConfigureAwait(false);
                game = context.MiniGames.TryGetRunningMiniGame(definition, null);
            }

            await client.PingAsync().ConfigureAwait(false);
        }

        Assert.That(game?.State, Is.EqualTo(MiniGameState.Open), "The entrance isn't open.");
        return (definition, game!);
    }

    /// <summary>The characters of the test accounts have spent no points, and so they would die at once.</summary>
    private static async Task UsePointsAsync(TestClient client, Player player)
    {
        var points = player.SelectedCharacter!.LevelUpPoints;
        var (strength, agility) = (player.Attributes![Stats.BaseStrength], player.Attributes[Stats.BaseAgility]);
        var map = player.CurrentMap!.Definition.Number;
        foreach (var command in new[] { $"/add agi {points - SpentStrength}", $"/add str {SpentStrength}" })
        {
            await client.Connection.SendPublicChatMessageAsync(player.Name, command).ConfigureAwait(false);
            if (client.IsExtended)
            {
                // The answer of these versions has all new values.
                await client.WaitForAsync("F306").ConfigureAwait(false);
                continue;
            }

            // The others enter their map again after so many points.
            await client.WaitForAsync("1C").ConfigureAwait(false);
            await ArriveAsync(client, player, map).ConfigureAwait(false);
        }

        Assert.That(player.SelectedCharacter.LevelUpPoints, Is.Zero);
        Assert.That((player.Attributes[Stats.BaseStrength], player.Attributes[Stats.BaseAgility]), Is.EqualTo((strength + SpentStrength, agility + points - SpentStrength)));
    }

    private static async Task TakeSwordAsync(TestClient client, Player player)
    {
        var sword = player.PersistenceContext.CreateNew<Item>();
        sword.Definition = player.GameContext.Configuration.Items.Single(x => x is { Group: 0, Number: 5 });
        (sword.Level, sword.Durability) = (SwordLevel, sword.Definition.Durability);
        Assert.That(await player.Inventory!.AddItemAsync(sword).ConfigureAwait(false), Is.True);
        var damage = player.Attributes![Stats.MaximumPhysBaseDmg];
        if (player.Inventory.GetItem(0) is { } old)
        {
            var free = (byte)player.Inventory.CheckInvSpace(old)!;
            await MoveItemAsync(client, ItemStorageKind.Inventory, 0, ItemStorageKind.Inventory, free).ConfigureAwait(false);
            await WaitUntilAsync(client, () => player.Inventory.GetItem(free) == old, "The old weapon isn't in the bag.").ConfigureAwait(false);
        }

        await MoveItemAsync(client, ItemStorageKind.Inventory, sword.ItemSlot, ItemStorageKind.Inventory, 0).ConfigureAwait(false);
        await WaitUntilAsync(client, () => player.Inventory.GetItem(0) == sword, "The sword isn't in the hand.").ConfigureAwait(false);
        Assert.That(player.Attributes[Stats.MaximumPhysBaseDmg], Is.GreaterThan(damage));
    }

    private static bool IsPotion(Item item) => item.Definition is { Group: 14, Number: 3 };

    private static async Task GivePotionsAsync(Player player)
    {
        var definition = player.GameContext.Configuration.Items.Single(x => x is { Group: 14, Number: 3 });
        for (var i = 0; i < PotionStacks; i++)
        {
            var potions = player.PersistenceContext.CreateNew<Item>();
            (potions.Definition, potions.Durability) = (definition, definition.Durability);
            Assert.That(await player.Inventory!.AddItemAsync(potions).ConfigureAwait(false), Is.True);
        }
    }

    private static async Task<Item> GiveTicketAsync(Player player, MiniGameDefinition definition)
    {
        var ticket = player.PersistenceContext.CreateNew<Item>();
        (ticket.Definition, ticket.Level, ticket.Durability) = (definition.TicketItem, (byte)definition.TicketItemLevel, 1);
        Assert.That(await player.Inventory!.AddItemAsync(ticket).ConfigureAwait(false), Is.True);
        return player.Inventory.Items.Single(x => x.Definition == definition.TicketItem && x.Level == definition.TicketItemLevel);
    }

    /// <summary>Waits longer than usual, because a phase of the event takes its time.</summary>
    private static async Task WaitForPhaseAsync(TestClient client, Func<bool> condition, string message, Func<Task>? act = null)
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

    private static async Task ArriveAsync(TestClient client, Player player, short number)
    {
        await client.Connection.SendClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        await WaitUntilAsync(client, () => player.CurrentMap?.Definition.Number == number, $"The character isn't in map {number}.").ConfigureAwait(false);
    }

    private static bool IsHealthy(Player player) => player.Attributes![Stats.CurrentHealth] >= player.Attributes[Stats.MaximumHealth] * 0.9;

    /// <summary>Drinks when more than a tenth of the health is missing.</summary>
    private static async Task DrinkAsync(TestClient client, Player player)
    {
        if (!IsHealthy(player) && player.Inventory!.Items.FirstOrDefault(IsPotion) is { } potion)
        {
            await client.Connection.SendConsumeItemRequestAsync(potion.ItemSlot, 0, default).ConfigureAwait(false);
        }
    }

    private static async Task FightAsync(TestClient client, Player player, MiniGameContext game)
    {
        while (game.State == MiniGameState.Playing)
        {
            Assert.That(player.IsAlive, Is.True, "The character died in the event.");
            await client.PingAsync().ConfigureAwait(false);
            await DrinkAsync(client, player).ConfigureAwait(false);
            var target = game.Map.GetObjects().OfType<Monster>().Where(x => x.IsAlive).MinBy(x => GetDistance(x.Position, player.Position));
            if (target is not null && GetDistance(target.Position, player.Position) > 1)
            {
                await WalkAsync(client, player, target.Position).ConfigureAwait(false);
            }
            else if (target is not null)
            {
                await client.SendAsync([0xC1, 0x07, client.HitCode, (byte)(target.Id >> 8), (byte)target.Id, 120, player.Position.GetDirectionTo(target.Position).ToPacketByte()]).ConfigureAwait(false);
            }

            await Task.Delay(300).ConfigureAwait(false);
        }
    }
}
