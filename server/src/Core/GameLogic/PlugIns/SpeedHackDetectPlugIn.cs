// <copyright file="SpeedHackDetectPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Offline;
using HNMO.GameLogic.PlugIns.SpeedChecks;
using HNMO.GameLogic.Properties;
using HNMO.Pathfinding;
using Microsoft.Extensions.Logging;

/// <summary>Finds players who walk or attack faster than they can.</summary>
/// <remarks>
/// Unconfirmed: an attack which is refused doesn't raise the score, a walk is refused when the score is too high because of its start,
/// and the reports of the clients are only logged. Missing: <c>ISpeedHackCheatCheckPlugIn</c>.
/// </remarks>
[Guid("A95A8D2F-A0C3-442E-995C-005B5C1B42D2")]
[PlugIn]
[Display(Name = nameof(PlugInResources.SpeedHackDetectPlugIn_Name), Description = nameof(PlugInResources.SpeedHackDetectPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class SpeedHackDetectPlugIn : IFeaturePlugIn, IAttackSpeedCheckPlugIn, IWalkRequestValidationPlugIn, IWalkStepPlugIn, IPingCheckPlugIn, IMovementStateResetPlugIn, ISupportCustomConfiguration<SpeedHackDetectConfiguration>, ISupportDefaultCustomConfiguration
{
    private readonly ConditionalWeakTable<Player, Observed> _players = [];

    /// <inheritdoc />
    public SpeedHackDetectConfiguration? Configuration { get; set; }

    private SpeedHackDetectConfiguration Settings => this.Configuration ??= new();

    /// <inheritdoc />
    public object CreateDefaultConfig() => new SpeedHackDetectConfiguration();

    /// <inheritdoc />
    public ValueTask IsAttackAllowedAsync(Player player, Skill? skill, CancelEventArgs args)
    {
        if (this.Observe(player) is not { } observed)
        {
            return default;
        }

        var interval = AttackTokens.GetInterval(this.Settings, player, skill);
        lock (observed)
        {
            if (observed.Attacks.TryTake(player.GameContext.Clock.UtcNow, interval, this.Settings.MaxAttackTokens))
            {
                return default;
            }
        }

        player.Logger.LogDebug("An attack with skill {Skill} came too early. There have to be {Interval} ms between two.", skill?.Number, interval);
        args.Cancel |= !this.Settings.ObserveOnly;
        return default;
    }

    /// <inheritdoc />
    public ValueTask ValidateWalkRequestAsync(Player player, Point target, ReadOnlyMemory<WalkingStep> steps, CancelEventArgs args)
    {
        if (steps.IsEmpty || this.Observe(player) is not { } observed)
        {
            return default;
        }

        var offset = steps.Span[0].From.EuclideanDistanceTo(player.Position);
        var allowed = this.Settings.MaxAllowedWalkStartOffset;
        if (offset > allowed && this.AddScore(player, observed, 1 + ((offset - allowed) / Math.Max(1, allowed)), "walk from another place"))
        {
            args.Cancel |= !this.Settings.ObserveOnly;
        }

        return default;
    }

    /// <inheritdoc />
    public void WalkStepPerformed(Player player, WalkingStep step, TimeSpan stepDelay)
    {
        if (this.Observe(player) is not { } observed)
        {
            return;
        }

        var (delay, distance) = (stepDelay.TotalMilliseconds, step.From.EuclideanDistanceTo(step.To));
        double cost;
        var budget = WalkSpeed.GetBudget(this.Settings, delay, distance);
        lock (observed)
        {
            if (player.IsInSafezone)
            {
                observed.Walk.Clear();
                return;
            }

            cost = observed.Walk.Add(player.GameContext.Clock.UtcNow, WalkSpeed.GetCost(delay, distance), WalkSpeed.GetWindow(this.Settings));
            if (cost <= budget)
            {
                return;
            }

            observed.Walk.Clear();
        }

        player.Logger.LogInformation("The last steps need {Cost} ms, but only {Budget} ms are possible.", cost, budget);
        if (this.Settings.EnforceWalkSpeed)
        {
            this.AddScore(player, observed, WalkSpeed.GetWeight(cost, budget), "walk too fast");
        }
    }

    /// <inheritdoc />
    public ValueTask PingCheatCheckAsync(Player player, uint tickCount, ushort attackSpeed)
    {
        if (this.Observe(player) is not { } observed)
        {
            return default;
        }

        var now = player.GameContext.Clock.UtcNow;
        (DateTime Time, uint Ticks)? previous;
        lock (observed)
        {
            previous = observed.LastReport;
            observed.LastReport = (now, tickCount);
        }

        if (previous is { } last
            && ClientClock.Compare(last.Ticks, tickCount, (now - last.Time).TotalMilliseconds, this.Settings.PingClockToleranceMs) is { IsAhead: true, Elapsed: var elapsed })
        {
            player.Logger.LogInformation("The clock of the client runs too fast: {Client} ms instead of {Server} ms.", elapsed, (now - last.Time).TotalMilliseconds);
        }

        if (player.Attributes?[Stats.AttackSpeed] is { } speed && attackSpeed > speed + this.Settings.PingAttackSpeedTolerance)
        {
            player.Logger.LogInformation("The client reports an attack speed of {Client} instead of {Server}.", attackSpeed, speed);
        }

        return default;
    }

    /// <inheritdoc />
    public ValueTask ResetMovementStateAsync(Player player)
    {
        if (this.Observe(player) is { } observed)
        {
            lock (observed)
            {
                observed.Walk.Clear();
            }
        }

        return default;
    }

    private static async ValueTask PunishAsync(Player player, SpeedSanction sanction)
    {
        if (sanction.IsBanned && player.Account is { } account)
        {
            account.State = AccountState.Banned;
            await player.SaveProgressAsync().ConfigureAwait(false);
        }

        if (sanction.IsDisconnected)
        {
            await player.DisconnectAsync().ConfigureAwait(false);
        }
    }

    private Observed? Observe(Player player) => player is OfflinePlayer ? null : this._players.GetOrCreateValue(player);

    /// <summary>Raises the score of a player, and warns or punishes it when it's too high.</summary>
    /// <returns><c>true</c> if it's too high.</returns>
    private bool AddScore(Player player, Observed observed, double weight, string reason)
    {
        var now = player.GameContext.Clock.UtcNow;
        int? warnings;
        lock (observed)
        {
            if (observed.Score.Add(this.Settings, now, weight) != SpeedHackViolationSeverity.Reject)
            {
                return false;
            }

            warnings = observed.Score.AddWarning(this.Settings, now);
        }

        if (warnings is not { } count)
        {
            return true;
        }

        var canPunish = player.Account?.State is not (AccountState.GameMaster or AccountState.GameMasterInvisible or AccountState.Spectator);
        var sanction = SpeedSanction.Decide(this.Settings, count, canPunish);
        player.Logger.LogWarning("Player {Player} is too fast: {Reason}. This is warning {Count}, and what follows is {Sanction}.", player.Name, reason, count, sanction);
        if (sanction.IsWarned)
        {
            player.ShowMessage(() => PlayerMessage.SpeedHackWarning);
        }
        else if (sanction != default)
        {
            // The player can't leave while it still walks.
            player.RunInBackground(() => PunishAsync(player, sanction));
        }

        return true;
    }

    private sealed class Observed
    {
        public WalkSpeedWindow Walk { get; } = new();

        public AttackTokens Attacks { get; } = new();

        public SpeedScore Score { get; } = new();

        public (DateTime Time, uint Ticks)? LastReport { get; set; }
    }
}
