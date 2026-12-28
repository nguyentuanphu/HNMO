// <copyright file="IGuildMemberEnricher.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Services;

using HNMO.Web.Shared.Models;

/// <summary>Enriches guild member view rows with online status or character metadata (§1.1.1).</summary>
public interface IGuildMemberEnricher
{
    /// <summary>Enriches <paramref name="members"/>.</summary>
    /// <param name="members">The guild member rows.</param>
    /// <returns>The enriched rows.</returns>
    Task<IReadOnlyList<GuildMemberViewItem>> EnrichAsync(IReadOnlyList<GuildMemberViewItem> members);
}
