// <copyright file="IPetCommandManager.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Pet;

using HNMO.GameLogic.PlayerActions.Items;

/// <summary>Leads the pet of a player which can attack.</summary>
/// <remarks>Missing: the one for the dark raven belongs to the plug-ins. Without it, orders to a raven do nothing.</remarks>
public interface IPetCommandManager
{
    /// <summary>Gets what the pet does.</summary>
    PetBehaviour Behaviour { get; }

    /// <summary>Gets the target, if there is one.</summary>
    IAttackable? Target { get; }

    /// <summary>Tells the pet what to do.</summary>
    /// <param name="newBehaviour">What to do.</param>
    /// <param name="target">The target, if one was chosen.</param>
    /// <returns>The task.</returns>
    ValueTask SetBehaviourAsync(PetBehaviour newBehaviour, IAttackable? target);

    /// <summary>Is called when the pet is put on.</summary>
    void Start();

    /// <summary>Is called when the pet is taken off.</summary>
    void Stop();
}
