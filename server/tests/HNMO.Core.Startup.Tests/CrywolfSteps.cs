// <copyright file="CrywolfSteps.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup.Tests;

using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Crywolf;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlugIns;
using HNMO.Network.Packets;
using HNMO.Network.Packets.ClientToServer;
using static HNMO.Startup.Tests.EventSteps;
using static HNMO.Startup.Tests.JourneySteps;
using ToClient = HNMO.Network.Packets.ServerToClient;

/// <summary>What clients do when the fortress of Crywolf is attacked.</summary>
internal static class CrywolfSteps
{
    private const short Fortress = 34;
    private const short Balgass = 349;
    private const short Statue = 204;
    private const short FirstAltar = 205;
    private const int GuardedDistance = 12;
    private const short CommonWerewolf = 313;

    /// <summary>Goes to the fortress.</summary>
    /// <param name="client">The client.</param>
    /// <param name="player">Its player.</param>
    /// <returns>The task.</returns>
    public static async Task EnterFortressAsync(TestClient client, Player player)
    {
        await WaitForPhaseAsync(client, () => CrywolfPlugIn.GetContext(player.GameContext) is not null, "The event isn't there.").ConfigureAwait(false);
        var warp = player.GameContext.Configuration.WarpList.First(x => x.Gate?.Map?.Number == Fortress);
        await client.Connection.SendWarpCommandRequestAsync(0, (ushort)warp.Index).ConfigureAwait(false);
        await client.WaitForAsync("1C").ConfigureAwait(false);
        await ArriveAsync(client, player, Fortress).ConfigureAwait(false);
        ToClient.CrywolfInfo info = (await client.WaitForAsync("BD00").ConfigureAwait(false)).AsMemory();
        Assert.That((info.Occupation, info.State), Is.EqualTo((ToClient.CrywolfInfo.OccupationState.Peace, ToClient.CrywolfInfo.CrywolfState.None)));
    }

    /// <summary>An elf holds an altar, while a fighter defeats Balgass.</summary>
    /// <param name="elf">The client of the elf, and its player.</param>
    /// <param name="fighter">The client of the fighter, and its player.</param>
    /// <returns>The task.</returns>
    public static async Task DefendAsync((TestClient Client, Player Player) elf, (TestClient Client, Player Player) fighter)
    {
        var game = elf.Player.GameContext;
        var map = elf.Player.CurrentMap!;
        var altar = map.GetObjects().OfType<NonPlayerCharacter>().Single(x => x.Definition.Number == FirstAltar);
        while (elf.Player.Position != altar.Position)
        {
            await HealAsync().ConfigureAwait(false);
            await WalkAsync(elf.Client, elf.Player, altar.Position, true).ConfigureAwait(false);
        }

        await GoToAsync(fighter.Client, fighter.Player, altar.Position, HealAsync).ConfigureAwait(false);
        await elf.Client.Connection.SendCrywolfContractRequestAsync(altar.Id).ConfigureAwait(false);
        ToClient.CrywolfContractResult answer = (await elf.Client.WaitForAsync("BD03").ConfigureAwait(false)).AsMemory();
        Assert.That(answer.Result, Is.Zero, "Nobody attacks, so there is no contract.");

        // Whoever rides can't hold an altar.
        await EmptyBagAsync(elf.Player).ConfigureAwait(false);
        await MoveItemAsync(elf.Client, ItemStorageKind.Inventory, EquipmentSlots.PetSlot, ItemStorageKind.Inventory, (byte)StorageLayout.Inventory.SingleSlotCount).ConfigureAwait(false);
        await WaitUntilAsync(elf.Client, () => elf.Player.Inventory!.GetItem(EquipmentSlots.PetSlot) is null, "The elf still rides.").ConfigureAwait(false);

        var context = CrywolfPlugIn.GetContext(game)!;
        Start(game);
        await WaitForPhaseAsync(elf.Client, () => context.State == CrywolfState.Ready, "Nobody attacks.", HealAsync).ConfigureAwait(false);
        Assert.That(map.GetObjects().OfType<NonPlayerCharacter>().Any(x => x.Definition.Number == CommonWerewolf), Is.False, "The usual monsters are gone.");
        await elf.Client.Connection.SendCrywolfContractRequestAsync(altar.Id).ConfigureAwait(false);
        answer = (await elf.Client.WaitForAsync("BD03").ConfigureAwait(false)).AsMemory();
        Assert.That(answer.Result, Is.EqualTo(1), $"The elf doesn't get the altar at {altar.Position} from {elf.Player.Position}: {elf.Client.Messages}");
        await WaitForPhaseAsync(elf.Client, () => context.ContractedAltarCount == 1, "The altar isn't protected.", HealAsync).ConfigureAwait(false);
        await WaitForPhaseAsync(fighter.Client, () => FindBalgass() is not null, "Balgass doesn't come.", HealAsync).ConfigureAwait(false);
        while (context.State == CrywolfState.Start)
        {
            await HealAsync().ConfigureAwait(false);
            await elf.Client.PingAsync().ConfigureAwait(false);

            // The army stuns whoever runs through it. So the fighter stays near the altar and lets them come.
            var target = map.GetObjects().OfType<Monster>().Where(x => x.IsAlive && x.Definition.Number != Statue && GetDistance(x.Position, altar.Position) <= GuardedDistance)
                .OrderBy(x => x.Definition.Number != Balgass).ThenBy(x => GetDistance(x.Position, fighter.Player.Position)).FirstOrDefault();
            if (target is null || !await ChaseAsync(fighter.Client, fighter.Player, target).ConfigureAwait(false))
            {
                await Task.Delay(100).ConfigureAwait(false);
            }
        }

        Assert.That((context.State, context.Occupation), Is.EqualTo((CrywolfState.End, CrywolfOccupationState.Peace)));
        ToClient.CrywolfPersonalRank rank = (await fighter.Client.WaitForAsync("BD07").ConfigureAwait(false)).AsMemory();
        Assert.That(rank.Rank, Is.GreaterThanOrEqualTo(ToClient.CrywolfPersonalRank.CrywolfRank.A), "Balgass is worth 7,000 points.");
        rank = (await elf.Client.WaitForAsync("BD07").ConfigureAwait(false)).AsMemory();
        Assert.That(rank.Rank, Is.GreaterThanOrEqualTo(ToClient.CrywolfPersonalRank.CrywolfRank.A), "An altar is worth 6,000 points.");
        await WaitForPhaseAsync(elf.Client, () => context.State == CrywolfState.None, "The attack doesn't end.", HealAsync).ConfigureAwait(false);
        await WaitForPhaseAsync(elf.Client, () => map.GetObjects().OfType<NonPlayerCharacter>().Any(x => x.Definition.Number == CommonWerewolf), "The usual monsters don't come back.", HealAsync).ConfigureAwait(false);
        Assert.That((context.HasBattleResult, context.IsBenefitActive, CrywolfPlugIn.GetChaosRateBenefit(game)), Is.EqualTo((true, true, (byte)5)));

        Monster? FindBalgass() => map.GetObjects().OfType<Monster>().FirstOrDefault(x => x.IsAlive && x.Definition.Number == Balgass);

        Task HealAsync()
        {
            foreach (var player in new[] { elf.Player, fighter.Player })
            {
                Assert.That(player.IsAlive, Is.True, "The character died in the event.");
                player.Attributes![Stats.CurrentHealth] = player.Attributes[Stats.MaximumHealth];
            }

            return Task.CompletedTask;
        }
    }

    /// <summary>The course stays, but every step is short.</summary>
    private static void Start(IGameContext game)
    {
        var plugIn = game.PlugInManager.GetActivePlugInsOf<IPeriodicTaskPlugIn>().OfType<CrywolfPlugIn>().Single();
        var settings = plugIn.Configuration!;
        (settings.Notify1Duration, settings.Notify2Duration, settings.ReadyDuration) = (TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(20));
        (settings.StatueAttackDelay, settings.BalgassAppearanceDelay) = (TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(15));
        plugIn.ForceStart();
    }
}
