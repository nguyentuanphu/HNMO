// <copyright file="AttackSpeedSource.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

/// <summary>Which speed of a player counts for a skill.</summary>
public enum AttackSpeedSource
{
    /// <summary>The attack speed.</summary>
    AttackSpeed,

    /// <summary>The speed of magic.</summary>
    MagicSpeed,
}
