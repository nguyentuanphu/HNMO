// <copyright file="GuildRoleAssignType.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Guild;

/// <summary>
/// The ways of giving a role in a guild.
/// </summary>
public enum GuildRoleAssignType : byte
{
    /// <summary>The usual way.</summary>
    Standard = 1,

    /// <summary>Another form of the usual way.</summary>
    StandardAlternate = 2,

    /// <summary>The direct way.</summary>
    Direct = 3,
}
