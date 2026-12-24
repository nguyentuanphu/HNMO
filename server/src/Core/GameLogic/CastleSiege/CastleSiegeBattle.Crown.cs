// <copyright file="CastleSiegeBattle.Crown.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CastleSiege;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Views.CastleSiege;
using HNMO.Interfaces;

/// <content>The switches and the crown.</content>
/// <remarks>
/// Unconfirmed: a player takes a switch or the crown by talking to it and keeps it by staying near; only the master of an attacking guild
/// can take the crown; nobody can hold two of the three at once; the statues don't protect the crown.
/// </remarks>
public sealed partial class CastleSiegeBattle
{
    /// <summary>The number of the crown.</summary>
    public const short CrownNumber = 216;

    /// <summary>The number of the first switch.</summary>
    public const short FirstSwitchNumber = 217;

    /// <summary>The number of the second switch.</summary>
    public const short SecondSwitchNumber = 218;

    private readonly CastleSiegeCrown _crown = new();
    private readonly Player?[] _switchUsers = new Player?[2];
    private readonly CastleSiegeSwitchInfo?[] _shownSwitches = new CastleSiegeSwitchInfo?[2];
    private bool _isCrownAvailable;
    private Player? _crownUser;

    /// <summary>Gets the time for which the crown was held so far.</summary>
    public TimeSpan CrownTime => this._crown.AccumulatedTime;

    /// <summary>Lets a player use the crown or a switch.</summary>
    /// <param name="player">The player.</param>
    /// <param name="npc">The crown or the switch.</param>
    /// <returns>The task.</returns>
    public ValueTask TouchAsync(Player player, NonPlayerCharacter npc) => this.TakeTurnAsync(() =>
    {
        if (this._isRunning
            && this._siege.IsEventRunning
            && this._placed.Any(x => x.Npc == npc)
            && IsAttacker(this.GetSide(player))
            && this.IsNear(player, npc)
            && player != this._crownUser
            && !this._switchUsers.Contains(player))
        {
            this.ReleaseSwitches();
            if (npc.Definition.Number == CrownNumber)
            {
                this.TryTakeCrown(player);
            }
            else
            {
                this._switchUsers[npc.Definition.Number - FirstSwitchNumber] ??= player;
            }

            this.ShowSwitches();
        }

        return default;
    });

    private void TryTakeCrown(Player player)
    {
        if (this._crownUser is null && this.GetSwitchSide() == this.GetSide(player) && this._members.GetValueOrDefault(player)?.Member?.Position == GuildPosition.GuildMaster)
        {
            this._crownUser = player;
            this.ShowCrownAccess(player, CastleSiegeCrownAccessState.Attempt);
        }
    }

    private NonPlayerCharacter? FindPlaced(short number) => this._placed.FirstOrDefault(x => x.Npc.Definition.Number == number)?.Npc;

    /// <summary>Gets the attacking side which holds both switches.</summary>
    private CastleSiegeJoinSide GetSwitchSide()
        => this._switchUsers is [{ } first, { } second] && this.GetSide(first) is var side && IsAttacker(side) && this.GetSide(second) == side ? side : CastleSiegeJoinSide.None;

    /// <summary>Frees the switches from which their players went away.</summary>
    private void ReleaseSwitches()
    {
        for (var i = 0; i < this._switchUsers.Length; i++)
        {
            if (this._switchUsers[i] is { } user && !(this.FindPlaced((short)(FirstSwitchNumber + i)) is { } place && this.IsNear(user, place) && IsAttacker(this.GetSide(user))))
            {
                this._switchUsers[i] = null;
            }
        }
    }

    private async ValueTask UpdateCrownAsync(TimeSpan elapsed)
    {
        this.ReleaseSwitches();
        var side = this.GetSwitchSide();
        if (this._crownUser is { } user)
        {
            if (side == CastleSiegeJoinSide.None || this.GetSide(user) != side || this.FindPlaced(CrownNumber) is not { } crown || !this.IsNear(user, crown))
            {
                this.InterruptCrown(user);
            }
            else if (this._crown.Hold(elapsed, this.Settings.CrownHoldTimeSeconds))
            {
                await this.CaptureAsync(user, side).ConfigureAwait(false);
            }
        }

        this.ShowSwitches();
    }

    private void InterruptCrown(Player user)
    {
        this._crownUser = null;
        this._crown.Interrupt(this.Settings.CrownHoldTimeSeconds);
        this.ShowCrownAccess(user, CastleSiegeCrownAccessState.Fail);
    }

    private async ValueTask CaptureAsync(Player user, CastleSiegeJoinSide side)
    {
        if (!await this._siege.ChangeOwnerAsync(side).ConfigureAwait(false))
        {
            this.InterruptCrown(user);
            return;
        }

        this.ShowCrownAccess(user, CastleSiegeCrownAccessState.Success);
        this._crownUser = null;
        this.ClearCrown();
        this._crown.Reset();
        var owner = this._siege.Guilds.FirstOrDefault(x => x.GuildId == this._siege.OwnerGuildId)?.GuildName ?? string.Empty;
        this.ShowOnMap(x => x.Show<ICastleSiegeOwnershipChangePlugIn>(p => p.ShowOwnershipChangeAsync(owner)));
        await this.DestroyLifeStonesAsync().ConfigureAwait(false);
        await this.RefreshMembersAsync(this._map!).ConfigureAwait(false);
        if (this.CreateGate(this.Settings.AttackRespawnArea) is { } gate)
        {
            foreach (var attacker in this._members.Where(x => IsAttacker(x.Value.Side) && x.Key.IsAlive).Select(x => x.Key).ToList())
            {
                await attacker.RunLoggedAsync(async () => await attacker.WarpToAsync(gate).ConfigureAwait(false)).ConfigureAwait(false);
            }
        }
    }

    private void ClearCrown()
    {
        if (this._crownUser is { } user)
        {
            this.InterruptCrown(user);
        }

        Array.Clear(this._switchUsers);
        this.ShowSwitches();
    }

    private void ShowCrownAccess(Player player, CastleSiegeCrownAccessState state)
    {
        var time = this._crown.AccumulatedTime;
        player.Show<ICastleSiegeCrownAccessStatePlugIn>(x => x.ShowCrownAccessStateAsync(state, time));
    }

    private CastleSiegeSwitchInfo? GetSwitchInfo(int index)
    {
        if (this.FindPlaced((short)(FirstSwitchNumber + index)) is not { } place)
        {
            return null;
        }

        return this._switchUsers[index] is { } user && this._members.GetValueOrDefault(user) is { } fighter
            ? new(place.Id, true, fighter.Side, fighter.Member?.GuildName ?? string.Empty, user.Name)
            : new(place.Id, false, CastleSiegeJoinSide.None, string.Empty, string.Empty);
    }

    /// <summary>Shows everybody what has changed.</summary>
    private void ShowSwitches()
    {
        for (var i = 0; i < this._shownSwitches.Length; i++)
        {
            if (this.GetSwitchInfo(i) is { } info && info != this._shownSwitches[i])
            {
                this._shownSwitches[i] = info;
                this.ShowOnMap(x => x.Show<ICastleSiegeSwitchInfoPlugIn>(p => p.ShowSwitchInfoAsync(info)));
            }
        }

        var isAvailable = this.GetSwitchSide() != CastleSiegeJoinSide.None;
        if (isAvailable != this._isCrownAvailable)
        {
            this._isCrownAvailable = isAvailable;
            this.ShowOnMap(x => x.Show<ICastleSiegeCrownStatePlugIn>(p => p.ShowCrownStateAsync(isAvailable)));
        }
    }

    /// <summary>Shows a player the switches and then the crown.</summary>
    private void ShowCrown(Player player)
    {
        for (var i = 0; i < this._shownSwitches.Length; i++)
        {
            if (this.GetSwitchInfo(i) is { } info)
            {
                player.Show<ICastleSiegeSwitchInfoPlugIn>(x => x.ShowSwitchInfoAsync(info));
            }
        }

        var isAvailable = this._isCrownAvailable;
        player.Show<ICastleSiegeCrownStatePlugIn>(x => x.ShowCrownStateAsync(isAvailable));
    }
}
