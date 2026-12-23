// <copyright file="IPetBehaviourChangedViewPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Pet;

using HNMO.DataModel.Entities;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions.Items;

/// <summary>
/// Shows what a pet does from now on.
/// </summary>
public interface IPetBehaviourChangedViewPlugIn : IViewPlugIn
{
    /// <summary>Shows what the pet does.</summary>
    /// <param name="pet">The pet.</param>
    /// <param name="behaviour">What it does.</param>
    /// <param name="target">The target, if it has one.</param>
    /// <returns>The task.</returns>
    ValueTask PetBehaviourChangedAsync(Item pet, PetBehaviour behaviour, IAttackable? target);
}
