// <copyright file="CustomModuleCombatContext.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CustomModules;

/// <summary>Combat mode evaluated for PvM-only custom module rank bonuses and transform rings.</summary>
public enum CustomModuleCombatContext
{
    /// <summary>Player versus monster combat (the only mode permitting PvM rank bonuses and transform rings).</summary>
    PvM,

    /// <summary>Player killing / open-field PvP.</summary>
    Pk,

    /// <summary>Player versus player duel.</summary>
    Duel,

    /// <summary>Castle Siege PvP combat.</summary>
    CastleSiege,

    /// <summary>Guild War PvP combat.</summary>
    GuildWar,

    /// <summary>Cross-host Arena PvP combat.</summary>
    Arena,
}
