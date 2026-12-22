// <copyright file="PetAttackType.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Pet;

/// <summary>
/// The ways in which a pet attacks.
/// </summary>
public enum PetAttackType
{
    /// <summary>It attacks one target.</summary>
    SingleTarget,

    /// <summary>It attacks all targets nearby.</summary>
    RangeAttack,
}
