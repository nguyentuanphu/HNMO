// <copyright file="GuildInfo.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Services;

/// <summary>Resolved guild display info (§2.1.4).</summary>
/// <param name="Name">The guild name.</param>
/// <param name="PersistentId">The persistent guild ID.</param>
public sealed record GuildInfo(string Name, Guid PersistentId);
