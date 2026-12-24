// <copyright file="CastleSiegeBattle.Equipment.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CastleSiege;

using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Combat;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Views.CastleSiege;
using HNMO.Pathfinding;

/// <content>What the players use in the battle: levers, machines and life stones.</content>
public sealed partial class CastleSiegeBattle
{
    /// <summary>The number of the levers.</summary>
    public const short LeverNumber = 219;

    /// <summary>The number of the machines of the attackers.</summary>
    public const short AttackMachineNumber = 221;

    /// <summary>The number of the machines of the defenders.</summary>
    public const short DefenseMachineNumber = 222;

    private const short LifeStoneNumber = 278;
    private const int HealRange = 3;
    private const int HealPercent = 1;
    private const int ShotNoticeRange = 6;
    private const int ShotRange = 3;
    private static readonly TimeSpan ShotTime = TimeSpan.FromMilliseconds(1500);

    private static readonly (AttributeDefinition Current, AttributeDefinition Maximum)[] HealedValues =
    [
        (Stats.CurrentHealth, Stats.MaximumHealth),
        (Stats.CurrentMana, Stats.MaximumMana),
        (Stats.CurrentAbility, Stats.MaximumAbility),
    ];

    private readonly ConcurrentDictionary<Guid, CastleSiegeLifeStone> _lifeStones = new();
    private readonly ConcurrentDictionary<NonPlayerCharacter, bool> _busyMachines = new();
    private readonly ConditionalWeakTable<NonPlayerCharacter, Player> _operators = [];

    /// <summary>Determines whether an NPC is a lever of the gates.</summary>
    /// <param name="npc">The NPC.</param>
    /// <returns><c>true</c> if it is.</returns>
    public bool IsLever(NonPlayerCharacter npc) => npc is CastleSiegeNpc { Runtime.Number: LeverNumber };

    /// <summary>Determines whether an NPC is a siege machine.</summary>
    /// <param name="npc">The NPC.</param>
    /// <returns><c>true</c> if it is.</returns>
    public bool IsMachine(NonPlayerCharacter npc) => npc is CastleSiegeNpc siegeNpc && IsMachine(siegeNpc.Runtime.Number);

    /// <summary>Opens the dialog of a lever. It moves the gate with the same instance number.</summary>
    /// <param name="player">The player.</param>
    /// <param name="lever">The lever.</param>
    /// <returns><c>true</c> if the dialog is open now.</returns>
    public async ValueTask<bool> TryOpenLeverAsync(Player player, NonPlayerCharacter lever)
    {
        var gate = this.FindGateOf(lever);
        var result = !this.IsStanding || this._map is null ? CastleSiegeNpcOperationResult.Failed
            : !await this.CanUseLeversAsync(player).ConfigureAwait(false) ? CastleSiegeNpcOperationResult.NotAuthorized
            : gate is null ? CastleSiegeNpcOperationResult.Failed
            : CastleSiegeNpcOperationResult.Success;
        player.Show<ICastleSiegeNpcOperationResultPlugIn>(x => x.ShowGateInterfaceAsync(result, gate?.Id ?? 0));
        return result == CastleSiegeNpcOperationResult.Success;
    }

    /// <summary>Opens or closes a gate. The dialog of its lever must be open.</summary>
    /// <param name="player">The player.</param>
    /// <param name="gateId">The number of the gate on the map, or its instance number.</param>
    /// <param name="isOpen">If set to <c>true</c>, it opens.</param>
    /// <returns>The task.</returns>
    public ValueTask OperateGateAsync(Player player, ushort gateId, bool isOpen) => this.TakeTurnAsync(async () =>
    {
        var (result, isShownOpen) = (CastleSiegeNpcOperationResult.Failed, isOpen);
        if (this.IsStanding && this._map is not null)
        {
            var gate = this.Gates.FirstOrDefault(x => x.Id == gateId) ?? this.Gates.FirstOrDefault(x => x.Runtime.Definition.InstanceId == gateId);
            if (!await this.CanUseLeversAsync(player).ConfigureAwait(false))
            {
                result = CastleSiegeNpcOperationResult.NotAuthorized;
            }
            else if (gate is not null && (player.OpenedNpc is not { } lever || this.FindGateOf(lever) != gate))
            {
                isShownOpen = gate.IsOpen;
            }
            else if (gate is not null)
            {
                result = CastleSiegeNpcOperationResult.Success;
                if (gate.IsOpen != isOpen)
                {
                    gate.IsOpen = isOpen;
                    this.Block(gate, !isOpen);
                    this.ShowOnMap(x => ShowGate(x, gate, isOpen));
                }
            }
        }

        player.Show<ICastleSiegeNpcOperationResultPlugIn>(x => x.ShowGateOperationResultAsync(result, isShownOpen, gateId));
    });

    /// <summary>Opens the dialog of a machine. Only one player at a time can operate it.</summary>
    /// <param name="player">The player.</param>
    /// <param name="machine">The machine.</param>
    /// <returns><c>true</c> if the dialog is open now.</returns>
    public bool TryOpenMachine(Player player, NonPlayerCharacter machine)
    {
        var isOperator = this.CanUseMachine(player, machine) && this.TryTakeMachine(player, machine);
        player.Show<ICastleSiegeMachineInterfacePlugIn>(x => x.ShowMachineInterfaceAsync(isOperator, GetMachineType(machine), machine.Id));
        return isOperator;
    }

    /// <summary>Fires with a machine.</summary>
    /// <param name="player">The player.</param>
    /// <param name="machineId">The number of the machine on the map.</param>
    /// <param name="zoneNumber">The number of the zone, which begins at one.</param>
    /// <returns>The task.</returns>
    public async ValueTask FireAsync(Player player, ushort machineId, byte zoneNumber)
    {
        if (this._placed.FirstOrDefault(x => IsMachine(x.Number) && x.Npc?.Id == machineId)?.Npc is not { } machine || this._map is not { } map)
        {
            return;
        }

        var type = GetMachineType(machine);
        var zones = type == CastleSiegeMachineType.Attack ? this.Settings.AttackMachineZones : this.Settings.DefenseMachineZones;
        if (zoneNumber == 0
            || zones.ElementAtOrDefault(zoneNumber - 1) is not { } zone
            || player.OpenedNpc != machine
            || !this._operators.TryGetValue(machine, out var machineOperator)
            || machineOperator != player
            || !this.CanUseMachine(player, machine)
            || !this._busyMachines.TryAdd(machine, true))
        {
            player.Show<ICastleSiegeMachineUseResultPlugIn>(x => x.ShowMachineUseResultAsync(false, machineId, type, default));
            return;
        }

        // The time begins before anything is shown.
        var target = new Point((byte)Rand.NextInt(zone.X1, zone.X2 + 1), (byte)Rand.NextInt(zone.Y1, zone.Y2 + 1));
        var time = this.Clock.Delay(ShotTime);
        _ = player.RunLoggedAsync(() => this.HitAsync(player, machine, map, target, time));
        await map.NotifyAsync(machine, x => x.ShowAsync<ICastleSiegeMachineUseResultPlugIn>(p => p.ShowMachineUseResultAsync(true, machineId, type, target))).ConfigureAwait(false);
        foreach (var observer in map.GetAttackablesInRange(target, ShotNoticeRange).OfType<Player>())
        {
            observer.Show<ICastleSiegeMachineRegionNotifyPlugIn>(x => x.ShowMachineRegionAsync(type, target));
        }
    }

    /// <summary>Sets up a life stone at the place of a player.</summary>
    /// <param name="player">The player.</param>
    /// <returns><c>true</c> if it stands.</returns>
    /// <remarks>A second one of the same guild is refused.</remarks>
    public async ValueTask<bool> SetUpLifeStoneAsync(Player player)
    {
        var result = false;
        await this.TakeTurnAsync(async () =>
        {
            if (!this._isRunning
                || !this._siege.IsEventRunning
                || this._map is not { } map
                || player.CurrentMap != map
                || !player.IsAlive
                || map.Terrain.IsSafe(player.Position)
                || !map.Terrain.WalkMap[player.Position.X, player.Position.Y]
                || map.GetObjects().OfType<NonPlayerCharacter>().Any(x => x is not IAttackable { IsAlive: false } && x.Position == player.Position)
                || this._members.GetValueOrDefault(player) is not { Side: not CastleSiegeJoinSide.None, Member: { } member } fighter
                || this._gameContext.Configuration.Monsters.FirstOrDefault(x => x.Number == LifeStoneNumber) is not { } definition)
            {
                return;
            }

            var stone = new CastleSiegeLifeStone(this, player.Position, definition, map, member.GuildId, fighter.Side);
            result = this._lifeStones.TryAdd(member.GuildId, stone);
            if (result)
            {
                await stone.SpawnAsync().ConfigureAwait(false);
            }
        }).ConfigureAwait(false);
        return result;
    }

    private static CastleSiegeMachineType GetMachineType(NonPlayerCharacter machine) => machine.Definition.Number == AttackMachineNumber ? CastleSiegeMachineType.Attack : CastleSiegeMachineType.Defense;

    private CastleSiegeGate? FindGateOf(NonPlayerCharacter lever)
        => lever is CastleSiegeNpc { Runtime: { Number: LeverNumber, Definition.InstanceId: var instance } } ? this.Gates.FirstOrDefault(x => x.Runtime.Definition.InstanceId == instance) : null;

    /// <summary>Determines whether a player can move gates. In the battle these are the defenders, otherwise the guild of the castle and its alliance.</summary>
    private async ValueTask<bool> CanUseLeversAsync(Player player)
        => this._siege.IsEventRunning
            ? this.GetSide(player) == CastleSiegeJoinSide.Defense
            : player.GuildStatus is not null && await this._siege.IsOfOwnerAllianceAsync(player).ConfigureAwait(false);

    /// <summary>Makes a player the operator of a machine, unless somebody else is there.</summary>
    private bool TryTakeMachine(Player player, NonPlayerCharacter machine)
    {
        lock (this._operators)
        {
            if (this._operators.TryGetValue(machine, out var other) && other != player && other.IsAlive && other.CurrentMap == machine.CurrentMap && other.OpenedNpc == machine)
            {
                return false;
            }

            this._operators.AddOrUpdate(machine, player);
            return true;
        }
    }

    private bool CanUseMachine(Player player, NonPlayerCharacter machine)
        => this.IsRunning
            && this.IsNear(player, machine)
            && this.GetSide(player) is var side
            && (GetMachineType(machine) == CastleSiegeMachineType.Attack ? IsAttacker(side) : side == CastleSiegeJoinSide.Defense);

    private async ValueTask HitAsync(Player player, NonPlayerCharacter machine, GameMap map, Point target, Task time)
    {
#pragma warning disable VSTHRD003 // It's a time of the clock, which doesn't need any thread.
        await time.ConfigureAwait(false);
#pragma warning restore VSTHRD003
        this._busyMachines.TryRemove(machine, out _);
        if (!this.IsRunning || this._map != map)
        {
            return;
        }

        foreach (var victim in map.GetAttackablesInRange(target, ShotRange))
        {
            if (victim != player && victim.IsAlive && !victim.IsInSafezone && this.GetSide(victim) != this.GetSide(player) && PlayerFights.AreAllowed(player, victim))
            {
                await player.AttackAsync(victim).ConfigureAwait(false);
            }
        }
    }

    private async ValueTask UpdateLifeStonesAsync(DateTime now)
    {
        foreach (var stone in this._lifeStones.Values.Where(x => x.IsAlive))
        {
            if (stone.Build(now))
            {
                var step = stone.BuildTime;
                await stone.CurrentMap.NotifyAsync(stone, x => x.ShowAsync<ICastleSiegeLifeStoneStatePlugIn>(p => p.ShowLifeStoneBuildTimeAsync(stone.Id, step))).ConfigureAwait(false);
            }

            if (stone.IsActive)
            {
                foreach (var player in this._members.Keys.Where(x => stone.IsOnSideOf(x) && Skills.SkillUse.IsNear(x.Position, stone.Position, HealRange)))
                {
                    this.Heal(player);
                }
            }
        }
    }

    private void Heal(Player player)
    {
        if (player.CurrentMap != this._map || player.Attributes is not { } attributes)
        {
            return;
        }

        foreach (var (current, maximum) in HealedValues)
        {
            player.Recover(current, maximum, Math.Floor((double)attributes[maximum] * HealPercent / 100));
        }
    }

    /// <summary>Takes all life stones away. They leave nothing behind.</summary>
    private async ValueTask DestroyLifeStonesAsync()
    {
        foreach (var (guild, stone) in this._lifeStones)
        {
            this._lifeStones.TryRemove(guild, out _);
            stone.Dispose();
            await stone.CurrentMap.RemoveAsync(stone).ConfigureAwait(false);
        }
    }
}
