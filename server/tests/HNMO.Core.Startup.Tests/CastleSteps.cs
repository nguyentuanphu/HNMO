// <copyright file="CastleSteps.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup.Tests;

using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.NPC;
using HNMO.Network.Packets.ClientToServer;
using HNMO.Pathfinding;
using static HNMO.Startup.Tests.EventSteps;
using static HNMO.Startup.Tests.JourneySteps;
using MiniGameType = HNMO.DataModel.Configuration.MiniGameType;
using ToClient = HNMO.Network.Packets.ServerToClient;

/// <summary>What the clients do in the first blood castle and in the first chaos castle.</summary>
internal static class CastleSteps
{
    private const short Archangel = 232;
    private const short Gate = 131;
    private const short Statue = 132;
    private const byte FailedResult = 1;
    private const int KilledMonsters = 5;
    private const int MonstersInChaos = 98;

    /// <summary>A blast moves up to four tiles, and from here all of them are neither over the edge nor over one of the holes.</summary>
    private static readonly Point SafePlace = new(33, 79);

    private static readonly TimeSpan PhaseDuration = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan BloodDuration = TimeSpan.FromMinutes(8);
    private static readonly TimeSpan ChaosDuration = TimeSpan.FromMinutes(1);

    /// <summary>Opens the way over the bridge, breaks the gate and the statue, and brings the weapon back to the archangel.</summary>
    /// <param name="client">The client.</param>
    /// <param name="player">Its player.</param>
    /// <returns>The score.</returns>
    public static async Task<int> SaveArchangelAsync(TestClient client, Player player)
    {
        var (definition, game) = await OpenAsync(client, player, MiniGameType.BloodCastle, PhaseDuration, BloodDuration).ConfigureAwait(false);
        var ticket = await GiveTicketAsync(player, definition).ConfigureAwait(false);
        await client.Connection.SendBloodCastleEnterRequestAsync(1, ticket.ItemSlot).ConfigureAwait(false);
        Assert.That((await client.WaitForAsync("9A").ConfigureAwait(false))[3], Is.Zero, "The result of entering");
        await ArriveAsync(client, player, game.Map.Definition.Number).ConfigureAwait(false);
        Assert.That(player.Inventory!.Items, Has.No.Member(ticket), "The ticket is used up.");
        var map = player.CurrentMap!;
        var archangel = map.GetObjects().OfType<NonPlayerCharacter>().Single(x => x.Definition.Number == Archangel);
        await WaitForPhaseAsync(client, () => game.State == MiniGameState.Playing, "The game doesn't begin.").ConfigureAwait(false);
        var (experience, money) = (player.SelectedCharacter!.Experience, player.Money);
        var hosted = (HostedMiniGame)game;
        IAttackable? blockedTarget = null;
        MiniGameChangeEvent? blockedAt = null;
        var hasBlocked = false;
        while (Find(Gate) is not null || Find(Statue) is not null || !map.GetObjects().OfType<DroppedItem>().Any(x => IsWeapon(x.Item)))
        {
            Assert.That((game.State, player.IsAlive), Is.EqualTo((MiniGameState.Playing, true)), "The state before the weapon is there");
            var targets = map.GetObjects().OfType<Monster>().Where(x => x.IsAlive).OrderBy(x => GetDistance(x.Position, player.Position)).Cast<IAttackable>().ToList();
            var (objective, candidates) = SelectCandidates(hosted.NextChange, targets, Find, hasBlocked, blockedTarget, blockedAt);
            var moved = false;
            foreach (var target in candidates)
            {
                if (await ChaseAsync(client, player, target).ConfigureAwait(false))
                {
                    if (ReferenceEquals(target, objective))
                    {
                        hasBlocked = false;
                    }

                    moved = true;
                    break;
                }

                if (ReferenceEquals(target, objective))
                {
                    (blockedTarget, blockedAt, hasBlocked) = (objective, hosted.NextChange, true);
                }
            }

            if (!moved && hasBlocked)
            {
                hasBlocked = false;
            }
        }

        var weapon = map.GetObjects().OfType<DroppedItem>().Single(x => IsWeapon(x.Item));
        await GoToAsync(client, player, weapon.Position).ConfigureAwait(false);
        await client.Connection.SendPickupItemRequestAsync(weapon.Id).ConfigureAwait(false);
        await WaitUntilAsync(client, () => player.Inventory.Items.Any(IsWeapon), "The weapon isn't in the bag.").ConfigureAwait(false);
        await GoToAsync(client, player, archangel.Position).ConfigureAwait(false);
        await client.Connection.SendTalkToNpcRequestAsync(archangel.Id).ConfigureAwait(false);
        ToClient.BloodCastleScore table = (await client.WaitForAsync("93").ConfigureAwait(false)).AsMemory();
        Assert.Multiple(() =>
        {
            Assert.That((table.Success, table.PlayerName), Is.EqualTo((true, player.Name)));
            Assert.That(((HostedMiniGame)game).Winner, Is.EqualTo(player));
            Assert.That(player.Inventory.Items.Where(IsWeapon), Is.Empty);
            Assert.That(player.SelectedCharacter.Experience, Is.GreaterThan(experience));
            Assert.That(player.Money, Is.EqualTo(money + table.BonusMoney), "The money");
        });

        var score = (int)table.TotalScore;
        await ComeBackAsync(client, player, map.Definition).ConfigureAwait(false);
        return score;

        IAttackable? Find(short number) => map.GetObjects().OfType<NonPlayerCharacter>().Where(x => x.Definition.Number == number).OfType<IAttackable>().FirstOrDefault(x => x.IsAlive);
    }

    /// <summary>Two players enter the chaos castle. One of them kills the other and some guards, and is the last one.</summary>
    /// <param name="client">The client of the winner.</param>
    /// <param name="player">The winner.</param>
    /// <param name="otherClient">The client of the other one.</param>
    /// <param name="other">The other one.</param>
    /// <returns>The task.</returns>
    public static async Task BeLastAsync(TestClient client, Player player, TestClient otherClient, Player other)
    {
        var (definition, game) = await OpenAsync(client, player, MiniGameType.ChaosCastle, PhaseDuration, ChaosDuration).ConfigureAwait(false);
        await EnterAsync(client, player).ConfigureAwait(false);
        await EnterAsync(otherClient, other).ConfigureAwait(false);
        await WaitForPhaseAsync(client, () => game.State == MiniGameState.Playing, "The game doesn't begin.", () => otherClient.PingAsync().AsTask()).ConfigureAwait(false);
        await WaitUntilAsync(client, () => Guards().Count() == MonstersInChaos, "The castle has another number of guards.").ConfigureAwait(false);

        // Otherwise the guards could be faster, or could strike the last blow.
        AddHealth(other);
        var power = new SimpleElement(200_000, AggregateType.AddRaw);
        player.Attributes!.AddElement(power, Stats.MinimumPhysBaseDmg);
        player.Attributes.AddElement(power, Stats.MaximumPhysBaseDmg);
        while (other.IsAlive)
        {
            Assert.That(await ChaseAsync(client, player, other).ConfigureAwait(false), Is.True, "There is no way to the other player.");
            await otherClient.PingAsync().ConfigureAwait(false);
        }

        Assert.That(other.LastDeath?.Killer, Is.SameAs(player), "Somebody else was faster.");
        for (var left = MonstersInChaos - KilledMonsters; Guards().Count() > left;)
        {
            Assert.That((game.State, player.IsAlive), Is.EqualTo((MiniGameState.Playing, true)), () => $"The winner died at {player.Position} ({game.State}) after {MonstersInChaos - Guards().Count()} guards: {player.LastDeath}.");
            if (player.Position != SafePlace)
            {
                await WalkAsync(client, player, SafePlace, true).ConfigureAwait(false);
            }
            else if (Guards().FirstOrDefault(x => GetDistance(x.Position, player.Position) <= 1) is { } guard)
            {
                await ChaseAsync(client, player, guard).ConfigureAwait(false);
            }
            else
            {
                await Task.Delay(100).ConfigureAwait(false);
            }

            await client.PingAsync().ConfigureAwait(false);
            await otherClient.PingAsync().ConfigureAwait(false);
        }

        await otherClient.WaitForAsync("F304").ConfigureAwait(false);
        await ArriveAsync(otherClient, other, game.Map.Definition.SafezoneMap!.Number).ConfigureAwait(false);
        await WaitForPhaseAsync(client, () => ((HostedMiniGame)game).Winner is not null, "The game doesn't end.", () => otherClient.PingAsync().AsTask()).ConfigureAwait(false);
        ToClient.ChaosCastleScore table = (await client.WaitForAsync("93").ConfigureAwait(false)).AsMemory();
        Assert.That((table.Success, table.PlayerName, table.MonsterKillCount, table.PlayerKillCount), Is.EqualTo((true, player.Name, (uint)KilledMonsters, 1u)));
        await ComeBackAsync(client, player, game.Map.Definition).ConfigureAwait(false);

        IEnumerable<Monster> Guards() => game.Map.GetObjects().OfType<Monster>().Where(x => x.IsAlive);

        async Task EnterAsync(TestClient oneClient, Player one)
        {
            await EmptyBagAsync(one).ConfigureAwait(false);
            var ticket = await GiveTicketAsync(one, definition).ConfigureAwait(false);
            var money = one.Money;
            await oneClient.Connection.SendChaosCastleEnterRequestAsync(1, ticket.ItemSlot).ConfigureAwait(false);
            Assert.That((await oneClient.WaitForAsync("AF01").ConfigureAwait(false))[4], Is.Zero, "The result of entering");
            await ArriveAsync(oneClient, one, game.Map.Definition.Number).ConfigureAwait(false);
            Assert.That(one.Money, Is.EqualTo(money - definition.EntranceFee));
        }
    }

    /// <summary>Tries to enter an event which this realm doesn't have.</summary>
    /// <param name="client">The client.</param>
    /// <param name="player">Its player.</param>
    /// <returns>The task.</returns>
    public static async Task CheckNoChaosAsync(TestClient client, Player player)
    {
        await client.Connection.SendChaosCastleEnterRequestAsync(1, 0).ConfigureAwait(false);
        Assert.That((await client.WaitForAsync("AF01").ConfigureAwait(false))[4], Is.EqualTo(FailedResult), "The result of entering");
        Assert.That(player.CurrentMiniGame, Is.Null);
    }

    private static bool IsWeapon(Item item) => item.Definition is { Group: 13, Number: 19 };

    /// <summary>Orders candidate targets so the current gate, statue, or required specific kill objective precedes ordinary bridge monsters unless currently blocked.</summary>
    /// <param name="nextChange">The pending mini-game change event, if any.</param>
    /// <param name="nearestTargets">Alive monsters ordered by distance from the player.</param>
    /// <param name="findByNumber">Looks up a live target by monster definition number.</param>
    /// <param name="hasBlocked">Whether approaching the previous objective failed.</param>
    /// <param name="blockedTarget">The objective that was previously unreachable.</param>
    /// <param name="blockedAt">The pending change event active when the objective was blocked.</param>
    /// <returns>The resolved objective (if any) and the ordered candidate targets.</returns>
    internal static (IAttackable? Objective, IEnumerable<IAttackable> Candidates) SelectCandidates(
        MiniGameChangeEvent? nextChange,
        IReadOnlyList<IAttackable> nearestTargets,
        Func<short, IAttackable?> findByNumber,
        bool hasBlocked = false,
        IAttackable? blockedTarget = null,
        MiniGameChangeEvent? blockedAt = null)
    {
        var objective = findByNumber(Gate)
            ?? findByNumber(Statue)
            ?? (nextChange is { Target: KillTarget.Specific, TargetDefinition: { } needed } ? findByNumber(needed.Number) : null);
        var canTryObjective = objective is not null
            && (!hasBlocked || !ReferenceEquals(objective, blockedTarget) || !ReferenceEquals(nextChange, blockedAt) || nearestTargets.Count == 0);
        return (objective, canTryObjective ? nearestTargets.Prepend(objective!) : nearestTargets);
    }
}
