// <copyright file="SelupanSkill.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Raklion;

/// <summary>The skills of Selupan, with the numbers of their animations.</summary>
public enum SelupanSkill : ushort
{
    /// <summary>Poison on everybody around the target.</summary>
    Poison = 34,

    /// <summary>A storm of ice on everybody around the target.</summary>
    IceStorm = 35,

    /// <summary>A strike which pushes everybody around the target away.</summary>
    IceStrike = 36,

    /// <summary>Selupan falls onto the ground.</summary>
    Fall = 37,

    /// <summary>Selupan calls its helpers.</summary>
    Summon = 38,

    /// <summary>Selupan heals itself.</summary>
    Heal = 39,

    /// <summary>The target freezes.</summary>
    Freeze = 40,

    /// <summary>Selupan goes to another place.</summary>
    Teleport = 41,

    /// <summary>Nobody can hurt Selupan.</summary>
    Invincibility = 42,
}
