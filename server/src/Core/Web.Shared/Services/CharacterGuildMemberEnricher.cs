// <copyright file="CharacterGuildMemberEnricher.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Services;

using HNMO.Web.Shared.Models;

/// <summary>Default <see cref="IGuildMemberEnricher"/> marking online characters from an active set (§1.1.1).</summary>
public sealed class CharacterGuildMemberEnricher(Func<IReadOnlySet<Guid>>? onlineIdsProvider = null) : IGuildMemberEnricher
{
    /// <inheritdoc />
    public Task<IReadOnlyList<GuildMemberViewItem>> EnrichAsync(IReadOnlyList<GuildMemberViewItem> members)
    {
        ArgumentNullException.ThrowIfNull(members);
        var online = onlineIdsProvider?.Invoke();
        if (online is null || online.Count == 0)
        {
            return Task.FromResult(members);
        }

        var enriched = members
            .Select(m => m with { IsOnline = online.Contains(m.CharacterId) })
            .ToList();
        return Task.FromResult<IReadOnlyList<GuildMemberViewItem>>(enriched);
    }
}
