// <copyright file="PartyRequestHandler.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MuHelper;

using HNMO.GameLogic.Bots;
using HNMO.GameLogic.Offline;
using HNMO.GameLogic.PlayerActions.Party;

/// <summary>Answers somebody who asks a character without a client for its party.</summary>
public static class PartyRequestHandler
{
    /// <summary>Accepts at once if the settings allow it.</summary>
    /// <param name="receiver">The one who is asked.</param>
    /// <param name="requester">The one who asks.</param>
    /// <returns><c>true</c> if they are in a party now, or will be soon because a bot takes its time.</returns>
    public static async ValueTask<bool> TryAutoAcceptPartyRequestAsync(Player receiver, Player requester)
    {
        if (receiver is not OfflinePlayer || receiver.MuHelperSettings is not { } settings)
        {
            return false;
        }

        var isAccepted = settings.AutoAcceptAnyone
            || (settings.AutoAcceptGuild && receiver.GuildStatus is { } guild && guild.GuildId == requester.GuildStatus?.GuildId)
            || (settings.AutoAcceptFriend && receiver.GameContext is IGameServerContext server && await server.FriendServer.IsFriendAsync(receiver.Name, requester.Name).ConfigureAwait(false));
        return isAccepted && (receiver is BotPlayer bot
            ? BotPartyHandler.TryScheduleAccept(bot, requester)
            : receiver.Party is null && PartyResponseAction.Join(requester, receiver) && receiver.Party is not null);
    }
}
