// <copyright file="MuHelper.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MuHelper;

using System.Diagnostics;
using System.Threading;
using HNMO.AttributeSystem;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlugIns.ChatCommands;
using HNMO.GameLogic.Views.MuHelper;

/// <summary>
/// Implements the logic of the 'MU Helper'.
/// </summary>
public class MuHelper : AsyncDisposable
{
    /// <summary>
    /// The <see cref="IElement"/> which is added to the players <see cref="IAttributeSystem"/>
    /// when the MU Helper is active.
    /// </summary>
    private static readonly IElement ActiveElement = new ConstantElement(1);

    /// <summary>
    /// Associated player.
    /// </summary>
    private readonly Player _player;

    /// <summary>
    /// The configuration of the time when this instance was created. It applies as long as there is no current one, see <see cref="CurrentConfiguration"/>.
    /// </summary>
    private readonly MuHelperConfiguration _configuration;

    private CancellationTokenSource? _stopCts;
    private Task? _runTask;
    private DateTime _startTimestamp;
    private bool _startedWithFeature;

    /// <summary>
    /// Initializes a new instance of the <see cref="MuHelper"/> class.
    /// </summary>
    /// <param name="player">current player.</param>
    public MuHelper(Player player)
    {
        this._player = player;
        this._configuration = this._player.GameContext.FeaturePlugIns.GetPlugIn<MuHelperFeaturePlugIn>()?.Configuration ?? new MuHelperConfiguration();
    }

    /// <summary>
    /// Gets or sets the clock of the payments; tests use their own.
    /// </summary>
    internal TimeProvider Clock { get; set; } = TimeProvider.System;

    /// <summary>
    /// Gets the current configuration, so that changes of the host count for a helper which already exists.
    /// </summary>
    private MuHelperConfiguration CurrentConfiguration =>
        this._player.GameContext.FeaturePlugIns.GetPlugIn<MuHelperFeaturePlugIn>()?.Configuration ?? this._configuration;

    /// <summary>
    /// Start Mu Helper.
    /// </summary>
    public async ValueTask<bool> TryStartAsync()
    {
        var configuration = this.CurrentConfiguration;
        var classicOverride = PlugIns.ClassicRules.Active
            && Classic.ClassicQuirksEvaluator.IsCurrentToggleActive(static c => c.ClassicAllowMuHelperAutoPlay);
        if ((!configuration.Enabled && !classicOverride)
            || (PlugIns.ClassicRules.Active && !classicOverride && this._player.GameContext.FeaturePlugIns.GetPlugIn<MuHelperFeaturePlugIn>() is null))
        {
            await this._player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.MuHelperIsDisabled)).ConfigureAwait(false);
            return false;
        }

        if (this._runTask is not null)
        {
            await this._player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.MuHelperAlreadyRunning)).ConfigureAwait(false);
            return false;
        }

        var minimumLevel = configuration.GetMinimumLevel((this._player.Attributes?[Stats.IsVip] ?? 0) > 0);
        if (this._player.Level < minimumLevel)
        {
            await this._player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.MuHelperMinimumLevel), minimumLevel).ConfigureAwait(false);
            return false;
        }

        if (this._player.Level > configuration.MaxLevel)
        {
            await this._player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.MuHelperMaximumLevel), configuration.MaxLevel).ConfigureAwait(false);
            return false;
        }

        if (this._player.BackupInventory is not null)
        {
            // The helper waits while a trade or crafting dialog is open, so that the money doesn't change during it.
            var vietnamese = string.Equals(this._player.Culture.TwoLetterISOLanguageName, "vi", StringComparison.OrdinalIgnoreCase);
            await this._player.ShowBlueMessageAsync(vietnamese
                ? "Hãy đóng cửa sổ giao dịch hoặc ép đồ trước khi bật tự động đánh."
                : "Close the trade or crafting window before starting the helper.").ConfigureAwait(false);
            return false;
        }

        this._startTimestamp = DateTime.UtcNow;
        var requiredMoney = this.CalculateRequiredMoney();

        if (!this._player.TryRemoveMoney(requiredMoney))
        {
            await this._player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.MuHelperRequiresMoney), requiredMoney).ConfigureAwait(false);
            return false;
        }

        this._player.LiveSessionTracker.RecordZenSpent(requiredMoney);
        await this._player.InvokeViewPlugInAsync<IMuHelperStatusUpdatePlugIn>(p => p.StartAsync()).ConfigureAwait(false);
        await this._player.InvokeViewPlugInAsync<IMuHelperStatusUpdatePlugIn>(p => p.ConsumeMoneyAsync((uint)requiredMoney)).ConfigureAwait(false);

        this._startedWithFeature = this._player.GameContext.FeaturePlugIns.GetPlugIn<MuHelperFeaturePlugIn>() is not null;
        this._player.Attributes?.AddElement(ActiveElement, Stats.IsMuHelperActive);
        this._stopCts?.Dispose();
        this._stopCts = new CancellationTokenSource();
        var cts = this._stopCts.Token;

        // Detached: the loop must not inherit that the starting request holds the player's lock, because it takes the lock itself.
        // The timer starts here with the settings of the start, not when the loop gets its turn.
        var timer = configuration.PayInterval > TimeSpan.Zero ? new PeriodicTimer(configuration.PayInterval, this.Clock) : null;
        this._runTask = DetachedTask.Run(() => this.RunLoopAsync(timer, cts), CancellationToken.None);
        return true;
    }

    /// <summary>
    /// Stops the MU Helper.
    /// </summary>
    public async ValueTask StopAsync()
    {
        if (this._runTask is not { } runTask
            || this._stopCts is not { } stopCts)
        {
            return;
        }

        try
        {
            this._player.Attributes?.RemoveElement(ActiveElement, Stats.IsMuHelperActive);

            await stopCts.CancelAsync().ConfigureAwait(false);

            // The loop itself never waits for this method, otherwise both would wait for each other.
            await runTask.ConfigureAwait(false);

            this._runTask = null;
            stopCts.Dispose();
            this._stopCts = null;

            await this._player.InvokeViewPlugInAsync<IMuHelperStatusUpdatePlugIn>(p => p.StopAsync()).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            this._player.Logger.LogWarning(ex, "Exception during stopping the mu helper for {CharacterName}: {Error}", this._player.Name, ex.Message);
        }
    }

    /// <inheritdoc />
    protected override async ValueTask DisposeAsyncCore()
    {
        await this.StopAsync().ConfigureAwait(false);
    }

    private int CalculateRequiredMoney() =>
        MuHelperZenCostCalculator.Calculate(this._player, this.CurrentConfiguration, this._startTimestamp);

    /// <summary>
    /// Determines whether the host turned the feature off since the helper was started.
    /// </summary>
    private bool IsTurnedOff() =>
        this._player.GameContext.FeaturePlugIns.GetPlugIn<MuHelperFeaturePlugIn>() is null
            ? this._startedWithFeature
            : !this.CurrentConfiguration.Enabled;

    private async Task RunLoopAsync(PeriodicTimer? payTimer, CancellationToken cancellationToken)
    {
        try
        {
            using var timer = payTimer;
            if (timer is null)
            {
                this._player.Logger.LogDebug("MU Helper has no PayInterval. Stopping for {CharacterName}.", this._player.Name);
                return;
            }

            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false);
                if (this.IsTurnedOff())
                {
                    await this._player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.MuHelperIsDisabled)).ConfigureAwait(false);

                    // The stop may wait for the end of this loop, so the loop doesn't wait for the stop. It logs its own exceptions.
                    _ = this.StopAsync().AsTask();
                    return;
                }

                if (!await this.TryCollectAsync(cancellationToken).ConfigureAwait(false))
                {
                    // Not awaited, for the same reason as above.
                    _ = this.StopAsync().AsTask();
                    return;
                }
            }
        }
        catch (OperationCanceledException)
        {
            // expected when StopAsync cancels the token.
        }
        catch (Exception ex)
        {
            this._player.Logger.LogError(ex, "Unexpected error in MU Helper pay loop for {Character}.", this._player.Name);

            // Without payments the helper doesn't stay on. Not awaited, as above.
            _ = this.StopAsync().AsTask();
        }
    }

    /// <summary>
    /// Takes the fee of the current interval. While a trade or crafting dialog is open, nothing is taken and the helper goes on:
    /// the money doesn't change during it.
    /// </summary>
    /// <returns><c>true</c>, if the helper goes on; <c>false</c>, if the fee couldn't be paid.</returns>
    private async ValueTask<bool> TryCollectAsync(CancellationToken cancellationToken)
    {
        // The token ends the wait for the lock: a stop is awaited by a request which holds it.
        var amount = await this._player.RunPersistenceExclusiveAsync(
            () =>
            {
                if (this._player.BackupInventory is not null)
                {
                    return ValueTask.FromResult<int?>(0);
                }

                // When the host made it free, the helper goes on.
                var required = Math.Max(0, this.CalculateRequiredMoney());
                return ValueTask.FromResult<int?>(required == 0 || this._player.TryRemoveMoney(required) ? required : null);
            },
            cancellationToken).ConfigureAwait(false);
        if (amount > 0)
        {
            this._player.LiveSessionTracker.RecordZenSpent(amount.Value);
            await this._player.InvokeViewPlugInAsync<IMuHelperStatusUpdatePlugIn>(p => p.ConsumeMoneyAsync((uint)amount.Value)).ConfigureAwait(false);
        }

        return amount is not null;
    }
}
