// <copyright file="DiscordRoleHierarchy.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.Discord;

/// <summary>
/// Minimal representation of a Discord guild role used for hierarchy evaluation.
/// </summary>
/// <param name="Id">The role snowflake ID (smaller ID means older role on tie).</param>
/// <param name="Name">The role name.</param>
/// <param name="Position">The role position index.</param>
public readonly record struct DiscordRoleDescriptor(ulong Id, string Name, int Position);

/// <summary>
/// Evaluates Discord role assignability relative to the bot's roles (spec §5.6).
/// </summary>
public static class DiscordRoleHierarchy
{
    /// <summary>
    /// Determines whether <paramref name="botRoles"/> can manage the role named <paramref name="targetRoleName"/>.
    /// </summary>
    /// <param name="guildRoles">All roles on the Discord guild.</param>
    /// <param name="botRoleIds">Role IDs currently assigned to the bot user.</param>
    /// <param name="targetRoleName">Target role name (case-insensitive).</param>
    /// <returns>The resolved <see cref="DiscordRoleState"/>.</returns>
    public static DiscordRoleState Check(
        IReadOnlyCollection<DiscordRoleDescriptor> guildRoles,
        IReadOnlySet<ulong> botRoleIds,
        string targetRoleName)
    {
        ArgumentNullException.ThrowIfNull(guildRoles);
        ArgumentNullException.ThrowIfNull(botRoleIds);

        var target = guildRoles.FirstOrDefault(r => string.Equals(r.Name, targetRoleName, StringComparison.OrdinalIgnoreCase));
        if (target.Id == 0 && string.IsNullOrEmpty(target.Name))
        {
            return DiscordRoleState.Missing;
        }

        foreach (var role in guildRoles)
        {
            if (botRoleIds.Contains(role.Id) && IsHigher(role, target))
            {
                return DiscordRoleState.Assignable;
            }
        }

        return DiscordRoleState.AboveBot;
    }

    /// <summary>
    /// Returns <see langword="true"/> if <paramref name="candidate"/> outranks <paramref name="target"/>
    /// (higher position, or equal position with smaller/older snowflake ID).
    /// </summary>
    /// <param name="candidate">The candidate role.</param>
    /// <param name="target">The target role.</param>
    /// <returns>Whether <paramref name="candidate"/> is strictly higher.</returns>
    public static bool IsHigher(DiscordRoleDescriptor candidate, DiscordRoleDescriptor target) =>
        candidate.Position > target.Position
        || (candidate.Position == target.Position && candidate.Id < target.Id);
}
