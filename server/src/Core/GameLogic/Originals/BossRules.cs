// <copyright file="BossRules.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Limits;
using HNMO.GameLogic.NPC;

/// <summary>A stand-in for the bosses of HNMO: there are none.</summary>
public sealed class BossRules : IBossRules
{
    /// <summary>Gets the only instance.</summary>
    public static BossRules Instance { get; } = new();

    /// <inheritdoc />
    public bool IsBoss(MonsterDefinition definition, Monster? monster) => false;
}
