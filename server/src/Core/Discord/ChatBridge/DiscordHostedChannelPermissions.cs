// <copyright file="DiscordHostedChannelPermissions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.Discord;

using HNMO.DataModel.Entities;

/// <summary>
/// Permission state describing a tri-state overwrite bit.
/// </summary>
public enum DiscordOverwriteState
{
    /// <summary>Not explicitly allowed or denied.</summary>
    Inherit = 0,

    /// <summary>Explicitly allowed.</summary>
    Allow = 1,

    /// <summary>Explicitly denied.</summary>
    Deny = 2,
}

/// <summary>
/// Planned user permission overwrite change for a hosted guild/alliance channel.
/// </summary>
/// <param name="UserId">Discord user snowflake ID.</param>
/// <param name="Allow">Raw Discord permission bitmask to allow (68608 member, 76800 moderator).</param>
/// <param name="Deny">Raw Discord permission bitmask to deny.</param>
/// <param name="CanManageMessages">Explicit ManageMessages state.</param>
public sealed record DiscordUserOverwriteChange(
    ulong UserId,
    ulong Allow,
    ulong Deny,
    DiscordOverwriteState CanManageMessages);

/// <summary>
/// Computed diff to reconcile hosted channel member overwrites within Discord's 500-overwrite cap.
/// </summary>
/// <param name="Removals">User IDs whose overwrites should be dropped.</param>
/// <param name="Changes">Overwrites to add or update.</param>
/// <param name="NotFitting">Linked member user IDs that did not fit within the 500-overwrite limit.</param>
public sealed record DiscordHostedOverwritePlan(
    IReadOnlyList<ulong> Removals,
    IReadOnlyList<DiscordUserOverwriteChange> Changes,
    IReadOnlyList<ulong> NotFitting);

/// <summary>
/// Naming and permission-overwrite planning rules for hosted guild and alliance channels (spec §5.7).
/// </summary>
public static class DiscordHostedChannelPermissions
{
    /// <summary>Discord hard cap on permission overwrites per channel.</summary>
    public const int MaximumPermissionOverwrites = 500;

    /// <summary>Member allow bitmask: ViewChannel (1024) | SendMessages (2048) | ReadMessageHistory (65536) = 68608.</summary>
    public const ulong MemberAllowBits = (1UL << 10) | (1UL << 11) | (1UL << 16);

    /// <summary>Moderator allow bitmask: MemberAllowBits | ManageMessages (8192) = 76800.</summary>
    public const ulong ModeratorAllowBits = MemberAllowBits | (1UL << 13);

    /// <summary>
    /// Formats a hosted channel name (<c>guild-&lt;slug&gt;</c> or <c>alliance-&lt;slug&gt;</c>).
    /// </summary>
    /// <param name="scope">Guild or alliance scope.</param>
    /// <param name="guildName">Display guild name.</param>
    /// <returns>Sanitized lowercase channel name.</returns>
    public static string BuildChannelName(GuildChatScope scope, string guildName)
    {
        ArgumentNullException.ThrowIfNull(guildName);
        var prefix = scope == GuildChatScope.Alliance ? "alliance-" : "guild-";
        var slug = new StringBuilder(guildName.Length);
        foreach (var ch in guildName)
        {
            slug.Append(char.IsLetterOrDigit(ch) ? char.ToLowerInvariant(ch) : '-');
        }

        return prefix + slug.ToString().TrimEnd('-');
    }

    /// <summary>
    /// Computes removals, additions/updates, and overflow users respecting the 500-overwrite cap
    /// and prioritizing the moderator overwrite first, then ascending user ID.
    /// </summary>
    /// <param name="nonUserAndBotOverwriteCount">Count of role/bot overwrites occupying slots.</param>
    /// <param name="currentUserOverwrites">Currently present member user overwrite IDs.</param>
    /// <param name="desiredMemberUserIds">Linked member user IDs who should have access.</param>
    /// <param name="moderatorUserId">Optional linked guild master / alliance master user ID.</param>
    /// <returns>The computed overwrite plan.</returns>
    public static DiscordHostedOverwritePlan Plan(
        int nonUserAndBotOverwriteCount,
        IReadOnlyDictionary<ulong, ulong> currentUserOverwrites,
        IReadOnlySet<ulong> desiredMemberUserIds,
        ulong? moderatorUserId)
    {
        ArgumentNullException.ThrowIfNull(currentUserOverwrites);
        ArgumentNullException.ThrowIfNull(desiredMemberUserIds);

        var removals = currentUserOverwrites.Keys
            .Where(userId => !desiredMemberUserIds.Contains(userId))
            .OrderBy(static id => id)
            .ToList();

        var remainingCurrentCount = currentUserOverwrites.Count - removals.Count;
        var freeSlots = Math.Max(MaximumPermissionOverwrites - nonUserAndBotOverwriteCount - remainingCurrentCount, 0);

        var changes = new List<DiscordUserOverwriteChange>();
        var notFitting = new List<ulong>();

        // Update existing members if their moderator privilege changed.
        foreach (var userId in currentUserOverwrites.Keys.Where(desiredMemberUserIds.Contains).OrderBy(static id => id))
        {
            var isMod = moderatorUserId == userId;
            var expectedAllow = isMod ? ModeratorAllowBits : MemberAllowBits;
            if (currentUserOverwrites[userId] != expectedAllow)
            {
                changes.Add(BuildChange(userId, isMod));
            }
        }

        // Prioritize moderator first, then ascending user ID for newly missing members.
        var missingMembers = desiredMemberUserIds
            .Where(id => !currentUserOverwrites.ContainsKey(id))
            .OrderByDescending(id => moderatorUserId == id)
            .ThenBy(static id => id);

        foreach (var userId in missingMembers)
        {
            if (freeSlots > 0)
            {
                changes.Add(BuildChange(userId, moderatorUserId == userId));
                freeSlots--;
            }
            else
            {
                notFitting.Add(userId);
            }
        }

        return new DiscordHostedOverwritePlan(removals, changes, notFitting);
    }

    private static DiscordUserOverwriteChange BuildChange(ulong userId, bool isModerator) =>
        isModerator
            ? new DiscordUserOverwriteChange(userId, ModeratorAllowBits, 0, DiscordOverwriteState.Allow)
            : new DiscordUserOverwriteChange(userId, MemberAllowBits, 0, DiscordOverwriteState.Inherit);
}
