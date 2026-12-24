// <copyright file="CrywolfContractResult.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Crywolf;

/// <summary>What comes of the try to begin a contract. Unconfirmed: all names except for <see cref="LevelTooLow"/>.</summary>
public enum CrywolfContractResult
{
    /// <summary>It has begun.</summary>
    Success,

    /// <summary>There is no fight, at least not on this server.</summary>
    NotActive,

    /// <summary>There is no such altar.</summary>
    UnknownAltar,

    /// <summary>Only elves can do that.</summary>
    WrongClass,

    /// <summary>The level is too low.</summary>
    LevelTooLow,

    /// <summary>The player sits on a mount.</summary>
    Mounted,

    /// <summary>The player doesn't stand on the altar.</summary>
    WrongPosition,

    /// <summary>The altar has a contract or none left.</summary>
    NotAvailable,

    /// <summary>The altar needs some time.</summary>
    Cooldown,
}
