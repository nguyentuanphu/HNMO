// <copyright file="GameServerDefaultTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces.Tests;

#pragma warning disable CS0067 // No test needs the event.

using System.ComponentModel;
using System.Threading;

/// <summary>Tests what a game server does which only has the required members.</summary>
[TestFixture]
internal class GameServerDefaultTests
{
    /// <summary>Unconfirmed, as the interface says: an older server disconnects the account, but doesn't block it.</summary>
    /// <param name="account">The account.</param>
    /// <param name="expected">The expected result.</param>
    /// <returns>The task.</returns>
    [TestCase("known", true)]
    [TestCase("unknown", false)]
    public async Task AccountIsOnlyDisconnectedAsync(string account, bool expected)
    {
        var server = new MinimalServer();
        Assert.That(await ((IGameServer)server).DisconnectAccountAsync(account, "a reason").ConfigureAwait(false), Is.EqualTo(expected));
        Assert.That(await ((IGameServer)server).DisconnectAccountAsync(account, "a reason", 5).ConfigureAwait(false), Is.EqualTo(expected));
        Assert.That(server.Requests, Is.EqualTo(new[] { account, account }));
    }

    /// <summary>Unconfirmed, as the interface says: nothing is sent or saved.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task NothingIsSentOrSavedAsync()
    {
        IGameServer server = new MinimalServer();
        Assert.That(await server.SendHostUpdateNoticeAsync(3).ConfigureAwait(false), Is.Zero);
        Assert.That(await server.SaveAllPlayersAsync().ConfigureAwait(false), Is.Zero);
    }

    private sealed class MinimalServer : IGameServer
    {
        public event PropertyChangedEventHandler? PropertyChanged;

        public List<string> Requests { get; } = [];

        public int Id => 0;

        public Guid ConfigurationId => Guid.Empty;

        public string Description => string.Empty;

        public ServerType Type => ServerType.GameServer;

        public ServerState ServerState => ServerState.Stopped;

        public int MaximumConnections => 0;

        public int CurrentConnections => 0;

        public ValueTask<bool> DisconnectAccountAsync(string accountName)
        {
            this.Requests.Add(accountName);
            return ValueTask.FromResult(accountName == "known");
        }

        public ValueTask StartAsync() => default;

        public ValueTask ShutdownAsync() => default;

        public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public ValueTask SendGlobalMessageAsync(string message, MessageType messageType) => default;

        public ValueTask PlayerAlreadyLoggedInAsync(byte serverId, string loginName) => default;

        public ValueTask GuildChatMessageAsync(uint guildId, string sender, string message) => default;

        public ValueTask AllianceChatMessageAsync(uint guildId, string sender, string message) => default;

        public ValueTask WorldChatMessageAsync(string sender, string message) => default;

        public ValueTask<bool> DisconnectPlayerAsync(string playerName) => default;

        public ValueTask<bool> BanPlayerAsync(string playerName) => default;

        public ValueTask AssignGuildToPlayerAsync(string characterName, GuildMemberStatus guildStatus) => default;

        public ValueTask GuildPlayerKickedAsync(string playerName) => default;

        public ValueTask GuildDeletedAsync(uint guildId) => default;

        public ValueTask AllianceCreatedAsync(uint masterGuildId, uint memberGuildId) => default;

        public ValueTask AllianceDisbandedAsync(uint masterGuildId, uint memberGuildId) => default;

        public ValueTask GuildHostilityChangedAsync(uint guildIdA, IReadOnlyList<uint> allianceGuildIdsA, uint guildIdB, IReadOnlyList<uint> allianceGuildIdsB, bool created) => default;

        public ValueTask LetterReceivedAsync(LetterHeader letter) => default;

        public ValueTask FriendRequestAsync(string requester, string receiver) => default;

        public ValueTask FriendOnlineStateChangedAsync(string player, string friend, int serverId) => default;

        public ValueTask ChatRoomCreatedAsync(ChatServerAuthenticationInfo playerAuthenticationInfo, string friendName) => default;

        public ValueTask InitializeMessengerAsync(MessengerInitializationData initializationData) => default;
    }
}
