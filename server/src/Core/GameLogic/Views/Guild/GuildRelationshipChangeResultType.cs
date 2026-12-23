// <copyright file="GuildRelationshipChangeResultType.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Guild;

/// <summary>The result of changing a relation between two guilds.</summary>
public enum GuildRelationshipChangeResultType
{
    /// <summary>It didn't work.</summary>
    Failed,

    /// <summary>It worked.</summary>
    Success,

    /// <summary>The guild wasn't found.</summary>
    GuildNotFound,

    /// <summary>It's not possible during the castle siege.</summary>
    FailedDuringCastleSiege,

    /// <summary>The player may not do this.</summary>
    NoAuthorization,

    /// <summary>The guild is already in an alliance.</summary>
    AlreadyInAlliance,

    /// <summary>One of the guilds is already hostile to another one.</summary>
    AlreadyInHostility,

    /// <summary>There already is an alliance.</summary>
    GuildAllianceExists,

    /// <summary>There already is a hostile guild.</summary>
    HostileGuildExists,

    /// <summary>There is no alliance.</summary>
    GuildAllianceDoesNotExist,

    /// <summary>There is no such hostile guild.</summary>
    HostileGuildDoesNotExist,

    /// <summary>The guild doesn't lead the alliance.</summary>
    NotMasterOfGuildAlliance,

    /// <summary>It isn't a hostile guild.</summary>
    NotGuildRival,

    /// <summary>The conditions for an alliance aren't met.</summary>
    IncompleteRequirementsToCreateAlliance,

    /// <summary>The alliance is full.</summary>
    MaximumNumberOfGuildsInAllianceReached,

    /// <summary>It was refused, or another question is open.</summary>
    RequestCancelled,

    /// <summary>The master of the alliance is in no Gens family.</summary>
    AllianceMasterNotInGens,

    /// <summary>The guild master is in no Gens family.</summary>
    GuildMasterNotInGens,

    /// <summary>The two are in different Gens families.</summary>
    DifferentGens,
}
