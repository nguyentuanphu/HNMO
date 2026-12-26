// <copyright file="GuildRelationshipChangeAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Guild;

using System.ComponentModel;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.Guild;
using HNMO.Interfaces;

/// <summary>
/// Action which handles guild relationship changes (alliance creation/removal and hostility).
/// </summary>
public class GuildRelationshipChangeAction
{
    /// <summary>
    /// Handles an incoming relationship change request from a guild master.
    /// Validates and forwards the request to the target guild master.
    /// </summary>
    /// <param name="player">The player requesting the relationship change.</param>
    /// <param name="targetPlayerId">The player id of the target guild master.</param>
    /// <param name="relationshipType">The type of relationship change (Alliance or Hostility).</param>
    /// <param name="requestType">The type of request (Join or Leave).</param>
    public async ValueTask RequestAsync(Player player, ushort targetPlayerId, GuildRelationshipType relationshipType, GuildRelationshipRequestType requestType)
    {
        var (success, guildData) = await this.CommonChecksAsync(player, targetPlayerId, relationshipType, requestType).ConfigureAwait(false);
        if (!success || guildData is null)
        {
            return;
        }

        var (sourceGuildId, serverContext, sourceGuild) = guildData;

        // Find the target player
        var targetPlayer = await player.GetObservingPlayerWithIdAsync(targetPlayerId).ConfigureAwait(false);
        if (targetPlayer?.GuildStatus is not { } targetGuildStatus
            || await serverContext.GuildServer.GetGuildAsync(targetGuildStatus.GuildId).ConfigureAwait(false) is not { Name: not null } targetGuild)
        {
            await player.InvokeViewPlugInAsync<IGuildRelationshipChangeResultPlugIn>(p => p.ShowResultAsync(relationshipType, requestType, GuildRelationshipChangeResultType.Failed, targetPlayerId)).ConfigureAwait(false);
            return;
        }

        if (targetGuildStatus.Position != GuildPosition.GuildMaster)
        {
            await player.InvokeViewPlugInAsync<IGuildRelationshipChangeResultPlugIn>(p => p.ShowResultAsync(relationshipType, requestType, GuildRelationshipChangeResultType.Failed, targetPlayerId)).ConfigureAwait(false);
            return;
        }

        if (relationshipType == GuildRelationshipType.Hostility)
        {
            if (requestType == GuildRelationshipRequestType.Join
                && (targetGuild.Hostility is not null || sourceGuild.Hostility is not null))
            {
                await player.InvokeViewPlugInAsync<IGuildRelationshipChangeResultPlugIn>(p => p.ShowResultAsync(relationshipType, requestType, GuildRelationshipChangeResultType.AlreadyInHostility, targetPlayerId)).ConfigureAwait(false);
                return;
            }

            if (requestType == GuildRelationshipRequestType.Leave
                && targetGuild.Hostility?.Name != sourceGuild.Name
                && sourceGuild.Hostility?.Name != targetGuild.Name)
            {
                await player.InvokeViewPlugInAsync<IGuildRelationshipChangeResultPlugIn>(p => p.ShowResultAsync(relationshipType, requestType, GuildRelationshipChangeResultType.HostileGuildDoesNotExist, targetPlayerId)).ConfigureAwait(false);
                return;
            }
        }

        if (relationshipType == GuildRelationshipType.Alliance
            && requestType == GuildRelationshipRequestType.Join)
        {
            if (targetGuild.AllianceGuild is not null)
            {
                await player.InvokeViewPlugInAsync<IGuildRelationshipChangeResultPlugIn>(p => p.ShowResultAsync(relationshipType, requestType, GuildRelationshipChangeResultType.AlreadyInAlliance, targetPlayerId)).ConfigureAwait(false);
                return;
            }

            if (sourceGuild.AllianceGuild is not null && sourceGuild.AllianceGuild != sourceGuild)
            {
                // Request is not done by the master of the alliance, but by the master of a sub-guild
                await player.InvokeViewPlugInAsync<IGuildRelationshipChangeResultPlugIn>(p => p.ShowResultAsync(relationshipType, requestType, GuildRelationshipChangeResultType.NoAuthorization, targetPlayerId)).ConfigureAwait(false);
                return;
            }

            // Check the maximum alliance size configured for this game version.
            // A value of 0 means no limit is configured (e.g. for game versions that pre-date alliances).
            var maxAllianceSize = (int)(player.Attributes?[Stats.MaximumAllianceSize] ?? 0);
            if (maxAllianceSize > 0)
            {
                var allianceGuilds = await serverContext.GuildServer.GetAllianceGuildsAsync(sourceGuildId).ConfigureAwait(false);

                // Compute the size of the alliance after the target guild would be added.
                // When there is no alliance yet (count == 0), the source guild itself is the first
                // member, so the resulting alliance would have 2 guilds (source + target).
                var sizeAfterAdding = allianceGuilds.Count == 0 ? 2 : allianceGuilds.Count + 1;
                if (sizeAfterAdding > maxAllianceSize)
                {
                    await player.InvokeViewPlugInAsync<IGuildRelationshipChangeResultPlugIn>(p => p.ShowResultAsync(relationshipType, requestType, GuildRelationshipChangeResultType.MaximumNumberOfGuildsInAllianceReached, targetPlayerId)).ConfigureAwait(false);
                    return;
                }
            }
        }

        if (Bots.BotFairnessRules.IsBot(targetPlayer))
        {
            // It never answers, so the player isn't kept waiting.
            await player.InvokeViewPlugInAsync<IGuildRelationshipChangeResultPlugIn>(p => p.ShowResultAsync(relationshipType, requestType, GuildRelationshipChangeResultType.RequestCancelled, targetPlayerId)).ConfigureAwait(false);
            return;
        }

        if (IsAskedForAnAnswer(targetPlayer))
        {
            // The guild master is still asked about another request, whose answer would count for this one then.
            // A request which is void or waits for too long is replaced.
            await player.InvokeViewPlugInAsync<IGuildRelationshipChangeResultPlugIn>(p => p.ShowResultAsync(relationshipType, requestType, GuildRelationshipChangeResultType.RequestCancelled, targetPlayerId)).ConfigureAwait(false);
            return;
        }

        if (player.GameContext.PlugInManager.GetPlugInPoint<IGuildRelationshipChangingPlugIn>() is { } plugInPoint)
        {
            var eventArgs = new CancelEventArgs();
            await plugInPoint.GuildRelationshipChangingAsync(player, targetPlayer, relationshipType, requestType, eventArgs).ConfigureAwait(false);
            if (eventArgs.Cancel)
            {
                return;
            }
        }

        // Store the pending request on the target player and ask for consent
        targetPlayer.PendingAllianceRequest = (player, relationshipType, requestType);
        targetPlayer.PendingAllianceRequestDetails = (DateTime.UtcNow, player.GetId(targetPlayer));
        await targetPlayer.InvokeViewPlugInAsync<IShowGuildRelationshipRequestPlugIn>(p => p.ShowRequestAsync(
            player,
            relationshipType,
            requestType)).ConfigureAwait(false);
    }

    /// <summary>
    /// Handles an incoming relationship leave request from a guild master.
    /// Validates the request and processes the leave action.
    /// </summary>
    /// <param name="player">The player requesting the relationship change.</param>
    /// <param name="targetGuildName">The name of the guild which should be removed. If <see langword="null"/>, then the own guild should be removed.</param>
    public async ValueTask RequestLeaveAllianceAsync(Player player, string? targetGuildName = null)
    {
        var (success, guildData) = await this.CommonChecksAsync(player, 0, GuildRelationshipType.Alliance, GuildRelationshipRequestType.Leave).ConfigureAwait(false);
        if (!success || guildData is null)
        {
            return;
        }

        var (sourceGuildId, serverContext, sourceGuild) = guildData;

        var targetGuildId = sourceGuildId;
        var leaveWithOwnGuild = string.IsNullOrEmpty(targetGuildName) || sourceGuild.Name == targetGuildName;
        if (!leaveWithOwnGuild)
        {
            if (!await serverContext.GuildServer.IsAllianceMasterAsync(sourceGuildId).ConfigureAwait(false))
            {
                await player.InvokeViewPlugInAsync<IGuildRelationshipChangeResultPlugIn>(p => p.ShowResultAsync(GuildRelationshipType.Alliance, GuildRelationshipRequestType.Leave, GuildRelationshipChangeResultType.NoAuthorization, null)).ConfigureAwait(false);
                return;
            }

            targetGuildId = await serverContext.GuildServer.GetGuildIdByNameAsync(targetGuildName!).ConfigureAwait(false);

            // Only a guild of the own alliance can be removed.
            var ownAlliance = await serverContext.GuildServer.GetAllianceGuildsAsync(sourceGuildId).ConfigureAwait(false);
            if (ownAlliance.All(guild => guild.Id != targetGuildId))
            {
                await player.InvokeViewPlugInAsync<IGuildRelationshipChangeResultPlugIn>(p => p.ShowResultAsync(GuildRelationshipType.Alliance, GuildRelationshipRequestType.Leave, GuildRelationshipChangeResultType.NoAuthorization, null)).ConfigureAwait(false);
                return;
            }
        }

        var removeSuccess = await serverContext.GuildServer.RemoveAllianceAsync(targetGuildId).ConfigureAwait(false);
        await player.InvokeViewPlugInAsync<IGuildRelationshipChangeResultPlugIn>(p => p.ShowRemoveResultAsync(removeSuccess)).ConfigureAwait(false);
    }

    /// <summary>
    /// Processes the response from the target guild master to an alliance request.
    /// </summary>
    /// <param name="player">The target guild master who is responding.</param>
    /// <param name="requesterId">The id of the player whose request is answered.</param>
    /// <param name="relationshipType">The type of relationship change (Alliance or Hostility).</param>
    /// <param name="requestType">The type of request (Join or Leave).</param>
    /// <param name="accepted">Whether the relationship change was accepted.</param>
    public async ValueTask ProcessResponseAsync(Player player, ushort requesterId, GuildRelationshipType relationshipType, GuildRelationshipRequestType requestType, bool accepted)
    {
        var pending = player.PendingAllianceRequest;
        var (requester, pendingRelationshipType, pendingRequestType) = pending;
        if (requester is not null && player.PendingAllianceRequestDetails.RequesterId != requesterId)
        {
            // A late answer to a request which was replaced in the meantime. It must not count for the current one.
            return;
        }

        player.PendingAllianceRequest = default;
        if (pendingRelationshipType != relationshipType || pendingRequestType != requestType)
        {
            // No pending request or mismatch in the request details, ignore the response, leave with default state
            return;
        }

        if (requester is null
            || requester.GuildStatus is not { } requesterGuildStatus
            || player.GuildStatus is not { } responderGuildStatus
            || player.GameContext is not IGameServerContext serverContext)
        {
            return;
        }

        var guildMasterId = player.GetId(requester);
        if (!accepted)
        {
            await requester.InvokeViewPlugInAsync<IGuildRelationshipChangeResultPlugIn>(p => p.ShowResultAsync(relationshipType, requestType, GuildRelationshipChangeResultType.RequestCancelled, guildMasterId)).ConfigureAwait(false);
            return;
        }

        var res = pending switch
        {
            (_, GuildRelationshipType.Alliance, GuildRelationshipRequestType.Join) =>
                 await serverContext.GuildServer.CreateAllianceAsync(requesterGuildStatus.GuildId, responderGuildStatus.GuildId).ConfigureAwait(false)
                 switch
                 {
                     AllianceCreationResult.Success => GuildRelationshipChangeResultType.Success,
                     AllianceCreationResult.MasterGuildNotFound or AllianceCreationResult.TargetGuildNotFound => GuildRelationshipChangeResultType.GuildNotFound,
                     AllianceCreationResult.TargetGuildAlreadyInAlliance => GuildRelationshipChangeResultType.AlreadyInAlliance,
                     AllianceCreationResult.MaximumAllianceSizeReached => GuildRelationshipChangeResultType.MaximumNumberOfGuildsInAllianceReached,
                     _ => GuildRelationshipChangeResultType.Failed,
                 },
            (_, GuildRelationshipType.Hostility, _) => await serverContext.GuildServer.SetHostilityAsync(requesterGuildStatus.GuildId, responderGuildStatus.GuildId, pendingRequestType == GuildRelationshipRequestType.Join).ConfigureAwait(false)
                ? GuildRelationshipChangeResultType.Success
                : GuildRelationshipChangeResultType.Failed,
            _ => GuildRelationshipChangeResultType.Failed,
        };

        await requester.InvokeViewPlugInAsync<IGuildRelationshipChangeResultPlugIn>(p => p.ShowResultAsync(relationshipType, requestType, res, guildMasterId)).ConfigureAwait(false);
        await player.InvokeViewPlugInAsync<IGuildRelationshipChangeResultPlugIn>(p => p.ShowResultAsync(relationshipType, requestType, res, guildMasterId)).ConfigureAwait(false);
    }

    /// <summary>
    /// Determines whether the player is still asked about a request. It is void when the requester left the game or its
    /// guild, and it doesn't keep the player busy for longer than <see cref="GuildRequestAction.AnswerTimeLimit"/>.
    /// </summary>
    private static bool IsAskedForAnAnswer(Player player)
        => player.PendingAllianceRequest.Player is { IsConnected: true, GuildStatus: not null }
            && DateTime.UtcNow - player.PendingAllianceRequestDetails.AskedAt < GuildRequestAction.AnswerTimeLimit;

    private async ValueTask<(bool Success, GuildData? GuildData)> CommonChecksAsync(Player player, ushort? targetPlayerId, GuildRelationshipType relationshipType, GuildRelationshipRequestType requestType)
    {
        if (IsAskedForAnAnswer(player))
        {
            // There is already a pending request, so we cannot process another one at the moment. This can happen with multiple requests from different players.
            await player.InvokeViewPlugInAsync<IGuildRelationshipChangeResultPlugIn>(p => p.ShowResultAsync(relationshipType, requestType, GuildRelationshipChangeResultType.RequestCancelled, targetPlayerId)).ConfigureAwait(false);
            return (false, null);
        }

        if (player.GuildStatus is not { } guildStatus
            || player.GameContext is not IGameServerContext serverContext)
        {
            await player.InvokeViewPlugInAsync<IGuildRelationshipChangeResultPlugIn>(p => p.ShowResultAsync(relationshipType, requestType, GuildRelationshipChangeResultType.Failed, targetPlayerId)).ConfigureAwait(false);
            return (false, null);
        }

        if (guildStatus.Position != GuildPosition.GuildMaster)
        {
            await player.InvokeViewPlugInAsync<IGuildRelationshipChangeResultPlugIn>(p => p.ShowResultAsync(relationshipType, requestType, GuildRelationshipChangeResultType.NoAuthorization, targetPlayerId)).ConfigureAwait(false);
            return (false, null);
        }

        var sourceGuild = await serverContext.GuildServer.GetGuildAsync(guildStatus.GuildId).ConfigureAwait(false);
        if (sourceGuild is null)
        {
            await player.InvokeViewPlugInAsync<IGuildRelationshipChangeResultPlugIn>(p => p.ShowResultAsync(relationshipType, requestType, GuildRelationshipChangeResultType.GuildNotFound, targetPlayerId)).ConfigureAwait(false);
            return (false, null);
        }

        return (true, new(guildStatus.GuildId, serverContext, sourceGuild));
    }

    private record GuildData(uint GuildId, IGameServerContext Context, Guild Guild);
}
