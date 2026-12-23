// <copyright file="IPetAttackViewPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Pet;

using HNMO.DataModel.Entities;

/// <summary>
/// Shows the attack of a pet.
/// </summary>
/// <remarks>Nobody calls it yet: the raven which attacks by itself belongs to a later part.</remarks>
public interface IPetAttackViewPlugIn : IViewPlugIn
{
    /// <summary>Shows an attack.</summary>
    /// <param name="owner">The owner of the pet.</param>
    /// <param name="pet">The pet.</param>
    /// <param name="target">The target.</param>
    /// <param name="attackType">How it attacks.</param>
    /// <returns>The task.</returns>
    ValueTask ShowPetAttackAnimationAsync(IIdentifiable owner, Item pet, IAttackable target, PetAttackType attackType);
}
