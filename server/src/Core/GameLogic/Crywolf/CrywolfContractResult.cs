// <copyright file="CrywolfContractResult.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Crywolf;

/// <summary>What comes of the try to begin a contract. Unconfirmed: all names except for <see cref="LevelTooLow"/>.</summary>
public enum CrywolfContractResult
{
    /// <summary>It has begun.</summary>
    Success,

    /// <summary>There is no fight.</summary>
    NotActive,

    /// <summary>The fight is on another server.</summary>
    OtherServer,

    /// <summary>There is no such altar.</summary>
    UnknownAltar,

    /// <summary>Only elves can do that.</summary>
    WrongClass,

    /// <summary>The level is too low.</summary>
    LevelTooLow,

    /// <summary>The player sits on a mount.</summary>
    Mounted,

    /// <summary>The player is too far away.</summary>
    WrongPosition,

    /// <summary>The altar has a contract or none left, or the player has another altar.</summary>
    NotAvailable,

    /// <summary>The altar needs some time.</summary>
    Cooldown,
}
