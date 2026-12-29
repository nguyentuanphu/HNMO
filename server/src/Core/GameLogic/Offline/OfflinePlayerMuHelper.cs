// <copyright file="OfflinePlayerMuHelper.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Offline;

using HNMO.GameLogic.MuHelper;
using Microsoft.Extensions.Logging;

/// <summary>Plays a character without a client, twice per second.</summary>
/// <remarks>
/// Unconfirmed: without a time between two payments, it costs nothing, and the settings count as they are at this moment.
/// </remarks>
public sealed class OfflinePlayerMuHelper : IAsyncDisposable
{
    /// <summary>After so many failures in a row, it ends.</summary>
    internal const int MaximumFailures = 20;

    /// <summary>The time between two steps.</summary>
    internal static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(500);

    private readonly OfflinePlayer _player;
    private readonly FeaturePlugInContainer _features;
    private readonly PeriodicWork _work;
    private readonly RepairHandler _repair;
    private readonly PetHandler _pet;
    private readonly BuffHandler _buffs;
    private readonly HealingHandler _healing;
    private readonly ItemPickupHandler _pickup;
    private readonly MovementHandler _movement;
    private readonly CombatHandler _combat;
    private DateTime _lastPayment;
    private int _failures;

    /// <summary>Initializes a new instance of the <see cref="OfflinePlayerMuHelper"/> class.</summary>
    /// <param name="player">The player.</param>
    public OfflinePlayerMuHelper(OfflinePlayer player)
    {
        this._player = player;
        this._features = new(player.GameContext.PlugInManager);
        this._lastPayment = player.StartTimestamp;
        var settings = player.MuHelperSettings;
        this._repair = new(player, settings);
        this._pet = new(player, settings);
        this._buffs = new(player, settings);
        this._healing = new(player, settings);
        this._movement = new(player, settings);
        this._pickup = new(player, settings, this._movement);
        this._combat = new(player, settings, this._movement);
        this._work = new(player.GameContext.Clock, player.Logger, () => Interval, this.TickAsync);
    }

    /// <summary>Begins. The first step comes after half a second.</summary>
    public void Start() => this._work.Start();

    /// <inheritdoc />
    /// <remarks>It waits for the current step, so a step must not call it.</remarks>
    public async ValueTask DisposeAsync()
    {
        this._work.Stop();
#pragma warning disable VSTHRD003 // It ends without the caller.
        await this._work.End.ConfigureAwait(false);
#pragma warning restore VSTHRD003
        await this._pet.StopAsync().ConfigureAwait(false);
    }

    private async ValueTask TickAsync()
    {
        try
        {
            if (!await this.PlayAsync().ConfigureAwait(false))
            {
                this.EndPlayer();
            }

            this._failures = 0;
        }
#pragma warning disable CA1031 // The next step can succeed.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            if (++this._failures < MaximumFailures)
            {
                this._player.Logger.LogWarning(ex, "A step of an offline player has failed.");
                return;
            }

            this._player.Logger.LogError(ex, "The offline player {Player} ends after {Count} failures.", this._player.Name, this._failures);
            this._work.Stop();
            this._player.OnHelperFailed();
        }
    }

    /// <summary>Does one step.</summary>
    /// <returns><c>false</c> if it was the last one.</returns>
    private async ValueTask<bool> PlayAsync()
    {
        await this._player.DoPendingActionsAsync().ConfigureAwait(false);
        if (!this._player.IsAlive)
        {
            return this._player.RespawnAndContinue;
        }

        var isBot = this._player.Account?.IsBot is true;
        if (!isBot && this._player.GameContext.HubFeatureGate?.IsAllowed(OfflinePlayerManager.LevelingFeature) is false)
        {
            return false;
        }

        if (this._player.PlayerState.CurrentState != PlayerState.EnteredWorld)
        {
            return true;
        }

        if (!isBot && !this.TryPay())
        {
            return false;
        }

        await this._repair.PerformRepairAsync().ConfigureAwait(false);
        await this._pet.UpdateAsync().ConfigureAwait(false);
        this._combat.DecrementCooldown();
        if (await this._buffs.PerformBuffsAsync().ConfigureAwait(false))
        {
            return true;
        }

        await this._healing.PerformHealthRecoveryAsync().ConfigureAwait(false);
        await this._combat.PerformDrainLifeRecoveryAsync().ConfigureAwait(false);
        await this._pickup.PickupItemsAsync().ConfigureAwait(false);
        if (!this._player.IsWalking && !await this._movement.RegroupAsync().ConfigureAwait(false))
        {
            await this._combat.PerformAttackAsync().ConfigureAwait(false);
        }

        return true;
    }

    /// <summary>Pays as the usual helper does, but the first time only after the first interval. What costs nothing goes on.</summary>
    private bool TryPay()
    {
        var now = this._player.GameContext.Clock.UtcNow;
        if (this._features.GetPlugIn<MuHelperFeaturePlugIn>()?.Configuration is not { } configuration
            || configuration.PayInterval <= TimeSpan.Zero)
        {
            return true;
        }

        if (now < this._lastPayment)
        {
            this._lastPayment = now;
            return true;
        }

        if (now - this._lastPayment < configuration.PayInterval)
        {
            return true;
        }

        this._lastPayment = now;
        var amount = MuHelperZenCostCalculator.Calculate(this._player, configuration, this._player.StartTimestamp);
        return amount <= 0 || this._player.TryRemoveMoney(amount);
    }

    /// <summary>Ends the player, which waits for the current step.</summary>
    private void EndPlayer()
    {
        this._work.Stop();
        this._player.RunInBackground(this._player.StopAsync);
    }
}
