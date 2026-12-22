// <copyright file="EffectType.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Character;

/// <summary>
/// The effects which can be shown at an object.
/// </summary>
public enum EffectType
{
    /// <summary>No effect.</summary>
    Undefined,

    /// <summary>A shield potion was used.</summary>
    ShieldPotion,

    /// <summary>The level has risen.</summary>
    LevelUp,

    /// <summary>The shield broke, and the hit took much health.</summary>
    ShieldBurst,

    /// <summary>A swirl.</summary>
    Swirl,
}
