// <copyright file="GuildListItem.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Models;

/// <summary>Guild summary row for alliance and guild lists (§1.1.1).</summary>
/// <param name="Id">The guild ID.</param>
/// <param name="Name">The guild name.</param>
/// <param name="MasterName">The guild master character name.</param>
/// <param name="Score">The guild score.</param>
/// <param name="MemberCount">The member count.</param>
public sealed record GuildListItem(Guid Id, string Name, string MasterName, int Score, int MemberCount);
