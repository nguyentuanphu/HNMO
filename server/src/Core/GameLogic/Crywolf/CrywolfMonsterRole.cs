// <copyright file="CrywolfMonsterRole.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Crywolf;

/// <summary>What a monster is in the army of Balgass.</summary>
public enum CrywolfMonsterRole
{
    /// <summary>It follows a leader, who can bring it back.</summary>
    Soldier,

    /// <summary>It leads a group.</summary>
    Leader,

    /// <summary>It never walks, and shoots at a place of the fortress. Its leader can bring it back, too.</summary>
    Ballista,
}
