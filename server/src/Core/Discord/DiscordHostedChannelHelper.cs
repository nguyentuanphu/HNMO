// <copyright file="DiscordHostedChannelHelper.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Discord;

using System.Text;
using HNMO.DataModel.Entities;

/// <summary>Hosted guild/alliance channel naming and 500-overwrite member sync (§5.7).</summary>
public static class DiscordHostedChannelHelper
{
    /// <summary>Discord hard cap on channel permission overwrites (§5.7).</summary>
    public const int MaximumPermissionOverwrites = 500;

    /// <summary>Builds the sanitized hosted channel name (<c>guild-...</c> or <c>alliance-...</c>) (§5.7).</summary>
    /// <param name="scope">The chat scope.</param>
    /// <param name="guildName">The guild name.</param>
    /// <returns>The channel name.</returns>
    public static string BuildChannelName(GuildChatScope scope, string guildName)
    {
        var prefix = scope == GuildChatScope.Alliance ? "alliance-" : "guild-";
        var sb = new StringBuilder(prefix.Length + (guildName?.Length ?? 0));
        sb.Append(prefix);
        if (!string.IsNullOrEmpty(guildName))
        {
            foreach (var ch in guildName)
            {
                sb.Append(char.IsLetterOrDigit(ch) ? char.ToLowerInvariant(ch) : '-');
            }
        }

        return sb.ToString().TrimEnd('-');
    }

    /// <summary>Computes prioritized member overwrites to add within Discord's 500-overwrite cap (§5.7).</summary>
    /// <param name="nonUserAndBotOverwriteCount">Existing role/@everyone/bot overwrite count.</param>
    /// <param name="remainingCurrentMemberCount">Existing member overwrites kept.</param>
    /// <param name="missingLinkedMembers">Missing linked members (<c>UserId</c>, <c>IsModerator</c>).</param>
    /// <returns>Accepted members (moderator first, then ascending userId) and overflow <c>NotFitting</c>.</returns>
    public static (IReadOnlyList<(ulong UserId, bool IsModerator)> Accepted, IReadOnlyList<ulong> NotFitting) PlanMemberAdditions(
        int nonUserAndBotOverwriteCount,
        int remainingCurrentMemberCount,
        IEnumerable<(ulong UserId, bool IsModerator)> missingLinkedMembers)
    {
        ArgumentNullException.ThrowIfNull(missingLinkedMembers);

        var freeSlots = Math.Max(MaximumPermissionOverwrites - nonUserAndBotOverwriteCount - remainingCurrentMemberCount, 0);
        var ordered = missingLinkedMembers
            .OrderByDescending(static m => m.IsModerator)
            .ThenBy(static m => m.UserId)
            .ToList();

        var accepted = ordered.Take(freeSlots).ToList();
        var notFitting = ordered.Skip(freeSlots).Select(static m => m.UserId).ToList();
        return (accepted, notFitting);
    }
}
