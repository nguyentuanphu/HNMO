// <copyright file="MuHelper.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MuHelper;

using System.Globalization;
using System.Threading;
using HNMO.AttributeSystem;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views.MuHelper;

/// <summary>Lets the helper of the client play, as long as the player pays for it. The client itself does what the helper does.</summary>
/// <remarks>
/// As before, it keeps the settings which there were when the player came, and a helper which costs nothing stops after the first
/// interval. Unconfirmed: the texts for the reasons, that a VIP is known by <see cref="Stats.IsVip"/>, that only a running helper shows
/// its end, and that a negative price or no interval is never used.
/// </remarks>
public class MuHelper : IAsyncDisposable
{
    private readonly Player _player;
    private readonly MuHelperConfiguration? _configuration;
    private readonly Lock _lock = new();
    private Run? _run;

    /// <summary>Initializes a new instance of the <see cref="MuHelper"/> class.</summary>
    /// <param name="player">The player.</param>
    public MuHelper(Player player)
    {
        this._player = player;
        this._configuration = new FeaturePlugInContainer(player.GameContext.PlugInManager).GetPlugIn<MuHelperFeaturePlugIn>()?.Configuration;
    }

    /// <summary>Gets a value which says whether it plays.</summary>
    public MuHelperStatus Status => Volatile.Read(ref this._run) is null ? MuHelperStatus.Disabled : MuHelperStatus.Enabled;

    /// <summary>Gets what was paid the last time. The client is told it at the start, too.</summary>
    public int LastPayment { get; private set; }

    /// <summary>Gets or sets the optional state store persisting daily Auto Play usage across restarts.</summary>
    public HNMO.GameLogic.PlugIns.IHnmoStateStore? DailyTimeStore { get; set; }

    /// <summary>Gets or sets the optional state file name for daily Auto Play usage.</summary>
    public string? DailyTimeFileName { get; set; }

    /// <summary>Starts it, if the player may use it and can pay for the first interval. Otherwise the player is told why not.</summary>
    /// <returns><c>false</c> if it wasn't started.</returns>
    public ValueTask<bool> TryStartAsync()
    {
        Func<string>? refusal;
        lock (this._lock)
        {
            refusal = this.Start();
        }

        if (refusal is not null)
        {
            this._player.ShowMessage(refusal);
        }

        return new(refusal is null);
    }

    /// <summary>Stops it.</summary>
    /// <returns>The task.</returns>
    public ValueTask StopAsync()
    {
        if (this.End())
        {
            this.ShowEnd();
        }

        return default;
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        await this.StopAsync().ConfigureAwait(false);
        GC.SuppressFinalize(this);
    }

    /// <summary>Stops it without telling the player. It takes no lock, so it can be called under any.</summary>
    /// <returns><c>false</c> if it didn't run.</returns>
    internal bool End()
    {
        var run = Interlocked.Exchange(ref this._run, null);
        if (run is null)
        {
            return false;
        }

        run.Work.Stop();
        run.FlushWork.Stop();
        run.Attributes.RemoveElement(run.Mark, Stats.IsMuHelperActive);
        AutoPlayDailyTimeTracker.RecordSessionEnd(
            this._player,
            run.LastFlushedUtc,
            this._player.GameContext.Clock.UtcNow,
            this._configuration?.TimeZoneId,
            this.DailyTimeStore,
            this.DailyTimeFileName);
        AutoPlayDailyTimeTracker.ClearPeriodicThrottle(this._player);
        return true;
    }

    /// <summary>Tells the player that it has stopped, unless the player is on the way to another map or out of the game.</summary>
    internal void ShowEnd()
    {
        if (this._player.PlayerState.CurrentState == PlayerState.EnteredWorld)
        {
            this._player.Show<IMuHelperStatusUpdatePlugIn>(x => x.StopAsync());
        }
    }

    /// <summary>Starts it.</summary>
    /// <returns>Makes the text why it can't be started; <c>null</c> if it runs.</returns>
    private Func<string>? Start()
    {
        var (allowed, reasonEn, reasonVi) = AutoPlayDailyTimeTracker.IsAutoPlayAllowed(
            this._player,
            this._configuration,
            this._player.GameContext.Clock.UtcNow,
            this.DailyTimeStore,
            this.DailyTimeFileName);
        if (!allowed && !HNMO.GameLogic.Bots.BotFairnessRules.IsBot(this._player))
        {
            if (this._configuration is not { Enabled: true } || this._configuration.PayInterval <= TimeSpan.Zero)
            {
                return () => PlayerMessage.MuHelperIsDisabled;
            }

            if (this._player.Attributes is { } attrs)
            {
                var lvl = (int)attrs[Stats.Level];
                var min = this._configuration.GetMinimumLevel(attrs[Stats.IsVip] > 0);
                if (lvl < min)
                {
                    return () => string.Format(CultureInfo.InvariantCulture, PlayerMessage.MuHelperMinimumLevel, min);
                }

                if (lvl > this._configuration.MaxLevel)
                {
                    return () => string.Format(CultureInfo.InvariantCulture, PlayerMessage.MuHelperMaximumLevel, this._configuration.MaxLevel);
                }
            }

            return () => this._player.GetText(reasonEn, reasonVi);
        }

        if (this._configuration is not { Enabled: true } configuration || configuration.PayInterval <= TimeSpan.Zero)
        {
            return () => PlayerMessage.MuHelperIsDisabled;
        }

        if (this.Status == MuHelperStatus.Enabled)
        {
            return () => PlayerMessage.MuHelperAlreadyRunning;
        }

        if (!this.IsPossible() || this._player.IsInSafezone || this._player.Attributes is not { } attributes)
        {
            return () => string.Format(CultureInfo.InvariantCulture, PlayerMessage.MuHelperCantHandleStatus, MuHelperStatus.Enabled);
        }

        // Re-apply host per-feature mode rules at activation without overwriting stored player settings so renewing VIP restores them.
        if (this._player.SelectedCharacter is { MuHelperConfiguration: { Length: > 0 } savedBlob })
        {
            var vipTier = AutoPlayFeatureModes.GetVipTier(this._player);
            var sanitized = configuration.FeatureModes.SanitizeConfigurationBlob(savedBlob, vipTier, configuration.HigherVipMinLevel, out var stripped);
            if (stripped.Count > 0)
            {
                this._player.Show<IMuHelperConfigurationUpdatePlugIn>(x => x.UpdateMuHelperConfigurationAsync(sanitized));
            }
        }

        var clock = this._player.GameContext.Clock;
        var start = clock.UtcNow;
        var cost = Math.Max(0, MuHelperZenCostCalculator.Calculate(this._player, configuration, start));
        if (!this._player.TryRemoveMoney(cost))
        {
            return () => string.Format(CultureInfo.InvariantCulture, PlayerMessage.MuHelperRequiresMoney, cost);
        }

        this.LastPayment = cost;
        Run run = null!;
        run = new(
            new(clock, this._player.Logger, () => configuration.PayInterval, () => this.CollectAsync(run, configuration)),
            new(clock, this._player.Logger, () => AutoPlayDailyTimeTracker.PeriodicFlushInterval, () => this.FlushProgressAsync(run, configuration)),
            start,
            attributes,
            new ConstantElement(1));
        attributes.AddElement(run.Mark, Stats.IsMuHelperActive);
        run.Work.Start();
        run.FlushWork.Start();
        this._player.Show<IMuHelperStatusUpdatePlugIn>(x => x.StartAsync());
        Volatile.Write(ref this._run, run);

        // Whoever dies or leaves the map changes that first, and stops the helper afterwards. So one of both sees the other. The money is
        // gone, as if it had happened a moment later.
        if (!this.IsPossible() && this.End())
        {
            this.ShowEnd();
        }

        return null;
    }

    private bool IsPossible() => this._player is { IsAlive: true, CurrentMap: not null } && this._player.PlayerState.CurrentState == PlayerState.EnteredWorld;

    /// <summary>Takes the money for the next interval, or stops.</summary>
    private ValueTask CollectAsync(Run run, MuHelperConfiguration configuration)
    {
        lock (this._lock)
        {
            if (Volatile.Read(ref this._run) != run)
            {
                return default;
            }

            var amount = MuHelperZenCostCalculator.Calculate(this._player, configuration, run.Start);
            if (amount > 0 && this._player.TryRemoveMoney(amount))
            {
                this.LastPayment = amount;
                var now = this._player.GameContext.Clock.UtcNow;
                var flushed = AutoPlayDailyTimeTracker.RecordPeriodicProgress(
                    this._player,
                    run.LastFlushedUtc,
                    now,
                    configuration.TimeZoneId,
                    this.DailyTimeStore,
                    this.DailyTimeFileName);
                if (flushed > 0)
                {
                    run.LastFlushedUtc = now;
                }

                this._player.Show<IMuHelperStatusUpdatePlugIn>(x => x.ConsumeMoneyAsync((uint)amount));
                return default;
            }
        }

        return this.StopAsync();
    }

    /// <summary>Flushes daily Auto Play usage once a minute for both paid and free runs.</summary>
    private ValueTask FlushProgressAsync(Run run, MuHelperConfiguration configuration)
    {
        lock (this._lock)
        {
            if (Volatile.Read(ref this._run) != run)
            {
                return default;
            }

            var now = this._player.GameContext.Clock.UtcNow;
            var flushed = AutoPlayDailyTimeTracker.RecordPeriodicProgress(
                this._player,
                run.LastFlushedUtc,
                now,
                configuration.TimeZoneId,
                this.DailyTimeStore,
                this.DailyTimeFileName);
            if (flushed > 0)
            {
                run.LastFlushedUtc = now;
            }
        }

        return default;
    }

    /// <summary>The time from one start to the next stop.</summary>
    private sealed class Run(PeriodicWork work, PeriodicWork flushWork, DateTime start, IAttributeSystem attributes, IElement mark)
    {
        public PeriodicWork Work { get; } = work;

        public PeriodicWork FlushWork { get; } = flushWork;

        public DateTime Start { get; } = start;

        public DateTime LastFlushedUtc { get; set; } = start;

        public IAttributeSystem Attributes { get; } = attributes;

        public IElement Mark { get; } = mark;
    }
}
