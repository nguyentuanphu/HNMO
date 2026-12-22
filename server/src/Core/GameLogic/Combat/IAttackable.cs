// <copyright file="IAttackable.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// Somebody on a map who can be attacked.
/// </summary>
public interface IAttackable : ILocateable, ICombatTarget
{
    /// <summary>Gets the magic effects.</summary>
    MagicEffectsList MagicEffectList { get; }

    /// <summary>Gets a value indicating whether monsters don't notice it, such as an invisible game master.</summary>
    bool IsInvisible { get; }

    /// <summary>Gets a value indicating whether a teleport is running. A walk stops then.</summary>
    bool IsTeleporting { get; }

    /// <summary>Gets what is known about the last death. A monster forgets it when it comes back to life.</summary>
    DeathInformation? LastDeath { get; }
}
