// <copyright file="AdminRoutes.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared;

using HNMO.DataModel.Entities;

/// <summary>
/// Centralized route templates of the admin panel. Pages and link components
/// should build their hrefs through these helpers instead of duplicating route strings.
/// </summary>
public static class AdminRoutes
{
    /// <summary>
    /// Gets the route of the guild detail page.
    /// </summary>
    /// <param name="guildId">The persistent identifier of the guild.</param>
    /// <returns>The route of the guild detail page.</returns>
    public static string Guild(Guid guildId) => $"guild/{guildId}";

    /// <summary>
    /// Gets the route of the alliance page.
    /// </summary>
    /// <param name="guildId">The persistent identifier of the alliance master guild.</param>
    /// <returns>The route of the alliance page.</returns>
    public static string Alliance(Guid guildId) => $"alliance/{guildId}";

    /// <summary>
    /// Gets the route of the account edit page.
    /// </summary>
    /// <param name="accountId">The identifier of the account in the database of the panel's season.</param>
    /// <returns>The route of the account edit page.</returns>
    public static string EditAccount(Guid accountId) => $"edit-account/{accountId}/{typeof(Account).FullName}/{accountId}";

    /// <summary>
    /// Gets the route which opens the panel's own season of an account, found by its login name.
    /// </summary>
    /// <param name="loginName">The login name.</param>
    /// <returns>The route.</returns>
    public static string EditSeasonAccount(string loginName) => $"accounts/{Uri.EscapeDataString(loginName)}/season";

    /// <summary>
    /// Gets the route of the character edit page.
    /// </summary>
    /// <param name="accountId">The identifier of the account the character belongs to.</param>
    /// <param name="characterId">The identifier of the character.</param>
    /// <returns>The route of the character edit page.</returns>
    public static string EditCharacter(Guid accountId, Guid characterId) => $"edit-account/{accountId}/{typeof(Character).FullName}/{characterId}";
}
