// <copyright file="GuildKickPlayerAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Guild;

using HNMO.GameLogic.PlayerActions.Vault;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views.Guild;
using HNMO.Interfaces;

/// <summary>Takes players out of guilds.</summary>
public class GuildKickPlayerAction
{
    /// <summary>Takes a member out of the guild. Everybody can leave this way. If the guild master does it, the guild ends.</summary>
    /// <param name="player">The player.</param>
    /// <param name="nickname">The name of the member.</param>
    /// <param name="securityCode">The security code of the account, or its password.</param>
    /// <returns>The task.</returns>
    public async ValueTask KickPlayerAsync(Player player, string nickname, string securityCode)
    {
        if (player.GuildStatus is { GuildId: var guildId } && player.GameContext is IGameServerContext { GuildServer: { } guilds })
        {
            var result = await TryKickAsync(player, guilds, guildId, nickname, securityCode).ConfigureAwait(false);
            player.Show<IGuildKickResultPlugIn>(x => x.GuildKickResultAsync(result));
        }
    }

    /// <remarks>Unconfirmed: the order of the checks, and that a wrong code or a castle leads to <see cref="GuildKickSuccess.Failed"/>.</remarks>
    private static async ValueTask<GuildKickSuccess> TryKickAsync(Player player, IGuildServer guilds, uint guildId, string nickname, string securityCode)
    {
        var isMaster = player.IsGuildMaster;
        var isSelf = nickname == player.Name;
        if (!isMaster && !isSelf)
        {
            return GuildKickSuccess.FailedBecausePlayerIsNotGuildMaster;
        }

        if (!await AccountPassword.IsCodeOrPasswordAsync(player, securityCode).ConfigureAwait(false))
        {
            player.ShowMessage(() => PlayerMessage.WrongSecurityCode);
            return GuildKickSuccess.Failed;
        }

        var isEnd = isMaster && isSelf;
        if (isEnd && (await player.GameContext.GuildRules.OwnsCastleAsync(guildId).ConfigureAwait(false)
            || (CastleSiegePlugIn.GetContext(player.GameContext) is { } siege && await siege.IsOwnerAsync(guildId).ConfigureAwait(false))))
        {
            player.ShowMessage(() => PlayerMessage.GuildOwnsCastleCantDisband);
            return GuildKickSuccess.Failed;
        }

        if (isEnd && await guilds.GetPersistentAllianceMasterGuildIdAsync(guildId).ConfigureAwait(false) is not null)
        {
            player.ShowMessage(() => PlayerMessage.GuildInAllianceCantDisband);
            return GuildKickSuccess.Failed;
        }

        // The guild server tells the player that it isn't in the guild any more.
        await guilds.KickMemberAsync(guildId, nickname).ConfigureAwait(false);
        return isEnd ? GuildKickSuccess.GuildDisband : GuildKickSuccess.KickSucceeded;
    }
}
