// <copyright file="PeriodicTaskBasePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.PeriodicTasks;

using System.Runtime.CompilerServices;
using System.Threading;
using HNMO.Core.PlugIns;

/// <summary>Base class for a task which begins by a timetable, or when somebody forces it.</summary>
/// <typeparam name="TConfiguration">The type of the settings.</typeparam>
/// <typeparam name="TState">The type of the state in one running game.</typeparam>
public abstract class PeriodicTaskBasePlugIn<TConfiguration, TState> : IPeriodicTaskPlugIn, IScheduledPlugIn, ISupportCustomConfiguration<TConfiguration>, ISupportDefaultCustomConfiguration
    where TConfiguration : PeriodicTaskConfiguration
    where TState : PeriodicTaskGameServerState
{
    private readonly ConditionalWeakTable<IGameContext, TState> _states = [];
    private int _forcedStarts;

    /// <inheritdoc />
    public TConfiguration? Configuration { get; set; }

    /// <summary>Gets the settings, or the usual ones if there are none.</summary>
    protected TConfiguration Settings => this.Configuration ??= (TConfiguration)this.CreateDefaultConfig();

    /// <inheritdoc />
    public abstract object CreateDefaultConfig();

    /// <inheritdoc />
    /// <remarks>Unconfirmed: a start which was forced before a game has begun doesn't count for it.</remarks>
    public void ForceStart() => Interlocked.Increment(ref this._forcedStarts);

    /// <inheritdoc />
    public DateTime? GetNextStartUtc(DateTime utcNow, TimeZoneInfo serverTimeZone) => this.Settings.GetNextStartUtc(utcNow, serverTimeZone);

    /// <inheritdoc />
    public virtual async ValueTask ExecuteTaskAsync(GameContext gameContext)
    {
        var state = this.GetState(gameContext);
        var now = gameContext.Clock.UtcNow;
        switch (state.State)
        {
            case PeriodicTaskState.NotStarted when !this.IsEnabledOn(gameContext) || this.IsPreviousStillRunning(state):
                // Nothing begins here now, and a forced start doesn't wait for a better time.
                state.SeenForcedStarts = Volatile.Read(ref this._forcedStarts);
                break;
            case PeriodicTaskState.NotStarted when this.IsItTimeToStart(gameContext, state, now):
                state.SeenForcedStarts = Volatile.Read(ref this._forcedStarts);
                state.State = PeriodicTaskState.Prepare;
                await this.OnPrepareAsync(state).ConfigureAwait(false);
                state.NextRunUtc = now + this.Settings.PreStartMessageDelay;
                state.State = PeriodicTaskState.Prepared;
                await this.OnPreparedAsync(state).ConfigureAwait(false);
                break;
            case PeriodicTaskState.Prepare:
                // The preparation has failed. The next time of the timetable is a new chance.
                state.State = PeriodicTaskState.NotStarted;
                break;
            case PeriodicTaskState.Prepared when now >= state.NextRunUtc:
                state.NextRunUtc = now + this.Settings.TaskDuration;
                state.LastRunUtc = now;
                state.State = PeriodicTaskState.Started;
                await this.OnStartedAsync(state).ConfigureAwait(false);
                break;
            case PeriodicTaskState.Started when now >= state.NextRunUtc || this.IsForced(state):
                state.State = PeriodicTaskState.NotStarted;
                await this.OnFinishedAsync(state).ConfigureAwait(false);
                break;
            default:
                // It isn't time yet.
                break;
        }
    }

    /// <summary>Checks whether the task runs in a game.</summary>
    /// <param name="gameContext">The running game.</param>
    /// <returns><c>false</c> if the settings leave its server out.</returns>
    public virtual bool IsEnabledOn(IGameContext gameContext)
        => this.Settings.AllowedServerIds.Count == 0 || gameContext is not IGameServerContext server || this.Settings.AllowedServerIds.Contains(server.Id);

    /// <summary>Makes the state for a running game.</summary>
    /// <param name="gameContext">The running game.</param>
    /// <returns>The state.</returns>
    protected abstract TState CreateState(IGameContext gameContext);

    /// <summary>Gets the state of a running game.</summary>
    /// <param name="gameContext">The running game.</param>
    /// <returns>The state.</returns>
    protected TState GetState(IGameContext gameContext) => this._states.GetValue(gameContext, x =>
    {
        var state = this.CreateState(x);
        state.SeenForcedStarts = Volatile.Read(ref this._forcedStarts);
        return state;
    });

    /// <summary>Checks whether something of the last time still runs, so that the task can't begin again.</summary>
    /// <param name="state">The state.</param>
    /// <returns><c>true</c> if it does.</returns>
    protected virtual bool IsPreviousStillRunning(TState state) => false;

    /// <summary>Checks whether the times of the timetable are left out now. A forced start still counts.</summary>
    /// <param name="state">The state.</param>
    /// <returns><c>true</c> if they are.</returns>
    protected virtual bool IsTimetableSuspended(TState state) => false;

    /// <summary>Is called when it's time, before the first message.</summary>
    /// <param name="state">The state.</param>
    /// <returns>The task.</returns>
    protected virtual ValueTask OnPrepareAsync(TState state) => default;

    /// <summary>Is called after the preparation, for the first message.</summary>
    /// <param name="state">The state.</param>
    /// <returns>The task.</returns>
    protected virtual ValueTask OnPreparedAsync(TState state) => default;

    /// <summary>Is called at the beginning.</summary>
    /// <param name="state">The state.</param>
    /// <returns>The task.</returns>
    protected virtual ValueTask OnStartedAsync(TState state) => default;

    /// <summary>Is called at the end.</summary>
    /// <param name="state">The state.</param>
    /// <returns>The task.</returns>
    protected virtual ValueTask OnFinishedAsync(TState state) => default;

    private bool IsForced(TState state) => state.SeenForcedStarts != Volatile.Read(ref this._forcedStarts);

    private bool IsItTimeToStart(GameContext gameContext, TState state, DateTime now)
        => this.IsForced(state) || (!this.IsTimetableSuspended(state) && now - state.LastRunUtc >= this.Settings.TaskDuration && this.Settings.IsItTimeToStart(now, gameContext.ServerTimeZone));
}
