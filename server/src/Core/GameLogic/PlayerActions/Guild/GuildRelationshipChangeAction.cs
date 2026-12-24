// <copyright file="GuildRelationshipChangeAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Guild;

using System.ComponentModel;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Views.Guild;
using HNMO.Interfaces;

/// <summary>Begins and ends alliances and hostility between guilds.</summary>
public class GuildRelationshipChangeAction
{
    /// <summary>Asks another guild master to begin or end a relation.</summary>
    /// <param name="player">The guild master who asks.</param>
    /// <param name="targetPlayerId">The number of the other guild master.</param>
    /// <param name="relationshipType">The kind of relation.</param>
    /// <param name="requestType">Whether it begins or ends.</param>
    /// <returns>The task.</returns>
    /// <remarks>
    /// With itself as the target the guild leaves its alliance, without a question. Another one is asked, but as before an alliance
    /// can't end in this way: a yes fails. Unconfirmed: kinds which don't exist fail.
    /// </remarks>
    public async ValueTask RequestAsync(Player player, ushort targetPlayerId, GuildRelationshipType relationshipType, GuildRelationshipRequestType requestType)
    {
        if (player.GameContext is not IGameServerContext { GuildServer: { } guilds })
        {
            return;
        }

        var target = targetPlayerId == player.Id ? player : await player.GetObservingPlayerWithIdAsync(targetPlayerId).ConfigureAwait(false);
        var refusal = await FindRefusalAsync(player, target, guilds, relationshipType, requestType).ConfigureAwait(false);
        if (refusal is null && target == player)
        {
            await this.RequestLeaveAllianceAsync(player).ConfigureAwait(false);
            return;
        }

        if (refusal is null && player.GameContext.PlugInManager.GetPlugInPoint<IGuildRelationshipChangingPlugIn>() is { } plugIn)
        {
            var args = new CancelEventArgs();
            await plugIn.GuildRelationshipChangingAsync(player, target!, relationshipType, requestType, args).ConfigureAwait(false);
            if (args.Cancel)
            {
                return;
            }
        }

        if (refusal is null && !target!.TryAskForGuildRelationship(new(player, relationshipType, requestType)))
        {
            refusal = GuildRelationshipChangeResultType.RequestCancelled;
        }

        if (refusal is { } result)
        {
            Show(player, relationshipType, requestType, result, targetPlayerId);
        }
        else
        {
            target!.Show<IShowGuildRelationshipRequestPlugIn>(x => x.ShowRequestAsync(player, relationshipType, requestType));
        }
    }

    /// <summary>Answers another guild master. An answer which doesn't fit the question is ignored.</summary>
    /// <param name="player">The guild master who answers.</param>
    /// <param name="relationshipType">The kind of relation.</param>
    /// <param name="requestType">Whether it begins or ends.</param>
    /// <param name="accepted">Whether the player agrees.</param>
    /// <returns>The task.</returns>
    public async ValueTask ProcessResponseAsync(Player player, GuildRelationshipType relationshipType, GuildRelationshipRequestType requestType, bool accepted)
    {
        if (player.TakeGuildRelationshipQuestion(relationshipType, requestType) is not { Requester: var requester }
            || player.GameContext is not IGameServerContext { GuildServer: { } guilds })
        {
            return;
        }

        if (!accepted)
        {
            Show(requester, relationshipType, requestType, GuildRelationshipChangeResultType.RequestCancelled, player.Id);
            return;
        }

        var result = relationshipType == GuildRelationshipType.Alliance && IsSiegeRunning(player)
            ? GuildRelationshipChangeResultType.FailedDuringCastleSiege
            : requester.GuildStatus is { Position: GuildPosition.GuildMaster } first && player.GuildStatus is { Position: GuildPosition.GuildMaster } second
            ? await ChangeAsync(guilds, first.GuildId, second.GuildId, relationshipType, requestType).ConfigureAwait(false)
            : GuildRelationshipChangeResultType.Failed;
        Show(requester, relationshipType, requestType, result, requester.Id);
        Show(player, relationshipType, requestType, result, requester.Id);
    }

    /// <summary>Removes a guild from the alliance.</summary>
    /// <param name="player">The guild master.</param>
    /// <param name="targetGuildName">The name of the guild; <c>null</c> for the own one.</param>
    /// <returns>The task.</returns>
    /// <remarks>Unconfirmed: a player without a guild, and a guild which isn't in the alliance, are shown as a failure.</remarks>
    public async ValueTask RequestLeaveAllianceAsync(Player player, string? targetGuildName = null)
    {
        if (player.GameContext is not IGameServerContext { GuildServer: { } guilds })
        {
            return;
        }

        if (player.GuildStatus is not { GuildId: var guildId } status)
        {
            ShowEnd(player, false);
        }
        else if (status.Position != GuildPosition.GuildMaster)
        {
            ShowNoAuthorization(player);
        }
        else if (IsSiegeRunning(player))
        {
            Show(player, GuildRelationshipType.Alliance, GuildRelationshipRequestType.Leave, GuildRelationshipChangeResultType.FailedDuringCastleSiege, null);
        }
        else
        {
            var target = targetGuildName is null ? guildId : await guilds.GetGuildIdByNameAsync(targetGuildName).ConfigureAwait(false);
            await RemoveFromAllianceAsync(player, guilds, guildId, target).ConfigureAwait(false);
        }
    }

    private static async ValueTask RemoveFromAllianceAsync(Player player, IGuildServer guilds, uint guildId, uint targetGuildId)
    {
        if (targetGuildId != guildId)
        {
            if (!await guilds.IsAllianceMasterAsync(guildId).ConfigureAwait(false))
            {
                ShowNoAuthorization(player);
                return;
            }

            if (!(await guilds.GetAllianceGuildsAsync(guildId).ConfigureAwait(false)).Any(x => x.Id == targetGuildId))
            {
                ShowEnd(player, false);
                return;
            }
        }

        ShowEnd(player, await guilds.RemoveAllianceAsync(targetGuildId).ConfigureAwait(false));
    }

    /// <summary>Finds the first reason why the other guild master isn't asked.</summary>
    private static async ValueTask<GuildRelationshipChangeResultType?> FindRefusalAsync(Player player, Player? target, IGuildServer guilds, GuildRelationshipType relationshipType, GuildRelationshipRequestType requestType)
    {
        if (player.HasGuildRelationshipQuestion)
        {
            return GuildRelationshipChangeResultType.RequestCancelled;
        }

        if (player.GuildStatus is not { GuildId: var guildId } status)
        {
            return GuildRelationshipChangeResultType.Failed;
        }

        if (status.Position != GuildPosition.GuildMaster)
        {
            return GuildRelationshipChangeResultType.NoAuthorization;
        }

        if (await guilds.GetGuildAsync(guildId).ConfigureAwait(false) is not { } guild)
        {
            return GuildRelationshipChangeResultType.GuildNotFound;
        }

        if (target == player && (relationshipType, requestType) == (GuildRelationshipType.Alliance, GuildRelationshipRequestType.Leave))
        {
            return null;
        }

        if (target?.GuildStatus is not { Position: GuildPosition.GuildMaster, GuildId: var targetId } || targetId == guildId)
        {
            return GuildRelationshipChangeResultType.Failed;
        }

        return (relationshipType, requestType) switch
        {
            (GuildRelationshipType.Hostility, GuildRelationshipRequestType.Join) =>
                guild.Hostility is not null || await guilds.GetGuildAsync(targetId).ConfigureAwait(false) is { Hostility: not null }
                    ? GuildRelationshipChangeResultType.AlreadyInHostility
                    : null,
            (GuildRelationshipType.Hostility, GuildRelationshipRequestType.Leave) =>
                await guilds.GetGuildRelationshipAsync(guildId, targetId).ConfigureAwait(false) != GuildRelationship.Rival
                    ? GuildRelationshipChangeResultType.HostileGuildDoesNotExist
                    : null,
            (GuildRelationshipType.Alliance, GuildRelationshipRequestType.Join) => await FindAllianceRefusalAsync(player, guilds, guildId, targetId).ConfigureAwait(false),
            (GuildRelationshipType.Alliance, GuildRelationshipRequestType.Leave) => null,
            _ => GuildRelationshipChangeResultType.Failed,
        };
    }

    /// <remarks>Unconfirmed: alliances can't change only as long as the battle for the castle lasts, no matter who takes part.</remarks>
    private static bool IsSiegeRunning(Player player) => CastleSiegePlugIn.GetContext(player.GameContext) is { IsEventRunning: true };

    private static async ValueTask<GuildRelationshipChangeResultType?> FindAllianceRefusalAsync(Player player, IGuildServer guilds, uint guildId, uint targetId)
    {
        if (IsSiegeRunning(player))
        {
            return GuildRelationshipChangeResultType.FailedDuringCastleSiege;
        }

        if (await guilds.GetPersistentAllianceMasterGuildIdAsync(targetId).ConfigureAwait(false) is not null)
        {
            return GuildRelationshipChangeResultType.AlreadyInAlliance;
        }

        var isInAlliance = await guilds.GetPersistentAllianceMasterGuildIdAsync(guildId).ConfigureAwait(false) is not null;
        if (isInAlliance && !await guilds.IsAllianceMasterAsync(guildId).ConfigureAwait(false))
        {
            return GuildRelationshipChangeResultType.NoAuthorization;
        }

        // The limit is this value of the player who asks. Without it there is no limit.
        var maximum = player.Attributes?[Stats.MaximumAllianceSize] ?? 0;
        var size = isInAlliance ? (await guilds.GetAllianceGuildsAsync(guildId).ConfigureAwait(false)).Count + 1 : 2;
        return maximum > 0 && size > maximum ? GuildRelationshipChangeResultType.MaximumNumberOfGuildsInAllianceReached : null;
    }

    private static async ValueTask<GuildRelationshipChangeResultType> ChangeAsync(IGuildServer guilds, uint guildId, uint targetId, GuildRelationshipType relationshipType, GuildRelationshipRequestType requestType)
    {
        if (relationshipType == GuildRelationshipType.Hostility)
        {
            return await guilds.SetHostilityAsync(guildId, targetId, requestType == GuildRelationshipRequestType.Join).ConfigureAwait(false)
                ? GuildRelationshipChangeResultType.Success
                : GuildRelationshipChangeResultType.Failed;
        }

        if (requestType == GuildRelationshipRequestType.Leave)
        {
            return GuildRelationshipChangeResultType.Failed;
        }

        return await guilds.CreateAllianceAsync(guildId, targetId).ConfigureAwait(false) switch
        {
            AllianceCreationResult.Success => GuildRelationshipChangeResultType.Success,
            AllianceCreationResult.MasterGuildNotFound or AllianceCreationResult.TargetGuildNotFound or AllianceCreationResult.GuildNotFoundInTargetContext => GuildRelationshipChangeResultType.GuildNotFound,
            AllianceCreationResult.TargetGuildAlreadyInAlliance => GuildRelationshipChangeResultType.AlreadyInAlliance,
            AllianceCreationResult.MaximumAllianceSizeReached => GuildRelationshipChangeResultType.MaximumNumberOfGuildsInAllianceReached,
            _ => GuildRelationshipChangeResultType.Failed,
        };
    }

    private static void Show(Player player, GuildRelationshipType relationshipType, GuildRelationshipRequestType requestType, GuildRelationshipChangeResultType result, ushort? guildMasterId)
        => player.Show<IGuildRelationshipChangeResultPlugIn>(x => x.ShowResultAsync(relationshipType, requestType, result, guildMasterId));

    private static void ShowNoAuthorization(Player player)
        => Show(player, GuildRelationshipType.Alliance, GuildRelationshipRequestType.Leave, GuildRelationshipChangeResultType.NoAuthorization, null);

    private static void ShowEnd(Player player, bool result)
        => player.Show<IGuildRelationshipChangeResultPlugIn>(x => x.ShowRemoveResultAsync(result));
}
