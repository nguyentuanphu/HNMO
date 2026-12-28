// <copyright file="GuildMemberViewItem.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Models;

/// <summary>View model for guild member rows (§1.1.1).</summary>
/// <param name="CharacterId">The character ID.</param>
/// <param name="Name">The character name.</param>
/// <param name="Position">The guild position.</param>
/// <param name="IsOnline">Whether the member is currently online.</param>
public sealed record GuildMemberViewItem(Guid CharacterId, string Name, string Position, bool IsOnline);
