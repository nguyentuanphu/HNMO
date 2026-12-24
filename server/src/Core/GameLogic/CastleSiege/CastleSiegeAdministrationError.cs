// <copyright file="CastleSiegeAdministrationError.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CastleSiege;

/// <summary>Why something wasn't changed by the administration of the castle siege.</summary>
public enum CastleSiegeAdministrationError
{
    /// <summary>Nothing is wrong.</summary>
    None,

    /// <summary>There is no such state.</summary>
    InvalidState,

    /// <summary>The siege isn't ready, or there is none.</summary>
    NotInitialized,

    /// <summary>The name of the guild is missing.</summary>
    GuildNameRequired,

    /// <summary>The game doesn't belong to a server which knows the guilds.</summary>
    GameServerContextRequired,

    /// <summary>There is no such guild.</summary>
    GuildNotFound,

    /// <summary>The owner can't be changed during the battle.</summary>
    OwnerChangeDuringBattle,

    /// <summary>The week can't begin anew as long as the castle is ready for the battle.</summary>
    ResetDuringActiveSiege,

    /// <summary>A tax is too high or negative.</summary>
    TaxOutOfRange,

    /// <summary>The taxes can't be changed during the battle.</summary>
    TaxChangeDuringBattle,

    /// <summary>The treasury can't be cleared during the battle.</summary>
    TributeClearDuringBattle,

    /// <summary>Registrations can only be removed as long as guilds or marks are registered.</summary>
    RegistrationChangeOutsideRegistration,

    /// <summary>The guild isn't registered.</summary>
    RegistrationMissing,

    /// <summary>The server wasn't found.</summary>
    GameServerUnavailable,

    /// <summary>The server runs in another process.</summary>
    AllInOneDeploymentRequired,

    /// <summary>The plug-in is switched off.</summary>
    PlugInInactive,
}
