// <copyright file="ServerViews.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.Tests;

using System.Collections.Concurrent;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.Guild;
using HNMO.GameLogic.Views.Login;
using HNMO.GameLogic.Views.Messenger;
using HNMO.Interfaces;
using IViewPlugIn = HNMO.Core.PlugIns.IViewPlugIn;

/// <summary>Writes down what a server shows to a player.</summary>
internal sealed class ServerViews : ICustomPlugInContainer<IViewPlugIn>, IShowMessagePlugIn, IChatViewPlugIn, IShowLoginWindowPlugIn, IShowGuildInfoPlugIn, IPlayerLeftGuildPlugIn,
    IAssignPlayersToGuildPlugIn, IShowFriendRequestPlugIn, IFriendStateUpdatePlugIn, IChatRoomCreatedPlugIn, IInitializeMessengerPlugIn, IAddToLetterListPlugIn
{
    private readonly ConcurrentQueue<string> _log = new();

    /// <summary>Gets or sets what the client does before it takes something.</summary>
    public Func<Task> Before { get; set; } = () => Task.CompletedTask;

    /// <summary>Takes what was written.</summary>
    /// <returns>The lines.</returns>
    public string[] TakeLog()
    {
        string[] result = [.. this._log];
        this._log.Clear();
        return result;
    }

    /// <inheritdoc />
    public T? GetPlugIn<T>()
        where T : class, IViewPlugIn => this as T;

    /// <inheritdoc />
    public ValueTask ShowMessageAsync(string message, MessageType messageType) => this.WriteAsync($"{messageType}: {message}");

    /// <inheritdoc />
    public ValueTask ChatMessageAsync(string message, string sender, ChatMessageType type) => this.WriteAsync($"{type} {sender}: {message}");

    /// <inheritdoc />
    public ValueTask ShowLoginWindowAsync() => this.WriteAsync("login window");

    /// <inheritdoc />
    public ValueTask PlayerLeftGuildAsync(Player player) => this.WriteAsync($"{player.Name} left as {player.GuildStatus?.Position}");

    /// <inheritdoc />
    public ValueTask ShowGuildInfoAsync(uint guildId) => this.WriteAsync($"GuildInfo {guildId}");

    /// <inheritdoc />
    public ValueTask AssignPlayerToGuildAsync(Player guildPlayer, bool appearsNew) => this.WriteAsync($"{guildPlayer.Name} in {guildPlayer.GuildStatus?.GuildId} {appearsNew}");

    /// <inheritdoc />
    public ValueTask AssignPlayersToGuildAsync(ICollection<Player> guildPlayers, bool appearsNew) => default;

    /// <inheritdoc />
    public ValueTask ShowFriendRequestAsync(string requester) => this.WriteAsync($"friend {requester}?");

    /// <inheritdoc />
    public ValueTask FriendStateUpdateAsync(string friend, int serverId) => this.WriteAsync($"{friend} on {serverId}");

    /// <inheritdoc />
    public ValueTask ChatRoomCreatedAsync(ChatServerAuthenticationInfo authenticationInfo, string friendName, bool success)
        => this.WriteAsync($"chat with {friendName} {success}");

    /// <inheritdoc />
    public ValueTask InitializeMessengerAsync(MessengerInitializationData data, int maxLetters) => this.WriteAsync($"messenger {string.Join(',', data.Friends)} {maxLetters}");

    /// <inheritdoc />
    public ValueTask AddToLetterListAsync(LetterHeader letter, ushort index, bool newLetter) => this.WriteAsync($"letter {letter.Subject} {index} {newLetter}");

    private async ValueTask WriteAsync(string line)
    {
        await this.Before().ConfigureAwait(false);
        this._log.Enqueue(line);
    }
}
