// <copyright file="IWalkerSubject.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// The object which a <see cref="Walker"/> moves.
/// </summary>
public interface IWalkerSubject
{
    /// <summary>Gets a value indicating whether the object can take a step, so it is alive and not teleporting.</summary>
    bool IsActive { get; }

    /// <summary>Moves the object to the end of a step and turns it. It must not wait for anything.</summary>
    /// <param name="step">The step.</param>
    void TakeStep(WalkingStep step);

    /// <summary>Gets the time which a step takes at the current speed.</summary>
    /// <param name="step">The step.</param>
    /// <returns>The time.</returns>
    TimeSpan GetStepDelay(WalkingStep step);

    /// <summary>Is called after each step.</summary>
    /// <param name="step">The step.</param>
    /// <param name="delay">The time which the step takes.</param>
    /// <returns>A task which ends when the observers of the step are done.</returns>
    ValueTask OnStepPerformedAsync(WalkingStep step, TimeSpan delay);

    /// <summary>Is called when an error ended a walk.</summary>
    /// <param name="exception">The error.</param>
    void OnWalkFailed(Exception exception);
}
