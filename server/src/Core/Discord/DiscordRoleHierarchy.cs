// <copyright file="DiscordRoleHierarchy.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Discord;

/// <summary>Role hierarchy evaluation for Discord role assignment (§5.6).</summary>
public static class DiscordRoleHierarchy
{
    /// <summary>Determines whether <paramref name="targetRoleName"/> can be assigned by any role in <paramref name="botRoles"/>.</summary>
    /// <param name="targetRoleName">The target role name (case-insensitive).</param>
    /// <param name="guildRoles">All roles in the guild.</param>
    /// <param name="botRoleIds">Role IDs currently held by the bot user.</param>
    /// <returns>The role state.</returns>
    public static DiscordRoleState Evaluate(
        string targetRoleName,
        IReadOnlyCollection<(ulong Id, string Name, int Position)> guildRoles,
        IReadOnlySet<ulong> botRoleIds)
    {
        ArgumentNullException.ThrowIfNull(guildRoles);
        ArgumentNullException.ThrowIfNull(botRoleIds);

        (ulong Id, string Name, int Position)? target = null;
        foreach (var role in guildRoles)
        {
            if (string.Equals(role.Name, targetRoleName, StringComparison.OrdinalIgnoreCase))
            {
                target = role;
                break;
            }
        }

        if (target is null)
        {
            return DiscordRoleState.Missing;
        }

        foreach (var role in guildRoles)
        {
            if (!botRoleIds.Contains(role.Id))
            {
                continue;
            }

            if (role.Position > target.Value.Position
                || (role.Position == target.Value.Position && role.Id < target.Value.Id))
            {
                return DiscordRoleState.Assignable;
            }
        }

        return DiscordRoleState.AboveBot;
    }
}
