// <copyright file="MixResult.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Configuration.ItemCrafting;

/// <summary>
/// Tells what a crafting does with a required item.
/// </summary>
public enum MixResult
{
    /// <summary>The item disappears.</summary>
    Disappear = 0,

    /// <summary>The item stays as it is.</summary>
    StaysAsIs = 1,

    /// <summary>Chaos weapons and first wings are downgraded randomly.</summary>
    ChaosWeaponAndFirstWingsDowngradedRandom = 2,

    /// <summary>Third wings are downgraded randomly.</summary>
    ThirdWingsDowngradedRandom = 3,

    /// <summary>The item disappears and protects the referenced items.</summary>
    DisappearAndProtectReferencedItems = 4,

    /// <summary>The item stays and its level is lowered to the configured post-failure level.</summary>
    LevelLowered = 5,
}
