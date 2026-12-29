// <copyright file="ArenaMode.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Arena;

/// <summary>Supported competitive battle modes in the Arena realm.</summary>
public enum ArenaMode : byte
{
    /// <summary>No mode selected.</summary>
    None = 0,

    /// <summary>Ranked 1v1 duel ladder.</summary>
    Duel1v1 = 1,

    /// <summary>Balanced 5v5 team battle.</summary>
    Team5v5 = 2,

    /// <summary>Free-for-all Battle Royale (last player standing / top kills).</summary>
    BattleRoyale = 3,

    /// <summary>Guild vs guild Arena war match.</summary>
    GuildWar = 4,
}
