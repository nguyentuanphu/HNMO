// <copyright file="CastleSiegeParticipantTracker.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CastleSiege;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlugIns.EventRewards;
using HNMO.Persistence;

/// <summary>
/// Tracks Castle Siege participation and awards the configured post-battle rewards.
/// </summary>
public static class CastleSiegeParticipantTracker
{
    /// <summary>
    /// Records participation for players on the Castle Siege map.
    /// </summary>
    /// <param name="context">The Castle Siege context.</param>
    /// <param name="utcNow">The current UTC time.</param>
    /// <returns>A task that represents the asynchronous tracking operation.</returns>
    public static async ValueTask TrackAsync(CastleSiegeContext context, DateTime utcNow)
    {
        if (context.CurrentState != CastleSiegeState.Start
            || context.Configuration.CastleSiegeMapDefinition is null)
        {
            return;
        }

        foreach (var player in context.GetSiegePlayers())
        {
            UpdateParticipant(context, player, utcNow, true, false);
        }
    }

    /// <summary>
    /// Awards eligible participants and increases the winning alliance's guild scores.
    /// </summary>
    /// <param name="context">The Castle Siege context.</param>
    /// <remarks>
    /// The prize is given to eligible participants who are online on any game server of the season.
    /// Guild-score awarding runs once, on the game server which runs the siege.
    /// </remarks>
    /// <returns>A task that represents the asynchronous reward operation.</returns>
    public static async ValueTask AwardRewardsAsync(CastleSiegeContext context)
    {
        var eligibleParticipants = context.ParticipantTracking.Values
            .Where(participant => participant.ParticipationTime.TotalSeconds >= context.Configuration.ParticipantRewardMinSeconds)
            .ToList();
        var onlinePlayers = (await context.GetPlayersOfAllServersAsync().ConfigureAwait(false))
            .Where(player => player.SelectedCharacter is not null)
            .GroupBy(player => player.SelectedCharacter!.Id)
            .ToDictionary(group => group.Key, group => group.First());

        if (context.Configuration.RewardItemDefinition is { IsActive: false } inactiveReward)
        {
            context.GameContext.LoggerFactory.CreateLogger(typeof(CastleSiegeParticipantTracker)).LogWarning(
                "Castle siege: the reward item {Group} {Number} is unavailable in this realm; {Count} participants don't get it.",
                inactiveReward.Group,
                inactiveReward.Number,
                eligibleParticipants.Count);
        }
        else if (context.Configuration.RewardItemDefinition is { } rewardDefinition)
        {
            var queuedCharacterIds = new List<Guid>();
            foreach (var participant in eligibleParticipants)
            {
                if (onlinePlayers.TryGetValue(participant.CharacterId, out var player)
                    && await CastleSiegeRewardDelivery
                        .TryAddToInventoryAsync(player, rewardDefinition)
                        .ConfigureAwait(false))
                {
                    continue;
                }

                queuedCharacterIds.Add(participant.CharacterId);
            }

            if (queuedCharacterIds.Count > 0)
            {
                await CastleSiegeRewardDelivery
                    .QueueAsync(context.GameContext, queuedCharacterIds, rewardDefinition)
                    .ConfigureAwait(false);
            }
        }

        if (context.GameContext is not IGameServerContext gameServerContext
            || context.GetBattleOwner() is not { } ownerGuild)
        {
            return;
        }

        foreach (var guild in context.FinalGuildList.Values.Where(guild => guild.Side == ownerGuild.Side))
        {
            var score = guild.PersistentGuildId == ownerGuild.PersistentGuildId
                ? context.Configuration.GuildScoreCastleSiege
                : context.Configuration.GuildScoreCastleSiegeMembers;
            if (score <= 0)
            {
                continue;
            }

            var runtimeGuildId = await gameServerContext.GuildServer
                .GetGuildIdAsync(guild.PersistentGuildId)
                .ConfigureAwait(false);
            if (runtimeGuildId == 0)
            {
                continue;
            }

            await gameServerContext.GuildServer.IncreaseGuildScoreAsync(runtimeGuildId, score).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Starts tracking a player who entered the Castle Siege map during the battle.
    /// </summary>
    /// <param name="context">The Castle Siege context.</param>
    /// <param name="player">The player.</param>
    /// <param name="utcNow">The current UTC time.</param>
    internal static void StartTracking(CastleSiegeContext context, Player player, DateTime utcNow)
    {
        if (context.CurrentState == CastleSiegeState.Start)
        {
            UpdateParticipant(context, player, utcNow, true, false);
        }
    }

    /// <summary>
    /// Completes the current tracking interval when a player leaves the Castle Siege map.
    /// </summary>
    /// <param name="context">The Castle Siege context.</param>
    /// <param name="player">The player.</param>
    /// <param name="utcNow">The current UTC time.</param>
    internal static void StopTracking(CastleSiegeContext context, Player player, DateTime utcNow)
    {
        if (context.CurrentState == CastleSiegeState.Start)
        {
            UpdateParticipant(context, player, utcNow, false, true);
        }
    }

    internal static async ValueTask<(IReadOnlyList<EventExtraPrizeService.ExtraPrizeRecipient> Winners, IReadOnlyList<EventExtraPrizeService.ExtraPrizeRecipient> AllFinishers)> BuildExtraPrizeRecipientsAsync(CastleSiegeContext context)
    {
        var eligible = context.ParticipantTracking.Values
            .Where(participant => participant.ParticipationTime.TotalSeconds >= context.Configuration.ParticipantRewardMinSeconds)
            .ToList();
        if (eligible.Count == 0)
        {
            return ([], []);
        }

        var onlinePlayers = (await context.GetPlayersOfAllServersAsync().ConfigureAwait(false))
            .Where(player => player.SelectedCharacter is not null)
            .GroupBy(player => player.SelectedCharacter!.Id)
            .ToDictionary(group => group.Key, group => group.First());

        var ownerGuild = context.GetBattleOwner();
        var winners = new List<EventExtraPrizeService.ExtraPrizeRecipient>();
        var allFinishers = new List<EventExtraPrizeService.ExtraPrizeRecipient>(eligible.Count);
        foreach (var participant in eligible)
        {
            onlinePlayers.TryGetValue(participant.CharacterId, out var onlinePlayer);
            var accountId = onlinePlayer?.Account is { } acc ? acc.GetId() : participant.AccountId;
            var loginName = onlinePlayer?.Account?.LoginName ?? participant.LoginName;
            var charName = onlinePlayer?.SelectedCharacter?.Name ?? participant.CharacterName;
            var entry = new EventExtraPrizeService.ExtraPrizeRecipient(onlinePlayer, accountId, loginName, charName);
            allFinishers.Add(entry);
            if (ownerGuild is not null && context.GetFinalGuild(participant.GuildId)?.Side == ownerGuild.Side)
            {
                winners.Add(entry);
            }
        }

        return (winners, allFinishers);
    }

    private static void UpdateParticipant(
        CastleSiegeContext context,
        Player player,
        DateTime utcNow,
        bool isTracking,
        bool allowPlayerOutsideSiegeMap)
    {
        if ((!allowPlayerOutsideSiegeMap
             && player.CurrentMap?.Definition.Number != context.Configuration.CastleSiegeMapDefinition?.Number)
            || player.SelectedCharacter is not { } character
            || player.GuildStatus is not { } guildStatus
            || (allowPlayerOutsideSiegeMap
                ? context.GetTrackedPlayerJoinSide(player)
                : context.GetPlayerJoinSide(player)) == CastleSiegeJoinSide.None)
        {
            return;
        }

        var accountId = player.Account is { } acc ? acc.GetId() : Guid.Empty;
        var loginName = player.Account?.LoginName ?? string.Empty;
        context.ParticipantTracking.AddOrUpdate(
            character.Id,
            _ => new CastleSiegeParticipant
            {
                CharacterId = character.Id,
                CharacterName = character.Name,
                GuildId = guildStatus.GuildId,
                AccountId = accountId,
                LoginName = loginName,
                LastUpdateUtc = utcNow,
                IsTracking = isTracking,
            },
            (_, participant) =>
            {
                var participationTime = participant.ParticipationTime;
                if (participant.IsTracking && utcNow > participant.LastUpdateUtc)
                {
                    participationTime += utcNow - participant.LastUpdateUtc;
                }

                return new CastleSiegeParticipant
                {
                    CharacterId = character.Id,
                    CharacterName = character.Name,
                    GuildId = guildStatus.GuildId,
                    AccountId = accountId != Guid.Empty ? accountId : participant.AccountId,
                    LoginName = !string.IsNullOrEmpty(loginName) ? loginName : participant.LoginName,
                    ParticipationTime = participationTime,
                    LastUpdateUtc = utcNow,
                    IsTracking = isTracking,
                };
            });
    }
}
