// <copyright file="GuildRelationship.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

/// <summary>The relationship of two guilds.</summary>
public enum GuildRelationship
{
    /// <summary>They have none.</summary>
    None = 0,

    /// <summary>They are in the same alliance.</summary>
    Union = 1,

    /// <summary>They are rivals.</summary>
    Rival = 2,
}
