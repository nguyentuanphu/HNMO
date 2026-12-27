// <copyright file="AdminRoutes.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared;

using HNMO.DataModel.Entities;

/// <summary>Route helpers for admin panel navigation.</summary>
public static class AdminRoutes
{
    /// <summary>Gets the route to a guild detail page.</summary>
    /// <param name="guildId">The guild ID.</param>
    /// <returns>The relative route.</returns>
    public static string Guild(Guid guildId) => $"guild/{guildId}";

    /// <summary>Gets the route to an alliance detail page.</summary>
    /// <param name="guildId">The guild ID.</param>
    /// <returns>The relative route.</returns>
    public static string Alliance(Guid guildId) => $"alliance/{guildId}";

    /// <summary>Gets the route to edit a character under an account.</summary>
    /// <param name="accountId">The account ID.</param>
    /// <param name="characterId">The character ID.</param>
    /// <returns>The relative route.</returns>
    public static string EditCharacter(Guid accountId, Guid characterId)
        => $"edit-account/{accountId}/{typeof(Character).FullName}/{characterId}";
}
