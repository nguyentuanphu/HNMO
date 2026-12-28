// <copyright file="DiscordServerCheck.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Discord;

/// <summary>Permission and role hierarchy check for a Discord guild (§2.2, §5.6).</summary>
public sealed record DiscordServerCheck(
    IReadOnlyList<string> MissingPermissions,
    DiscordRoleState LinkedRoleState,
    DiscordRoleState GmRoleState);
