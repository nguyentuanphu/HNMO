// <copyright file="GuildNames.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Services;

using HNMO.Web.Shared.Models;

/// <summary>Resolves guild display names and persistent IDs (§2.1.4).</summary>
public static class GuildNames
{
    /// <summary>Resolves a <see cref="GuildInfo"/> for <paramref name="guildId"/> from <paramref name="guildService"/>.</summary>
    /// <param name="guildService">The guild service.</param>
    /// <param name="guildId">The guild ID.</param>
    /// <returns>The resolved guild info, or <c>null</c> if not found.</returns>
    public static async Task<GuildInfo?> ResolveAsync(IGuildService guildService, Guid guildId)
    {
        ArgumentNullException.ThrowIfNull(guildService);
        var guilds = await guildService.GetGuildsAsync().ConfigureAwait(false);
        var match = guilds.FirstOrDefault(g => g.Id == guildId);
        return match is null ? null : new GuildInfo(match.Name, match.Id);
    }
}
