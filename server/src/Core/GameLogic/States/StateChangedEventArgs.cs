// <copyright file="StateChangedEventArgs.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// Announces a completed transition.
/// </summary>
/// <param name="previous">The state before the transition.</param>
/// <param name="current">The state after the transition.</param>
public sealed class StateChangedEventArgs(State previous, State current) : EventArgs
{
    /// <summary>Gets the state before the transition.</summary>
    public State Previous { get; } = previous;

    /// <summary>Gets the state after the transition.</summary>
    public State Current { get; } = current;
}
