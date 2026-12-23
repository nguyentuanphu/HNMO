// <copyright file="PetBehaviour.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Items;

/// <summary>What a pet which can attack does.</summary>
public enum PetBehaviour
{
    /// <summary>It attacks nobody.</summary>
    Idle = 0,

    /// <summary>It attacks monsters nearby.</summary>
    AttackRandom = 1,

    /// <summary>It attacks what its owner attacks.</summary>
    AttackWithOwner = 2,

    /// <summary>It attacks one target which its owner chose.</summary>
    AttackTarget = 3,
}
