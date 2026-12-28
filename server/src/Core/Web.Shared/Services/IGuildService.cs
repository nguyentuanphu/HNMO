// <copyright file="IGuildService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Services;

using HNMO.Web.Shared.Models;

/// <summary>Provides guild and alliance lookup operations (§2.1.4).</summary>
public interface IGuildService
{
    /// <summary>Lists guilds with summary counts.</summary>
    /// <returns>The guild summaries.</returns>
    Task<IReadOnlyList<GuildListItem>> GetGuildsAsync();

    /// <summary>Gets alliance details for <paramref name="guildId"/>.</summary>
    /// <param name="guildId">The guild ID.</param>
    /// <returns>The alliance details, or <c>null</c> if not found.</returns>
    Task<AllianceDetails?> GetAllianceAsync(Guid guildId);
}
