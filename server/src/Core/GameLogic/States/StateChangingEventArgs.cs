// <copyright file="StateChangingEventArgs.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.ComponentModel;

/// <summary>
/// Announces a transition which can still be cancelled.
/// </summary>
/// <param name="current">The current state.</param>
/// <param name="next">The state which follows if nobody cancels.</param>
public sealed class StateChangingEventArgs(State current, State next) : CancelEventArgs
{
    /// <summary>Gets the current state.</summary>
    public State Current { get; } = current;

    /// <summary>Gets the state which follows if nobody cancels.</summary>
    public State Next { get; } = next;
}
