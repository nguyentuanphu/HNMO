// <copyright file="CastleSiegeHuntZoneAccessType.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.CastleSiege;

/// <summary>
/// The rights of a player at the hunting zone of the castle.
/// </summary>
public enum CastleSiegeHuntZoneAccessType : byte
{
    /// <summary>The rights couldn't be found.</summary>
    Failed = 0,

    /// <summary>The player is a guest.</summary>
    Guest = 1,

    /// <summary>The player belongs to the alliance which owns the castle.</summary>
    OwnerAllianceMember = 2,

    /// <summary>The player is the master of the guild which owns the castle.</summary>
    OwnerGuildMaster = 3,
}
