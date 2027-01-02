// <copyright file="GuildCreateErrorDetail.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Guild;

/// <summary>
/// The reasons why a guild wasn't created.
/// </summary>
public enum GuildCreateErrorDetail : byte
{
    /// <summary>There is no error.</summary>
    None,

    /// <summary>There is already a guild with this name. It is also used for all other failures.</summary>
    GuildAlreadyExist,

    /// <summary>The character is already in a guild.</summary>
    AlreadyInGuild,
}
