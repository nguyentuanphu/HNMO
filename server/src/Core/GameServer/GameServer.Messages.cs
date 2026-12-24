// <copyright file="GameServer.Messages.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer;

using System.Globalization;
using System.Net;
using System.Threading;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.Guild;
using HNMO.GameLogic.Views.Messenger;
using HNMO.Interfaces;
using HNMO.Persistence;
using Microsoft.Extensions.Logging;

/// <summary>What the other servers tell the players of this one.</summary>
/// <remarks>Who tells it doesn't wait for the clients, so that a slow one can't hold up all servers.</remarks>
public sealed partial class GameServer
{
    /// <inheritdoc />
    public async ValueTask SendGlobalMessageAsync(string message, MessageType messageType)
        => _ = this.ShowToAll(await this._context.GetPlayersAsync().ConfigureAwait(false), message, messageType);

    /// <inheritdoc />
    /// <remarks>Unconfirmed: another server is asked too, but only the one with the player has something to tell.</remarks>
    public ValueTask PlayerAlreadyLoggedInAsync(byte serverId, string loginName)
    {
        if (serverId == this.Id && this._context.GetPlayerByLoginName(loginName) is { } player)
        {
            this.Show<IShowMessagePlugIn>(player, x => x.ShowMessageAsync(PlayerMessage.LoginAttemptWarning, MessageType.BlueNormal));
        }

        return default;
    }

    /// <inheritdoc />
    public async ValueTask GuildChatMessageAsync(uint guildId, string sender, string message)
        => this.ShowChat(await this._context.GetGuildPlayersAsync(guildId).ConfigureAwait(false), sender, message, ChatMessageType.Guild);

    /// <inheritdoc />
    public async ValueTask AllianceChatMessageAsync(uint guildId, string sender, string message)
        => this.ShowChat(await this._context.GetAlliancePlayersAsync(guildId).ConfigureAwait(false), sender, message, ChatMessageType.Alliance);

    /// <inheritdoc />
    /// <remarks>Unconfirmed: only who is in the world gets it.</remarks>
    public async ValueTask WorldChatMessageAsync(string sender, string message)
        => this.ShowChat((await this._context.GetPlayersAsync().ConfigureAwait(false)).Where(x => x.SelectedCharacter is not null), sender, message, ChatMessageType.World);

    /// <inheritdoc />
    public async ValueTask<bool> DisconnectPlayerAsync(string playerName)
    {
        if (this._context.GetPlayerByCharacterName(playerName) is not { } player)
        {
            return false;
        }

        await player.DisconnectAsync().ConfigureAwait(false);
        return true;
    }

    /// <inheritdoc />
    public ValueTask<bool> DisconnectAccountAsync(string accountName) => this.DisconnectAccountAsync(accountName, null);

    /// <inheritdoc />
    /// <remarks>Missing: the time in which the account can't log in again. The rules of the login know no such time yet.</remarks>
    public async ValueTask<bool> DisconnectAccountAsync(string accountName, string? reason, int blockMinutes = 0)
    {
        if (blockMinutes > 0)
        {
            this._logger.LogWarning("The account isn't blocked for {Minutes} minutes, because that isn't possible yet.", blockMinutes);
        }

        if (this._context.GetPlayerByLoginName(accountName) is not { } player)
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(reason))
        {
            this.Show<IShowMessagePlugIn>(player, x => x.ShowMessageAsync(reason, MessageType.BlueNormal));
        }

        await player.DisconnectAsync().ConfigureAwait(false);
        return true;
    }

    /// <inheritdoc />
    /// <remarks>The account is saved with everything else when the player leaves.</remarks>
    public async ValueTask<bool> BanPlayerAsync(string playerName)
    {
        if (this._context.GetPlayerByCharacterName(playerName) is not { Account: { } account } player)
        {
            return false;
        }

        await player.RunPersistenceExclusiveAsync(() =>
        {
            account.State = AccountState.Banned;
            return default;
        }).ConfigureAwait(false);
        await player.DisconnectAsync().ConfigureAwait(false);
        return true;
    }

    /// <inheritdoc />
    public async ValueTask AssignGuildToPlayerAsync(string characterName, GuildMemberStatus guildStatus)
    {
        if (this._context.GetPlayerByCharacterName(characterName) is { } player)
        {
            player.GuildStatus = guildStatus;
            await player.ForEachWorldObserverAsync<IAssignPlayersToGuildPlugIn>(x => x.AssignPlayerToGuildAsync(player, false), true).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public ValueTask GuildPlayerKickedAsync(string playerName)
        => this._context.GetPlayerByCharacterName(playerName) is { GuildStatus: { } status } player ? player.LeaveGuildAsync(status.GuildId) : default;

    /// <inheritdoc />
    public async ValueTask GuildDeletedAsync(uint guildId)
    {
        var members = await this._context.GetGuildPlayersAsync(guildId).ConfigureAwait(false);
        await Task.WhenAll(members.Select(x => this.RunLoggedAsync(() => x.LeaveGuildAsync(guildId)))).ConfigureAwait(false);
        this._context.NotifyGuildDeleted(guildId);
    }

    /// <inheritdoc />
    /// <remarks>Unconfirmed: the clients aren't told, because they ask for the guilds of an alliance.</remarks>
    public ValueTask AllianceCreatedAsync(uint masterGuildId, uint memberGuildId) => this.ChangeAllianceAsync(masterGuildId, memberGuildId);

    /// <inheritdoc />
    /// <remarks>Unconfirmed: as when it's created.</remarks>
    public ValueTask AllianceDisbandedAsync(uint masterGuildId, uint memberGuildId) => this.ChangeAllianceAsync(masterGuildId, memberGuildId);

    /// <inheritdoc />
    public ValueTask GuildHostilityChangedAsync(uint guildIdA, IReadOnlyList<uint> allianceGuildIdsA, uint guildIdB, IReadOnlyList<uint> allianceGuildIdsB, bool created)
    {
        this._context.UpdateGuildHostility([guildIdA, .. allianceGuildIdsA], [guildIdB, .. allianceGuildIdsB], created);
        return default;
    }

    /// <inheritdoc />
    public async ValueTask<int> SendHostUpdateNoticeAsync(int minutesLeft)
    {
        var text = minutesLeft > 0
            ? string.Format(CultureInfo.InvariantCulture, PlayerMessage.HostUpdateRestartInMinutes, minutesLeft)
            : PlayerMessage.HostUpdateRestartNow;
        var players = (await this._context.GetPlayersAsync().ConfigureAwait(false)).Where(x => x.PlayerState.CurrentState.IsLoggedIn());
        return this.ShowToAll(players, text, MessageType.GoldenCenter);
    }

    /// <inheritdoc />
    public async ValueTask<int> SaveAllPlayersAsync()
    {
        var players = (await this._context.GetPlayersAsync().ConfigureAwait(false)).Where(x => x.PlayerState.CurrentState.IsLoggedIn());
        var count = 0;
        await Task.WhenAll(players.Select(x => this.RunLoggedAsync(async () =>
        {
            if (await x.SaveProgressAsync().ConfigureAwait(false))
            {
                Interlocked.Increment(ref count);
            }
        }))).ConfigureAwait(false);
        return count;
    }

    /// <inheritdoc />
    /// <remarks>The player gets the letter out of its own data, so that it can read and delete it there.</remarks>
    public async ValueTask LetterReceivedAsync(LetterHeader letter)
    {
        if (letter.ReceiverName is not { } name || this._context.GetPlayerByCharacterName(name) is not { } player)
        {
            return;
        }

        var place = await player.RunPersistenceExclusiveAsync(async () =>
        {
            if (player.SelectedCharacter is not { } character
                || character.Letters.Any(x => x.Id == letter.Id)
                || await player.PersistenceContext.GetByIdAsync<LetterHeader>(letter.Id).ConfigureAwait(false) is not { } stored)
            {
                return default((LetterHeader Letter, int Index)?);
            }

            if (!character.Letters.Contains(stored))
            {
                character.Letters.Add(stored);
            }

            return (stored, character.Letters.IndexOf(stored));
        }).ConfigureAwait(false);
        if (place is { } added)
        {
            this.Show<IAddToLetterListPlugIn>(player, x => x.AddToLetterListAsync(added.Letter, (ushort)added.Index, true));
        }
    }

    /// <inheritdoc />
    public ValueTask FriendRequestAsync(string requester, string receiver) => this.ShowToAsync<IShowFriendRequestPlugIn>(receiver, x => x.ShowFriendRequestAsync(requester));

    /// <inheritdoc />
    public ValueTask FriendOnlineStateChangedAsync(string player, string friend, int serverId)
        => this.ShowToAsync<IFriendStateUpdatePlugIn>(player, x => x.FriendStateUpdateAsync(friend, serverId));

    /// <inheritdoc />
    /// <remarks>Unconfirmed: without a usable address of the chat server the player is told that it failed.</remarks>
    public ValueTask ChatRoomCreatedAsync(ChatServerAuthenticationInfo playerAuthenticationInfo, string friendName)
    {
        var isReachable = !string.IsNullOrWhiteSpace(playerAuthenticationInfo.HostAddress)
            && Uri.CheckHostName(playerAuthenticationInfo.HostAddress) != UriHostNameType.Unknown
            && !(IPAddress.TryParse(playerAuthenticationInfo.HostAddress, out var address) && address.Equals(IPAddress.Any));
        if (!isReachable)
        {
            this._logger.LogWarning("A chat room can't be used, because the address of the chat server isn't usable.");
        }

        return this.ShowToAsync<IChatRoomCreatedPlugIn>(playerAuthenticationInfo.ClientName, x => x.ChatRoomCreatedAsync(playerAuthenticationInfo, friendName, isReachable));
    }

    /// <inheritdoc />
    public ValueTask InitializeMessengerAsync(MessengerInitializationData initializationData)
        => this.ShowToAsync<IInitializeMessengerPlugIn>(initializationData.PlayerName, x => x.InitializeMessengerAsync(initializationData, this._context.Configuration.MaximumLetters));

    private ValueTask ChangeAllianceAsync(uint masterGuildId, uint memberGuildId)
    {
        this._context.NotifyGuildChanged(masterGuildId);
        this._context.NotifyGuildChanged(memberGuildId);
        return default;
    }

    private int ShowToAll(IEnumerable<Player> players, string message, MessageType messageType)
    {
        var count = 0;
        foreach (var player in players)
        {
            this.Show<IShowMessagePlugIn>(player, x => x.ShowMessageAsync(message, messageType));
            count++;
        }

        return count;
    }

    private void ShowChat(IEnumerable<Player> players, string sender, string message, ChatMessageType type)
    {
        foreach (var player in players)
        {
            this.Show<IChatViewPlugIn>(player, x => x.ChatMessageAsync(message, sender, type));
        }
    }

    private ValueTask ShowToAsync<TView>(string characterName, Func<TView, ValueTask> action)
        where TView : class, IViewPlugIn
    {
        if (this._context.GetPlayerByCharacterName(characterName) is { } player)
        {
            this.Show(player, action);
        }

        return default;
    }

    private void Show<TView>(Player player, Func<TView, ValueTask> action)
        where TView : class, IViewPlugIn
        => _ = this.RunLoggedAsync(() => player.InvokeViewPlugInAsync(action));
}
