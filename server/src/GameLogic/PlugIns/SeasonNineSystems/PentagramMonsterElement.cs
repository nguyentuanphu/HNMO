// <copyright file="PentagramMonsterElement.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.SeasonNineSystems;

/// <summary>The Season 9 element of a monster (admin setting).</summary>
public sealed class PentagramMonsterElement
{
    /// <summary>Gets or sets the monster definition number.</summary>
    public int MonsterNumber { get; set; }

    /// <summary>Gets or sets the element (0: none, 1-5: fixed element, 6: random 1-5 per spawn).</summary>
    public PentagramElement Element { get; set; }

    /// <summary>Gets or sets the minimum elemental attack damage of the monster.</summary>
    public int DamageMin { get; set; }

    /// <summary>Gets or sets the maximum elemental attack damage of the monster.</summary>
    public int DamageMax { get; set; }

    /// <summary>Gets or sets the elemental attack success rate of the monster.</summary>
    public int AttackRate { get; set; }

    /// <summary>Gets or sets the elemental defense success rate of the monster.</summary>
    public int DefenseRate { get; set; }

    /// <summary>Gets or sets the elemental defense of the monster.</summary>
    public int Defense { get; set; }
}
