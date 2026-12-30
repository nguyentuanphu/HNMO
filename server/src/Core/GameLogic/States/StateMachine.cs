// <copyright file="StateMachine.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.Threading;

/// <summary>
/// Moves between states, one transition at a time.
/// </summary>
public sealed class StateMachine
{
    private readonly SemaphoreSlim _turn = new(1, 1);
    private readonly AsyncLocal<Transition?> _surroundingTransition = new();

    /// <summary>
    /// Initializes a new instance of the <see cref="StateMachine"/> class.
    /// </summary>
    /// <param name="initialState">The first state.</param>
    public StateMachine(State initialState)
    {
        this.CurrentState = initialState;
    }

    /// <summary>Occurs before a transition. A handler can cancel it, or start another transition.</summary>
    public event EventHandler<StateChangingEventArgs>? StateChanging;

    /// <summary>Occurs after a transition.</summary>
    public event EventHandler<StateChangedEventArgs>? StateChanged;

    /// <summary>Occurs after a transition once the state-machine lock has been released and the transition context has ended.</summary>
    internal event EventHandler<StateChangedEventArgs>? StateChangedAfterRelease;

    /// <summary>Gets the current state.</summary>
    public State CurrentState { get; private set; }

    /// <summary>Gets a value indicating whether the current state is final.</summary>
    public bool Finished => this.CurrentState.PossibleTransitions.Count == 0;

    /// <summary>Moves to another state, if the current one allows it and no handler cancels.</summary>
    /// <param name="nextState">The wanted state.</param>
    /// <returns><c>true</c> if the transition happened.</returns>
    public ValueTask<bool> TryAdvanceToAsync(State nextState) => this.TryAdvanceFromAsync(null, nextState);

    /// <summary>Moves to another state like <see cref="TryAdvanceToAsync"/>, but only from certain ones.</summary>
    /// <param name="expected">The states from which it's possible; <c>null</c> for all.</param>
    /// <param name="nextState">The wanted state.</param>
    /// <returns><c>true</c> if the transition happened.</returns>
    internal async ValueTask<bool> TryAdvanceFromAsync(State[]? expected, State nextState)
    {
        if (this._surroundingTransition.Value is { IsRunning: true } surrounding)
        {
            // A handler of the running transition calls. Waiting for that transition would never end.
            return this.TryAdvance(expected, nextState, surrounding);
        }

        await this._turn.WaitAsync().ConfigureAwait(false);
        var transition = new Transition();
        this._surroundingTransition.Value = transition;
        bool result;
        try
        {
            result = this.TryAdvance(expected, nextState, transition);
        }
        finally
        {
            transition.End();
            this._surroundingTransition.Value = null;
            this._turn.Release();
        }

        if (this.StateChangedAfterRelease is { } afterRelease && transition.AfterRelease is { } events)
        {
            foreach (var item in events)
            {
                afterRelease.Invoke(this, item);
            }
        }

        return result;
    }

    private bool TryAdvance(State[]? expected, State nextState, Transition transition)
    {
        var previousState = this.CurrentState;
        if (!previousState.PossibleTransitions.Contains(nextState) || expected?.Contains(previousState) is false)
        {
            return false;
        }

        var changing = new StateChangingEventArgs(previousState, nextState);
        this.StateChanging?.Invoke(this, changing);
        if (changing.Cancel)
        {
            return false;
        }

        this.CurrentState = nextState;
        var changed = new StateChangedEventArgs(previousState, nextState);
        transition.AddAfterRelease(changed);
        this.StateChanged?.Invoke(this, changed);
        return true;
    }

    /// <summary>
    /// Marks the calls which come from handlers. Tasks which a handler leaves behind keep seeing it, so it has to end.
    /// </summary>
    private sealed class Transition
    {
        private volatile bool _hasEnded;

        public bool IsRunning => !this._hasEnded;

        public List<StateChangedEventArgs>? AfterRelease { get; private set; }

        public void AddAfterRelease(StateChangedEventArgs args)
        {
            this.AfterRelease ??= [];
            this.AfterRelease.Add(args);
        }

        public void End() => this._hasEnded = true;
    }
}
