// <copyright file="GuildRelationshipType.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Guild;

/// <summary>The kind of a relation between two guilds.</summary>
public enum GuildRelationshipType
{
    /// <summary>It's not known.</summary>
    Undefined,

    /// <summary>They are allies.</summary>
    Alliance,

    /// <summary>They are hostile.</summary>
    Hostility,
}
