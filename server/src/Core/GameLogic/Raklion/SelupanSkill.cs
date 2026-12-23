// <copyright file="SelupanSkill.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Raklion;

/// <summary>The skills of Selupan, with their numbers for the client.</summary>
/// <remarks>Unconfirmed: all numbers except the one of <see cref="Fall"/>. They follow it in the order in which the specification names the skills.</remarks>
public enum SelupanSkill : ushort
{
    /// <summary>Selupan falls onto the ground.</summary>
    Fall = 0xD5,

    /// <summary>Poison.</summary>
    Poison,

    /// <summary>A storm of ice.</summary>
    IceStorm,

    /// <summary>A strike which pushes the players away.</summary>
    IceStrike,

    /// <summary>Selupan goes to a player.</summary>
    Teleport,

    /// <summary>The players freeze.</summary>
    Freeze,

    /// <summary>Selupan heals itself.</summary>
    Heal,

    /// <summary>Selupan calls other monsters.</summary>
    Summon,

    /// <summary>Selupan can't be hurt.</summary>
    Invincibility,
}
