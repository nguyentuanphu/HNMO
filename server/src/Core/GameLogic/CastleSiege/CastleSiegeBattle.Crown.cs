// <copyright file="CastleSiegeBattle.Crown.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CastleSiege;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Views.CastleSiege;

/// <content>The switches and the crown.</content>
/// <remarks>Everybody takes them by standing there. The three places are far from each other, so nobody can hold two of them.</remarks>
public sealed partial class CastleSiegeBattle
{
    /// <summary>The number of the crown.</summary>
    public const short CrownNumber = 216;

    /// <summary>The number of the first switch.</summary>
    public const short FirstSwitchNumber = 217;

    /// <summary>The number of the second switch.</summary>
    public const short SecondSwitchNumber = 218;

    private const int StandingRange = 1;
    private readonly CastleSiegeCrown _crown = new();
    private readonly Player?[] _switchUsers = new Player?[2];
    private readonly CastleSiegeSwitchInfo?[] _shownSwitches = new CastleSiegeSwitchInfo?[2];
    private bool _isCrownAvailable;
    private Player? _crownUser;
    private bool _isCrownHeld;

    /// <summary>Gets the time for which the crown was held so far.</summary>
    public TimeSpan CrownTime => this._crown.AccumulatedTime;

    private NonPlayerCharacter? FindPlaced(short number) => this._placed.FirstOrDefault(x => x.Number == number)?.Npc;

    /// <summary>Gets the attacking side which holds both switches.</summary>
    private CastleSiegeJoinSide GetSwitchSide()
        => this._switchUsers is [{ } first, { } second] && this.GetSide(first) is var side && IsAttacker(side) && this.GetSide(second) == side ? side : CastleSiegeJoinSide.None;

    /// <summary>Finds who stands at the crown or a switch. The one who has it keeps it; otherwise the lowest number on the map counts.</summary>
    private Player? FindUser(Player? present, short number, Predicate<CastleSiegeJoinSide> canUse)
    {
        if (this.FindPlaced(number) is not { } place)
        {
            return null;
        }

        bool IsUser(Player player) => player.IsAlive && player.CurrentMap == this._map && canUse(this.GetSide(player)) && Skills.SkillUse.IsNear(player.Position, place.Position, StandingRange);
        return present is not null && IsUser(present) ? present : this._members.Keys.Where(IsUser).MinBy(x => x.Id);
    }

    /// <summary>Goes on with the crown. The time only counts while its user and those of both switches are on the same side.</summary>
    private async ValueTask UpdateCrownAsync(TimeSpan elapsed)
    {
        for (var i = 0; i < this._switchUsers.Length; i++)
        {
            this._switchUsers[i] = this.FindUser(this._switchUsers[i], (short)(FirstSwitchNumber + i), x => x != CastleSiegeJoinSide.None);
        }

        var (side, before) = (this.GetSwitchSide(), this._crownUser);
        this._crownUser = this.FindUser(before, CrownNumber, IsAttacker);
        var canHold = this._crownUser is not null && side != CastleSiegeJoinSide.None && this.GetSide(this._crownUser) == side;
        if (this._isCrownHeld && before is not null && (!canHold || before != this._crownUser))
        {
            this.InterruptCrown(before);
        }

        if (canHold && this._crownUser is { } user)
        {
            var isTaken = this._isCrownHeld && this._crown.Hold(elapsed, this.Settings.CrownHoldTimeSeconds);
            this._isCrownHeld = true;
            if (isTaken)
            {
                await this.CaptureAsync(user, side).ConfigureAwait(false);
                return;
            }

            this.ShowCrownAccess(user, CastleSiegeCrownAccessState.Attempt);
        }

        this.ShowSwitches();
    }

    private void InterruptCrown(Player user)
    {
        this._isCrownHeld = false;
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
        this._isCrownHeld = false;
        await this.DestroyLifeStonesAsync().ConfigureAwait(false);
        await this.RefreshMembersAsync(this._map!).ConfigureAwait(false);

        // Who is moved isn't on the map again before its client is ready.
        var players = this.GetPlayers();
        await this.MoveToStartAsync(IsAttacker).ConfigureAwait(false);
        this.ClearCrown();
        this._crown.Reset();
        await this.ShowOwnerAsync(players).ConfigureAwait(false);
    }

    private void ClearCrown()
    {
        if (this._isCrownHeld && this._crownUser is { } user)
        {
            this.InterruptCrown(user);
        }

        this._crownUser = null;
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
