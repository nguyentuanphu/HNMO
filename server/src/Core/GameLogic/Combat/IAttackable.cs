// <copyright file="IAttackable.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// Somebody on a map who can be attacked.
/// </summary>
public interface IAttackable : ILocateable, ICombatTarget
{
    /// <summary>Gets a value indicating whether a teleport is running. Nobody can be hit meanwhile.</summary>
    bool IsTeleporting { get; }

    /// <summary>Gets what is known about the last death, or <c>null</c> if there was none.</summary>
    DeathInformation? LastDeath { get; }
}
