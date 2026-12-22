// <copyright file="ThirdWingOption.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Crafting;

/// <summary>The special option of new third wings.</summary>
public enum ThirdWingOption
{
    /// <summary>The wings don't get one.</summary>
    None,

    /// <summary>A chance to ignore the defense of the target.</summary>
    IgnoreDefense,

    /// <summary>A chance to reflect the whole damage.</summary>
    ReflectDamage,

    /// <summary>A chance to restore the health.</summary>
    RestoreHealth,

    /// <summary>A chance to restore the mana.</summary>
    RestoreMana,
}
