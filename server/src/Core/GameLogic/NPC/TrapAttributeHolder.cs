// <copyright file="TrapAttributeHolder.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.NPC;

using HNMO.DataModel.Configuration;

/// <summary>
/// The attributes of a trap. It has the same fixed factors as a monster.
/// </summary>
/// <param name="definition">The kind of trap.</param>
public class TrapAttributeHolder(MonsterDefinition definition) : MonsterAttributeHolder(definition);
