// <copyright file="CastleSiegeBattle.Equipment.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CastleSiege;

using System.Collections.Concurrent;
using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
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
        (Stats.CurrentShield, Stats.MaximumShield),
        (Stats.CurrentAbility, Stats.MaximumAbility),
    ];

    private readonly ConcurrentDictionary<Guid, CastleSiegeLifeStone> _lifeStones = new();
    private readonly ConcurrentDictionary<NonPlayerCharacter, bool> _busyMachines = new();

    /// <summary>Opens the dialog of a lever.</summary>
    /// <param name="player">The player.</param>
    /// <param name="lever">The lever.</param>
    /// <remarks>Unconfirmed: a lever moves the gate with the same instance number, and every defender can use it.</remarks>
    public void OpenLever(Player player, NonPlayerCharacter lever)
    {
        if (this._placed.FirstOrDefault(x => x.Npc == lever) is not { } placed)
        {
            return;
        }

        var gate = this.FindGate(placed.InstanceId);
        var result = this.GetSide(player) != CastleSiegeJoinSide.Defense ? CastleSiegeNpcOperationResult.NotAuthorized
            : gate is null ? CastleSiegeNpcOperationResult.NpcNotFound
            : CastleSiegeNpcOperationResult.Success;
        player.Show<ICastleSiegeNpcOperationResultPlugIn>(x => x.ShowGateInterfaceAsync(result, gate?.Id ?? 0));
    }

    /// <summary>Opens or closes a gate. The player must stand at its lever.</summary>
    /// <param name="player">The player.</param>
    /// <param name="gateId">The number of the gate on the map.</param>
    /// <param name="isOpen">If set to <c>true</c>, it opens.</param>
    /// <returns>The task.</returns>
    public ValueTask OperateGateAsync(Player player, ushort gateId, bool isOpen) => this.TakeTurnAsync(() =>
    {
        if (!this._placed.Any(x => x.Npc.Definition.Number == LeverNumber && this.IsNear(player, x.Npc) && (this.FindGate(x.InstanceId)?.Id ?? gateId) == gateId))
        {
            return default;
        }

        var gate = this.Gates.FirstOrDefault(x => x.Id == gateId);
        var result = this.GetSide(player) != CastleSiegeJoinSide.Defense || this._siege.State is not (CastleSiegeState.Ready or CastleSiegeState.Start) ? CastleSiegeNpcOperationResult.NotAuthorized
            : gate is null ? CastleSiegeNpcOperationResult.NpcNotFound
            : CastleSiegeNpcOperationResult.Success;
        if (result == CastleSiegeNpcOperationResult.Success && gate!.IsOpen != isOpen)
        {
            gate.IsOpen = isOpen;
            this.Block(gate, !isOpen);
            this.ShowOnMap(x => ShowGate(x, gate, isOpen));
        }

        player.Show<ICastleSiegeNpcOperationResultPlugIn>(x => x.ShowGateOperationResultAsync(result, isOpen, gateId));
        return default;
    });

    /// <summary>Opens the dialog of a machine.</summary>
    /// <param name="player">The player.</param>
    /// <param name="machine">The machine.</param>
    public void OpenMachine(Player player, NonPlayerCharacter machine)
    {
        var isAllowed = this.CanUseMachine(player, machine);
        player.Show<ICastleSiegeMachineInterfacePlugIn>(x => x.ShowMachineInterfaceAsync(isAllowed, GetMachineType(machine), machine.Id));
    }

    /// <summary>Fires with a machine.</summary>
    /// <param name="player">The player.</param>
    /// <param name="machineId">The number of the machine on the map.</param>
    /// <param name="zoneNumber">The number of the zone, which begins at one.</param>
    public void Fire(Player player, ushort machineId, byte zoneNumber)
    {
        if (this._placed.FirstOrDefault(x => x.Npc.Id == machineId && x.Npc.Definition.Number is AttackMachineNumber or DefenseMachineNumber)?.Npc is not { } machine || this._map is not { } map)
        {
            return;
        }

        var type = GetMachineType(machine);
        var zones = type == CastleSiegeMachineType.Attack ? this.Settings.AttackMachineZones : this.Settings.DefenseMachineZones;
        if (zoneNumber == 0
            || zones.ElementAtOrDefault(zoneNumber - 1) is not { } zone
            || !this.CanUseMachine(player, machine)
            || !this._busyMachines.TryAdd(machine, true))
        {
            player.Show<ICastleSiegeMachineUseResultPlugIn>(x => x.ShowMachineUseResultAsync(false, machineId, type, default));
            return;
        }

        var target = new Point((byte)Rand.NextInt(zone.X1, zone.X2 + 1), (byte)Rand.NextInt(zone.Y1, zone.Y2 + 1));
        player.Show<ICastleSiegeMachineUseResultPlugIn>(x => x.ShowMachineUseResultAsync(true, machineId, type, target));
        foreach (var observer in map.GetAttackablesInRange(target, ShotNoticeRange).OfType<Player>())
        {
            observer.Show<ICastleSiegeMachineRegionNotifyPlugIn>(x => x.ShowMachineRegionAsync(type, target));
        }

        // The time begins before the method returns.
        var time = this.Clock.Delay(ShotTime);
        _ = player.RunLoggedAsync(() => this.HitAsync(player, machine, map, target, time));
    }

    /// <summary>Sets up a life stone at the place of a player.</summary>
    /// <param name="player">The player.</param>
    /// <returns><c>true</c> if it stands.</returns>
    /// <remarks>Unconfirmed: a second one is refused, and so is one in a safezone.</remarks>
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
                || this._members.GetValueOrDefault(player) is not { Side: not CastleSiegeJoinSide.None, Member: { } member } fighter
                || !IsOfficer(fighter)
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

    private CastleSiegeGate? FindGate(byte instanceId) => this._placed.FirstOrDefault(x => x.InstanceId == instanceId && x.Npc is CastleSiegeGate { IsAlive: true })?.Npc as CastleSiegeGate;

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
            if (victim != player && victim.IsAlive && !victim.IsInSafezone && this._gameContext.SkillRules.IsHostile(player, victim))
            {
                await player.AttackAsync(victim).ConfigureAwait(false);
            }
        }
    }

    private void UpdateLifeStones(DateTime now)
    {
        foreach (var stone in this._lifeStones.Values.Where(x => x.IsAlive))
        {
            if (stone.Build(now))
            {
                this.ShowOnMap(x => x.Show<ICastleSiegeLifeStoneStatePlugIn>(p => p.ShowLifeStoneBuildTimeAsync(stone.Id, stone.BuildTime)));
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
