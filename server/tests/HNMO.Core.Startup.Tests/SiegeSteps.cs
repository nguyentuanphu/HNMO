// <copyright file="SiegeSteps.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup.Tests;

using HNMO.DataModel;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.CastleSiege;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Views.CastleSiege;
using HNMO.Network.Packets.ClientToServer;
using HNMO.Pathfinding;
using static HNMO.Startup.Tests.EventSteps;
using static HNMO.Startup.Tests.JourneySteps;
using ToClient = HNMO.Network.Packets.ServerToClient;

/// <summary>What the members of a guild do to take the castle.</summary>
/// <param name="members">The three clients with their players, the guild master first.</param>
/// <param name="guildName">The name of the guild.</param>
internal sealed class SiegeSteps((TestClient Client, Player Player)[] members, string guildName)
{
    private const short Castle = 30;
    private const int GateReach = 2;
    private static readonly TimeSpan CrownTime = TimeSpan.FromSeconds(5);
    private readonly TestClient _client = members[0].Client;
    private readonly Player _master = members[0].Player;

    private IGameContext Game => this._master.GameContext;

    private CastleSiegeContext Siege => CastleSiegePlugIn.GetContext(this.Game)!;

    /// <summary>The guild master registers the guild and a sign of lord. That's only possible at the right time and with enough members.</summary>
    /// <returns>The task.</returns>
    public async Task RegisterAsync()
    {
        await this.WaitAsync(() => CastleSiegePlugIn.GetContext(this.Game) is { IsReady: true }, "There is no siege.").ConfigureAwait(false);
        var settings = this.Siege.Configuration!;
        var guardsman = new NonPlayerCharacter(
            new HNMO.Persistence.BasicModel.MonsterSpawnArea(),
            new HNMO.Persistence.BasicModel.MonsterDefinition { Id = Guid.NewGuid(), NpcWindow = NpcWindow.CastleSiegeGuardsman, Number = 224, Designation = "Guard" },
            this._master.CurrentMap!)
        {
            Position = this._master.Position,
        };
        await new HNMO.GameLogic.PlayerActions.TalkNpcAction().TalkToNpcAsync(this._master, guardsman).ConfigureAwait(false);
        await this.ForceAsync(CastleSiegeState.Idle2).ConfigureAwait(false);
        Assert.That(await this.AskAsync().ConfigureAwait(false), Is.EqualTo(CastleSiegeRegistrationResult.NotRegistrationPeriod));
        await this.ForceAsync(CastleSiegeState.RegisterGuild).ConfigureAwait(false);
        Assert.That(await this.AskAsync().ConfigureAwait(false), Is.EqualTo(CastleSiegeRegistrationResult.NotEnoughMembers));
        settings.RegisterMinMembers = members.Length;
        Assert.That(await this.AskAsync().ConfigureAwait(false), Is.EqualTo(CastleSiegeRegistrationResult.Success));
        Assert.That(await this.AskAsync().ConfigureAwait(false), Is.EqualTo(CastleSiegeRegistrationResult.AlreadyRegistered));

        await this.ForceAsync(CastleSiegeState.RegisterMark).ConfigureAwait(false);
        await EmptyBagAsync(this._master).ConfigureAwait(false);
        var sign = this._master.PersistenceContext.CreateNew<Item>();
        (sign.Definition, sign.Level, sign.Durability) = (settings.SignOfLordItemDefinition, (byte)settings.SignOfLordItemLevel, 1);
        Assert.That(await this._master.Inventory!.AddItemAsync(sign).ConfigureAwait(false), Is.True);
        var slot = (byte)(sign.ItemSlot - InventoryConstants.LastEquippableItemSlotIndex - 1);
        await this._client.Connection.SendCastleSiegeMarkRegistrationAsync(slot).ConfigureAwait(false);
        ToClient.CastleSiegeMarkRegistrationResponse answer = (await this._client.WaitForAsync("B204").ConfigureAwait(false)).AsMemory();
        Assert.That((answer.Result, answer.GuildName, answer.GuildMarkCount), Is.EqualTo(((byte)1, guildName, 1u)));
        Assert.That(this._master.Inventory.Items, Has.No.Member(sign), "The sign is used up.");
    }

    /// <summary>The guild breaks the gates, holds both switches and the crown, and owns the castle.</summary>
    /// <returns>The task.</returns>
    public async Task ConquerAsync()
    {
        await this.ForceAsync(CastleSiegeState.Notify).ConfigureAwait(false);
        await this.WaitAsync(() => this.Siege.Guilds.Select(x => (x.GuildName, x.Side)).SequenceEqual([(guildName, CastleSiegeJoinSide.Attack1)]), "The guild isn't chosen.").ConfigureAwait(false);
        foreach (var (client, player) in members)
        {
            await this.GoToCastleAsync(client, player).ConfigureAwait(false);
        }

        await this.ForceAsync(CastleSiegeState.Ready).ConfigureAwait(false);
        var battle = this.Siege.Battle;
        await this.WaitAsync(() => battle.Npcs.OfType<CastleSiegeGate>().Any(), "The castle has no gates.").ConfigureAwait(false);
        var gateCount = battle.Npcs.OfType<CastleSiegeGate>().Count();
        await this.ForceAsync(CastleSiegeState.Start).ConfigureAwait(false);

        // The siege moves everybody to the place of the own side when it begins.
        foreach (var (client, player) in members)
        {
            await client.WaitForAsync("1C").ConfigureAwait(false);
            await ArriveAsync(client, player, Castle).ConfigureAwait(false);
        }

        await this.WaitAsync(() => battle.IsRunning && members.All(x => battle.GetSide(x.Player) == CastleSiegeJoinSide.Attack1), "The guild doesn't attack.").ConfigureAwait(false);
        this.Siege.Configuration!.CrownHoldTimeSeconds = (int)CrownTime.TotalSeconds;

        // All three go the same way. The last one finds the gates open.
        short[] places = [CastleSiegeBattle.CrownNumber, CastleSiegeBattle.FirstSwitchNumber, CastleSiegeBattle.SecondSwitchNumber];
        foreach (var (member, number) in members.Zip(places))
        {
            await this.GoToAsync(member.Client, member.Player, battle.Npcs.Single(x => x.Definition.Number == number).Position).ConfigureAwait(false);
        }

        Assert.That(battle.Npcs.OfType<CastleSiegeGate>().Count(), Is.LessThan(gateCount), "Nobody had to break a gate.");
        await this.WaitAsync(() => this.Siege.OwnerGuildId is not null, "Nobody owns the castle.").ConfigureAwait(false);
        Assert.That(this.Siege.Guilds.Select(x => (x.GuildName, x.Side)), Is.EqualTo(new[] { (guildName, CastleSiegeJoinSide.Defense) }));
        await this.WaitAsync(() => battle.GetSide(this._master) == CastleSiegeJoinSide.Defense, "The new owner doesn't defend the castle.").ConfigureAwait(false);
        await this.ForceAsync(CastleSiegeState.End).ConfigureAwait(false);
        await CheckOwnerAsync(this._client, guildName, this._master.Name).ConfigureAwait(false);
    }

    /// <summary>Asks how the siege stands.</summary>
    /// <param name="client">The client.</param>
    /// <param name="guildName">The guild which has to own the castle.</param>
    /// <param name="masterName">Its master.</param>
    /// <returns>The task.</returns>
    public static async Task CheckOwnerAsync(TestClient client, string guildName, string masterName)
    {
        await client.Connection.SendCastleSiegeStatusRequestAsync().ConfigureAwait(false);
        ToClient.CastleSiegeStatusResponse status = (await client.WaitForAsync("B200").ConfigureAwait(false)).AsMemory();
        Assert.That((status.GuildName, status.GuildMasterName), Is.EqualTo((guildName, masterName)));
    }

    private async Task GoToCastleAsync(TestClient client, Player player)
    {
        var maps = this.Game.Configuration.Maps;
        var (start, gate) = maps.Where(x => x.Number != Castle).SelectMany(x => x.EnterGates.Select(y => (Map: x, Gate: y)))
            .First(x => x.Gate.TargetGate?.Map?.Number == Castle && this.Game.Configuration.WarpList.Any(w => w.Gate?.Map == x.Map));
        var warp = this.Game.Configuration.WarpList.First(x => x.Gate?.Map == start);
        await client.Connection.SendWarpCommandRequestAsync(0, (ushort)warp.Index).ConfigureAwait(false);
        await client.WaitForAsync("1C").ConfigureAwait(false);
        await ArriveAsync(client, player, start.Number).ConfigureAwait(false);
        await EnterGateAsync(client, player, gate, this.PingAsync).ConfigureAwait(false);
        Assert.That(player.CurrentMap!.Definition.Number, Is.EqualTo(Castle));
    }

    /// <summary>Goes to a place of the castle. It breaks the gates on its way and goes through the door to the crown.</summary>
    private async Task GoToAsync(TestClient client, Player player, Point target)
    {
        while (GetDistance(player.Position, target) > 1)
        {
            await this.PingAsync().ConfigureAwait(false);
            Assert.That(player.IsAlive, Is.True, "The attacker died.");
            if (await ApproachAsync(client, player, target).ConfigureAwait(false))
            {
                continue;
            }

            var door = player.CurrentMap!.Definition.EnterGates.Where(x => x.TargetGate!.Map!.Number == Castle).MinBy(x => GetDistance(new(x.TargetGate!.X1, x.TargetGate.Y1), target))!;
            if (FindWay(player, GetMiddle(door)) is { Count: > 0 })
            {
                await EnterGateAsync(client, player, door, this.PingAsync).ConfigureAwait(false);
                continue;
            }

            var gates = this.Siege.Battle.Npcs.OfType<CastleSiegeGate>().Where(x => x.IsAlive).OrderBy(x => GetDistance(x.Position, player.Position)).ToList();
            var gate = gates.FirstOrDefault(x => GetDistance(x.Position, player.Position) <= GateReach);
            if (gate is not null)
            {
                await HitAsync(client, player, gate).ConfigureAwait(false);
                continue;
            }

            Assert.That(await this.GoToGateAsync(client, player, gates).ConfigureAwait(false), Is.True, () => $"There is no way from {player.Position} to {target}.");
        }
    }

    private async Task<bool> GoToGateAsync(TestClient client, Player player, IEnumerable<CastleSiegeGate> gates)
    {
        foreach (var gate in gates)
        {
            var places = from x in Enumerable.Range(gate.Position.X - GateReach, (2 * GateReach) + 1)
                         from y in Enumerable.Range(gate.Position.Y - GateReach, (2 * GateReach) + 1)
                         where player.CurrentMap!.Terrain.WalkMap[x, y]
                         select new Point((byte)x, (byte)y);
            if (places.Select(x => (Point?)x).FirstOrDefault(x => FindWay(player, x!.Value) is { Count: > 0 }) is { } place)
            {
                await WalkAsync(client, player, place, true, true).ConfigureAwait(false);
                return true;
            }
        }

        return false;
    }

    private async Task<CastleSiegeRegistrationResult> AskAsync()
    {
        await this._client.Connection.SendCastleSiegeRegistrationRequestAsync().ConfigureAwait(false);
        ToClient.CastleSiegeRegistrationResponse answer = (await this._client.WaitForAsync("B201").ConfigureAwait(false)).AsMemory();
        return (CastleSiegeRegistrationResult)answer.Result;
    }

    private async Task ForceAsync(CastleSiegeState state)
    {
        Assert.That(new CastleSiegeAdministration().ForceState(this.Game, state).IsSuccess, Is.True);
        await this.WaitAsync(() => this.Siege.State == state, $"The state {state} doesn't begin.").ConfigureAwait(false);
    }

    private Task WaitAsync(Func<bool> condition, string message) => WaitForPhaseAsync(this._client, condition, message, this.PingAsync);

    private async Task PingAsync()
    {
        foreach (var (client, _) in members)
        {
            await client.PingAsync().ConfigureAwait(false);
        }
    }
}
