// <copyright file="IBossRules.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Limits;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.NPC;

/// <summary>Knows the bosses of HNMO itself.</summary>
public interface IBossRules
{
    /// <summary>Determines whether a monster is one of these bosses.</summary>
    /// <param name="definition">The kind of monster.</param>
    /// <param name="monster">The monster, if it's a certain one.</param>
    /// <returns><c>true</c>, if it is.</returns>
    bool IsBoss(MonsterDefinition definition, Monster? monster);
}
