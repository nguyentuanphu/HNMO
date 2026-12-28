// <copyright file="AllianceDetails.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Models;

/// <summary>Alliance details model for guild/alliance pages (§2.1.4).</summary>
/// <param name="Master">The alliance master guild.</param>
/// <param name="Guilds">All member guilds in the alliance.</param>
public sealed record AllianceDetails(GuildListItem Master, IReadOnlyList<GuildListItem> Guilds);
