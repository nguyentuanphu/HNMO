// <copyright file="GuildService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Services;

using HNMO.Web.Shared.Models;

/// <summary>Default in-memory <see cref="IGuildService"/> implementation (§2.1.4).</summary>
public sealed class GuildService : IGuildService
{
    /// <inheritdoc />
    public Task<IReadOnlyList<GuildListItem>> GetGuildsAsync()
        => Task.FromResult<IReadOnlyList<GuildListItem>>([]);

    /// <inheritdoc />
    public Task<AllianceDetails?> GetAllianceAsync(Guid guildId)
        => Task.FromResult<AllianceDetails?>(null);
}
