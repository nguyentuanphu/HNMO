// <copyright file="DamageAttributes.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// Describes a hit.
/// </summary>
[Flags]
public enum DamageAttributes
{
    /// <summary>A hit without anything special, or a miss.</summary>
    Undefined = 0,

    /// <summary>The defense was ignored.</summary>
    IgnoreDefense = 1,

    /// <summary>An excellent hit.</summary>
    Excellent = 2,

    /// <summary>A critical hit.</summary>
    Critical = 4,

    /// <summary>A hit which completed a combo.</summary>
    Combo = 8,

    /// <summary>A hit with double damage.</summary>
    Double = 16,

    /// <summary>Damage of poison.</summary>
    Poison = 32,

    /// <summary>Reflected damage.</summary>
    Reflected = 64,

    /// <summary>A hit of a quick sequence. Missing: no skill sets it yet.</summary>
    StreakHit = 128,

    /// <summary>The last hit of a quick sequence. Missing: no skill sets it yet.</summary>
    StreakFinalHit = 256,

    /// <summary>A hit with triple damage. Missing: no skill sets it yet.</summary>
    Triple = 512,
}
