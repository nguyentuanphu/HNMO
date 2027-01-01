// <copyright file="BotGuildHandoff.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots;

using HNMO.Interfaces;
using Microsoft.Extensions.Logging;

/// <summary>
/// Handles removing a bot while it leads a guild:
/// hands leadership to a real player first (AssistantMaster, then BattleMaster, then by name),
/// keeps the bot and logs a warning if handoff fails, never deletes a guild with a real player,
/// and deletes bot-only guilds along with their master.
/// </summary>
public static class BotGuildHandoff
{
    /// <summary>Chooses the preferred real-player successor (AssistantMaster, then BattleMaster, then by name).</summary>
    /// <param name="members">All guild members (online or offline).</param>
    /// <returns>The chosen real-player successor, or <c>null</c> when the guild contains bots only.</returns>
    public static BotGuildMemberCandidate? SelectSuccessor(IEnumerable<BotGuildMemberCandidate> members)
    {
        ArgumentNullException.ThrowIfNull(members);
        return members
            .Where(m => m is not null && !m.IsBot)
            .OrderBy(m => GetPositionPriority(m.Position))
            .ThenBy(m => m.Name ?? string.Empty, StringComparer.OrdinalIgnoreCase)
            .ThenBy(m => m.CharacterId)
            .FirstOrDefault();
    }

    /// <summary>Prepares guild leadership handoff before removing a bot guild master.</summary>
    /// <param name="guildName">The guild name (for logging).</param>
    /// <param name="members">All guild members (online or offline).</param>
    /// <param name="transferLeadAsync">Callback transferring guild leadership to the chosen character ID.</param>
    /// <param name="logger">Logger receiving a warning when transfer fails.</param>
    /// <returns>The <see cref="BotGuildHandoffResult"/>.</returns>
    public static async ValueTask<BotGuildHandoffResult> PrepareBotMasterRemovalAsync(
        string guildName,
        IEnumerable<BotGuildMemberCandidate> members,
        Func<Guid, ValueTask<bool>> transferLeadAsync,
        ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(members);
        ArgumentNullException.ThrowIfNull(transferLeadAsync);
        ArgumentNullException.ThrowIfNull(logger);

        var successor = SelectSuccessor(members);
        if (successor is null)
        {
            return new BotGuildHandoffResult(true, true, null, null, string.Empty);
        }

        var transferred = false;
        try
        {
            transferred = await transferLeadAsync(successor.CharacterId).ConfigureAwait(false);
        }
#pragma warning disable CA1031 // Transfer failure must keep the bot and log a warning instead of deleting a guild with real players.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            logger.LogWarning(ex, "Could not hand off guild '{GuildName}' from bot master to real player '{PlayerName}'; keeping bot master.", guildName, successor.Name);
        }

        if (!transferred)
        {
            var warning = $"Guild '{guildName}' could not be handed off to '{successor.Name}'; bot master stays.";
            logger.LogWarning("{Warning}", warning);
            return new BotGuildHandoffResult(false, false, null, null, warning);
        }

        return new BotGuildHandoffResult(true, false, successor.CharacterId, successor.Name, string.Empty);
    }

    private static int GetPositionPriority(GuildPosition position) => position switch
    {
        GuildPosition.AssistantMaster => 0,
        GuildPosition.BattleMaster => 1,
        _ => 2,
    };
}
