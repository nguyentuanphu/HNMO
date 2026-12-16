// <copyright file="StateMachine.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.ComponentModel;
using System.Threading;
using HNMO.PlugIns;
using Nito.AsyncEx;

/// <summary>
/// A state machine.
/// </summary>
public class StateMachine
{
    /// <summary>
    /// The lock object for state transitions.
    /// </summary>
    private readonly AsyncLock _asyncLock = new();

    /// <summary>
    /// Tracks whether the current async control flow already owns <see cref="_asyncLock"/>, so reentrant transitions
    /// (such as disconnecting from a state-changed handler) do not self-deadlock while unrelated concurrent callers still block.
    /// </summary>
    private readonly AsyncLocal<LockScope?> _currentLockScope = new();

    /// <summary>
    /// A cancel event args object, which is getting reused.
    /// </summary>
    private readonly StateChangeEventArgs _cachedCancelEventArgs = new();

    /// <summary>
    /// Initializes a new instance of the <see cref="StateMachine"/> class.
    /// </summary>
    /// <param name="initialState">The initial state.</param>
    public StateMachine(State initialState)
    {
        this.CurrentState = initialState;
    }

    /// <summary>
    /// Event that fires just before the state changes.
    /// </summary>
    public event AsyncEventHandler<StateChangeEventArgs>? StateChanges;

    /// <summary>
    /// Event that fires after the state have changed.
    /// </summary>
    public event AsyncEventHandler<StateChangedEventArgs>? StateChanged;

    /// <summary>
    /// Gets the current state.
    /// </summary>
    public State CurrentState { get; private set; }

    /// <summary>
    /// Gets a value indicating whether the state machine is in a finished state, that means that no further state changes are possible.
    /// </summary>
    public bool Finished => this.CurrentState?.PossibleTransitions is null || this.CurrentState.PossibleTransitions.Count == 0;

    /// <summary>
    /// Tries to advance the state to <paramref name="nextState"/>.
    /// </summary>
    /// <param name="nextState">The state to advance to.</param>
    /// <returns>The success.</returns>
    public async ValueTask<bool> TryAdvanceToAsync(State nextState)
    {
        if (this.CurrentState?.PossibleTransitions is null)
        {
            return false;
        }

        var isReentrant = this._currentLockScope.Value is { Active: true };
        var lockRelease = isReentrant ? null : await this._asyncLock.LockAsync().ConfigureAwait(false);
        LockScope? scope = null;
        var priorScope = this._currentLockScope.Value;
        if (!isReentrant)
        {
            scope = new LockScope();
            this._currentLockScope.Value = scope;
        }

        try
        {
            if (this.CurrentState?.PossibleTransitions is not { } possibleTransitions)
            {
                return false;
            }

            if (possibleTransitions.Contains(nextState) && await this.OnStateChangingAsync(nextState).ConfigureAwait(false))
            {
                var previousState = this.CurrentState;
                this.CurrentState = nextState;
                await this.OnStateChangedAsync(previousState, nextState).ConfigureAwait(false);
                return true;
            }

            return false;
        }
        finally
        {
            if (scope is not null)
            {
                scope.Active = false;
                this._currentLockScope.Value = priorScope;
                lockRelease!.Dispose();
            }
        }
    }

    /// <summary>
    /// Tries to start a "transaction" to advance the state to <paramref name="nextState"/>.
    /// </summary>
    /// <param name="nextState">The state to advance to.</param>
    /// <returns>The state change context. On disposal of this object, the state change is getting completed.</returns>
    public async ValueTask<StateChangeContext> TryBeginAdvanceToAsync(State nextState)
    {
        var isReentrant = this._currentLockScope.Value is { Active: true };
        var lockRelease = isReentrant ? null : await this._asyncLock.LockAsync().ConfigureAwait(false);
        var scope = isReentrant ? null : new LockScope();
        var priorScope = this._currentLockScope.Value;
        if (scope is not null)
        {
            this._currentLockScope.Value = scope;
        }

        try
        {
            var context = new StateChangeContext(
                this,
                scope,
                priorScope,
                lockRelease,
                async () =>
                {
                    var previousState = this.CurrentState;
                    this.CurrentState = nextState;
                    await this.OnStateChangedAsync(previousState, nextState).ConfigureAwait(false);
                })
            {
                Allowed = (this.CurrentState.PossibleTransitions?.Contains(nextState) ?? false) && await this.OnStateChangingAsync(nextState).ConfigureAwait(false),
            };

            return context;
        }
        catch
        {
            if (scope is not null)
            {
                scope.Active = false;
                this._currentLockScope.Value = priorScope;
                lockRelease!.Dispose();
            }

            throw;
        }
    }

    /// <summary>
    /// Calls the StateChanged-Event.
    /// </summary>
    private async ValueTask OnStateChangedAsync(State previousState, State currentState)
    {
        await this.StateChanged.SafeInvokeAsync(new StateChangedEventArgs(previousState, currentState)).ConfigureAwait(false);
    }

    /// <summary>
    /// Calls the StateChanges-Event.
    /// </summary>
    /// <param name="nextState">The next state.</param>
    /// <returns><c>True</c>, if all event handlers did not set <see cref="CancelEventArgs"/> to <c>true</c>; Otherwise, <c>false</c>.</returns>
    private async ValueTask<bool> OnStateChangingAsync(State nextState)
    {
        if (this.StateChanges != null)
        {
            this._cachedCancelEventArgs.Cancel = false;
            this._cachedCancelEventArgs.NextState = nextState;
            await this.StateChanges.SafeInvokeAsync(this._cachedCancelEventArgs).ConfigureAwait(false);
            return !this._cachedCancelEventArgs.Cancel;
        }

        return true;
    }

    /// <summary>
    /// The state change context for more complex state changes.
    /// On disposal of this object, the state change is getting completed.
    /// </summary>
    public sealed class StateChangeContext : IAsyncDisposable
    {
        private readonly StateMachine _stateMachine;

        private readonly LockScope? _scope;

        private readonly LockScope? _priorScope;

        /// <summary>
        /// The lock release of the acquired lock of the state machine.
        /// </summary>
        private readonly IDisposable? _lockRelease;

        /// <summary>
        /// The action which gets executed when the state change is completed.
        /// </summary>
        private readonly Func<ValueTask> _finishAction;

        /// <summary>
        /// Initializes a new instance of the <see cref="StateChangeContext"/> class.
        /// </summary>
        /// <param name="stateMachine">The owning state machine.</param>
        /// <param name="scope">The active lock scope, if this transaction owns the lock.</param>
        /// <param name="priorScope">The prior scope to restore when releasing.</param>
        /// <param name="lockRelease">The lock object of the state machine, which is in the locked state.</param>
        /// <param name="finishAction">The action which should get executed when the state change is completed.</param>
        internal StateChangeContext(StateMachine stateMachine, LockScope? scope, LockScope? priorScope, IDisposable? lockRelease, Func<ValueTask> finishAction)
        {
            this._stateMachine = stateMachine;
            this._scope = scope;
            this._priorScope = priorScope;
            this._lockRelease = lockRelease;
            this._finishAction = finishAction;
        }

        /// <summary>
        /// Gets a value indicating whether a state change is allowed.
        /// </summary>
        public bool Allowed { get; internal set; }

        /// <inheritdoc/>
        public async ValueTask DisposeAsync()
        {
            var restoreScope = this._stateMachine._currentLockScope.Value;
            if (this._scope is not null)
            {
                this._stateMachine._currentLockScope.Value = this._scope;
            }

            try
            {
                if (this.Allowed)
                {
                    await this._finishAction().ConfigureAwait(false);
                }
            }
            finally
            {
                if (this._scope is not null)
                {
                    this._scope.Active = false;
                    this._stateMachine._currentLockScope.Value = this._priorScope;
                }
                else
                {
                    this._stateMachine._currentLockScope.Value = restoreScope;
                }

                this._lockRelease?.Dispose();
            }
        }
    }

    internal sealed class LockScope
    {
        public volatile bool Active = true;
    }

    /// <summary>
    /// The state change event args, including the next state.
    /// </summary>
    public class StateChangeEventArgs : CancelEventArgs
    {
        /// <summary>
        /// Gets or sets the next state.
        /// </summary>
        public State? NextState { get; set; }
    }

    /// <summary>
    /// The event args for <see cref="StateMachine.StateChanged"/>.
    /// </summary>
    public class StateChangedEventArgs : EventArgs
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="StateChangedEventArgs"/> class.
        /// </summary>
        /// <param name="previousState">State of the previous.</param>
        /// <param name="currentStateState">State of the current state.</param>
        public StateChangedEventArgs(State previousState, State currentStateState)
        {
            this.PreviousState = previousState;
            this.CurrentStateState = currentStateState;
        }

        /// <summary>
        /// Gets the state of the previous state.
        /// </summary>
        public State PreviousState { get; }

        /// <summary>
        /// Gets the state of the current state.
        /// </summary>
        public State CurrentStateState { get; }
    }
}