// <copyright file="GameServer.Messages.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer;

using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Threading;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Limits;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.Guild;
using HNMO.GameLogic.Views.Messenger;
using HNMO.GameServer.RemoteView;
using HNMO.GameServer.RemoteView.Guild;
using HNMO.Interfaces;
using HNMO.Network.Packets.ServerToClient;
using HNMO.Persistence;
using Microsoft.Extensions.Logging;

/// <summary>What the other servers tell the players of this one.</summary>
/// <remarks>Who tells it doesn't wait for the clients, so that a slow one can't hold up all servers.</remarks>
public sealed partial class GameServer
{
    /// <summary>The number of a chat room which couldn't be made.</summary>
    private const ushort NoRoom = ushort.MaxValue;

    private static readonly TimeSpan LastMessageLimit = TimeSpan.FromMilliseconds(400);

    /// <inheritdoc />
    public async ValueTask SendGlobalMessageAsync(string message, MessageType messageType)
        => _ = (await this._context.GetPlayersAsync().ConfigureAwait(false)).ShowMessage(() => message, messageType);

    /// <inheritdoc />
    /// <remarks>Unconfirmed: another server is asked too, but only the one with the player has something to tell.</remarks>
    public ValueTask PlayerAlreadyLoggedInAsync(byte serverId, string loginName)
    {
        if (this._context.GetPlayerByLoginName(loginName) is { } player)
        {
            PlayersExtensions.ShowMessage([player], () => PlayerMessage.LoginAttemptWarning, MessageType.BlueNormal);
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
    /// <remarks>Only who is in the world gets it. Missing: the kind of message for senders who are marked as coming from outside of the game.</remarks>
    public async ValueTask WorldChatMessageAsync(string sender, string message)
        => _ = (await this._context.GetPlayersAsync().ConfigureAwait(false)).Where(x => x.SelectedCharacter is not null)
            .ShowMessage(() => string.Format(CultureInfo.CurrentCulture, PlayerMessage.WorldChatMessage, sender, message), MessageType.BlueNormal);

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
    public async ValueTask<bool> DisconnectAccountAsync(string accountName, string? reason, int blockMinutes = 0)
    {
        if (this._context.GetPlayerByLoginName(accountName) is not { } player)
        {
            return false;
        }

        var hasReason = !string.IsNullOrWhiteSpace(reason);
        var english = hasReason ? $"You were disconnected by the host: {reason}" : "You were disconnected by the host.";
        var vietnamese = hasReason ? $"Bạn đã bị chủ máy chủ ngắt kết nối: {reason}" : "Bạn đã bị chủ máy chủ ngắt kết nối.";
        if (blockMinutes > 0)
        {
            var now = this._context.Clock.UtcNow;
            await this.RunLoggedAsync(() => this._context.AccountBlocks.AddAsync(player.Account?.LoginName ?? accountName, new(english, vietnamese, "Host", now.AddMinutes(blockMinutes)), now)).ConfigureAwait(false);
        }

        var notice = JsonSerializer.Serialize(new { reasonEn = english, reasonVi = vietnamese, blockMinutes = Math.Max(0, blockMinutes) });
        await this.TellBeforeEndAsync(() => (player as RemotePlayer)?.Connection.SendHnmoKickNoticeAsync(notice) ?? default).ConfigureAwait(false);
        var message = player.GetText(() => PlayerMessage.DisconnectedByAdmin);
        await this.TellBeforeEndAsync(() => player.InvokeViewPlugInAsync<IShowMessagePlugIn>(x => x.ShowMessageAsync(message, MessageType.BlueNormal))).ConfigureAwait(false);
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
        var now = this._context.Clock.UtcNow;
        var banRecord = new AccountBlock("Account is banned by the host.", "Tài khoản đã bị chủ máy chủ khóa.", "Host", null)
        {
            Kind = BlockKind.Account,
            IssuedAtUtc = now,
        };
        await this.RunLoggedAsync(() => this._context.AccountBlocks.AddRecordAsync(account.LoginName, banRecord, now)).ConfigureAwait(false);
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
    public ValueTask AllianceCreatedAsync(uint masterGuildId, uint memberGuildId) => this.RefreshGuildAsync(memberGuildId);

    /// <inheritdoc />
    public ValueTask AllianceDisbandedAsync(uint masterGuildId, uint memberGuildId) => this.RefreshGuildAsync(memberGuildId);

    /// <inheritdoc />
    public ValueTask GuildHostilityChangedAsync(uint guildIdA, IReadOnlyList<uint> allianceGuildIdsA, uint guildIdB, IReadOnlyList<uint> allianceGuildIdsB, bool created)
    {
        this._context.UpdateGuildHostility([guildIdA, .. allianceGuildIdsA], [guildIdB, .. allianceGuildIdsB], created);
        return default;
    }

    /// <inheritdoc />
    public async ValueTask<int> SendHostUpdateNoticeAsync(int minutesLeft)
    {
        var players = (await this._context.GetPlayersAsync().ConfigureAwait(false)).Where(x => x.PlayerState.CurrentState.IsLoggedIn());
        return players.ShowMessage(() => minutesLeft > 0
            ? string.Format(CultureInfo.InvariantCulture, PlayerMessage.HostUpdateRestartInMinutes, minutesLeft)
            : PlayerMessage.HostUpdateRestartNow);
    }

    /// <inheritdoc />
    public async ValueTask<int> SaveAllPlayersAsync()
    {
        var players = (await this._context.GetPlayersAsync().ConfigureAwait(false)).Where(x => x.PlayerState.CurrentState.IsLoggedIn());
        var count = 0;
        await Task.WhenAll(players.Select(x => this.RunLoggedAsync(async () =>
        {
            if (await x.SaveProgressBeforeRestartAsync().ConfigureAwait(false))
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
    /// <remarks>Without a room or a usable address of the chat server the player is told that it failed.</remarks>
    public ValueTask ChatRoomCreatedAsync(ChatServerAuthenticationInfo playerAuthenticationInfo, string friendName)
    {
        var isReachable = !string.IsNullOrWhiteSpace(playerAuthenticationInfo.HostAddress)
            && playerAuthenticationInfo.RoomId != NoRoom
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

    /// <summary>Forgets what is known about the member of an alliance, and shows its guild again to everybody who sees one of its players.</summary>
    private async ValueTask RefreshGuildAsync(uint guildId)
    {
        GuildInformationCache.Forget(this._context.GuildServer, guildId);
        this._context.NotifyGuildChanged(guildId);
        foreach (var player in await this._context.GetGuildPlayersAsync(guildId).ConfigureAwait(false))
        {
            _ = this.RunLoggedAsync(() => player.ForEachWorldObserverAsync<IShowGuildInfoPlugIn>(x => x.ShowGuildInfoAsync(guildId), true));
        }
    }

    /// <summary>Tells a player something before its connection ends. A slow client or a mistake doesn't hold it up.</summary>
    private Task TellBeforeEndAsync(Func<ValueTask> action)
        => Task.WhenAny(this.RunLoggedAsync(action), this._context.Clock.Delay(LastMessageLimit));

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
