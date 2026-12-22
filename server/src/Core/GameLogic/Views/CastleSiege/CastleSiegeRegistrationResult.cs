// <copyright file="CastleSiegeRegistrationResult.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.CastleSiege;

/// <summary>
/// The results of registering a guild for the castle siege.
/// </summary>
public enum CastleSiegeRegistrationResult : byte
{
    /// <summary>It failed.</summary>
    Failed = 0,

    /// <summary>The guild is registered.</summary>
    Success = 1,

    /// <summary>The guild was already registered.</summary>
    AlreadyRegistered = 2,

    /// <summary>The guild defends the castle.</summary>
    IsDefender = 3,

    /// <summary>The guild isn't valid.</summary>
    InvalidGuild = 4,

    /// <summary>The level of the guild master is too low.</summary>
    LevelInsufficient = 5,

    /// <summary>The player has no guild.</summary>
    NoGuild = 6,

    /// <summary>It isn't the time for it.</summary>
    NotRegistrationPeriod = 7,

    /// <summary>The guild has too few members.</summary>
    NotEnoughMembers = 8,
}
