// <copyright file="SecondLoadTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using Moq;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Offline;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.Views.Login;
using HNMO.GameServer;
using HNMO.Interfaces;
using HNMO.Persistence.InMemory;

/// <summary>
/// A character which is in the game can't be loaded a second time: two loads of a character save over each other
/// (e.g. the older Zen over the newer). The game servers of one program share the login server, which keeps every
/// account in the game logged in - also while its offline session (offline leveling or <c>/offtrade</c>) plays the
/// character. A second login is refused until the old session ended; the old session isn't kicked. The tests use
/// two game servers of one program on one database, like the default HNMO folder.
/// </summary>
[TestFixture]
public class SecondLoadTests
{
    private const string LoginName = "secondload";

    private const string Password = "pw";

    private const string CharacterName = "SecondLoadDk";

    private readonly List<GameServerContext> _servers = new();

    private readonly List<Player> _players = new();

    private InMemoryPersistenceContextProvider _persistence = null!;

    private GameConfiguration _configuration = null!;

    private LoginServer.LoginServer _loginServer = null!;

    /// <summary>
    /// Creates the database with the account and its character, and a fresh login server.
    /// </summary>
    /// <returns>The task.</returns>
    [SetUp]
    public async Task SetUpAsync()
    {
        this._persistence = new InMemoryPersistenceContextProvider();
        using var context = this._persistence.CreateNewContext();
        var configuration = context.CreateNew<Persistence.BasicModel.GameConfiguration>();
        var map = context.CreateNew<Persistence.BasicModel.GameMapDefinition>();
        map.Number = 0;
        map.TerrainData = new byte[ushort.MaxValue + 3];
        configuration.Maps.Add(map);
        configuration.RecoveryInterval = int.MaxValue;
        configuration.MaximumInventoryMoney = int.MaxValue;
        var characterClass = context.CreateNew<Persistence.BasicModel.CharacterClass>();
        characterClass.HomeMap = map;
        configuration.CharacterClasses.Add(characterClass);
        this._configuration = configuration;

        using var playerContext = this._persistence.CreateNewPlayerContext(configuration);
        var account = playerContext.CreateNew<Account>();
        account.LoginName = LoginName;
        account.PasswordHash = BCrypt.Net.BCrypt.HashPassword(Password, 4);
        var character = playerContext.CreateNew<Character>();
        character.Name = CharacterName;
        character.CharacterClass = characterClass;
        character.CurrentMap = map;
        account.Characters.Add(character);
        await playerContext.SaveChangesAsync().ConfigureAwait(false);

        this._loginServer = new LoginServer.LoginServer();
    }

    /// <summary>
    /// Ends the sessions and stops the game servers.
    /// </summary>
    /// <returns>The task.</returns>
    [TearDown]
    public async Task TearDownAsync()
    {
        foreach (var server in this._servers)
        {
            foreach (var offlinePlayer in server.OfflinePlayerManager.OfflinePlayers)
            {
                await server.OfflinePlayerManager.StopAsync(offlinePlayer.AccountLoginName ?? LoginName).ConfigureAwait(false);
            }
        }

        foreach (var player in this._players)
        {
            await player.DisposeAsync().ConfigureAwait(false);
        }

        foreach (var server in this._servers)
        {
            await server.DisposeAsync().ConfigureAwait(false);
        }

        this._players.Clear();
        this._servers.Clear();
    }

    /// <summary>
    /// A second login of an account which is in the game on the same game server is refused, and the first session
    /// keeps playing.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SecondLoadOnTheSameServerIsRefusedAsync()
    {
        var server = this.CreateServer(0);
        var first = await this.EnterWorldAsync(server).ConfigureAwait(false);

        var second = await this.LoginAsync(server).ConfigureAwait(false);

        VerifyLoginResult(second, LoginResult.AccountAlreadyConnected);
        Assert.That(second.Account, Is.Null);
        Assert.That(first.SelectedCharacter?.Name, Is.EqualTo(CharacterName));
        Assert.That(first.PlayerState.CurrentState, Is.EqualTo(PlayerState.EnteredWorld), "The old session isn't kicked.");
    }

    /// <summary>
    /// A login on another game server of the program is refused too.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SecondLoadOnAnotherServerIsRefusedAsync()
    {
        var first = await this.EnterWorldAsync(this.CreateServer(0)).ConfigureAwait(false);

        var second = await this.LoginAsync(this.CreateServer(1)).ConfigureAwait(false);

        VerifyLoginResult(second, LoginResult.AccountAlreadyConnected);
        Assert.That(second.Account, Is.Null);
        Assert.That(first.PlayerState.CurrentState, Is.EqualTo(PlayerState.EnteredWorld));
    }

    /// <summary>
    /// After the old session left the game (it saves, then logs off), the next login works, on any game server.
    /// </summary>
    /// <param name="sameServer">Whether the next login is on the same game server.</param>
    /// <returns>The task.</returns>
    [TestCase(true)]
    [TestCase(false)]
    public async Task LoginAfterTheOldSessionLeftIsAllowedAsync(bool sameServer)
    {
        var server = this.CreateServer(0);
        var first = await this.EnterWorldAsync(server).ConfigureAwait(false);
        await LeaveGameAsync(first).ConfigureAwait(false);

        var next = await this.LoginAsync(sameServer ? server : this.CreateServer(1)).ConfigureAwait(false);

        VerifyLoginResult(next, LoginResult.Ok);
        Assert.That(next.Account?.LoginName, Is.EqualTo(LoginName));
    }

    /// <summary>
    /// A session which is gone without a regular disconnect (e.g. its connection dropped and the player got disposed)
    /// doesn't lock the account forever: the disposal logs it off.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task DroppedSessionReleasesTheAccountAsync()
    {
        var server = this.CreateServer(0);
        var first = await this.EnterWorldAsync(server).ConfigureAwait(false);
        await first.DisposeAsync().ConfigureAwait(false);

        var next = await this.LoginAsync(this.CreateServer(1)).ConfigureAwait(false);

        VerifyLoginResult(next, LoginResult.Ok);
    }

    /// <summary>
    /// A reconnect (or a realm switch back to this program) which arrives while the old session is still there is
    /// refused; the client tries again, and once the old session is gone, it gets in.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ReconnectGetsInOnceTheOldSessionIsGoneAsync()
    {
        var server = this.CreateServer(0);
        var first = await this.EnterWorldAsync(server).ConfigureAwait(false);
        var early = await this.LoginAsync(server).ConfigureAwait(false);
        VerifyLoginResult(early, LoginResult.AccountAlreadyConnected);

        await LeaveGameAsync(first).ConfigureAwait(false);
        await this.LoginAsync(early).ConfigureAwait(false);

        VerifyLoginResult(early, LoginResult.Ok);
        Assert.That(early.Account?.LoginName, Is.EqualTo(LoginName));
    }

    /// <summary>
    /// While the offline session plays the character, the account stays logged in at the login server: a login on
    /// another game server is refused, with the password and with a website ticket, and an administrative write of
    /// the website can't reserve the account either.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OfflineSessionBlocksALoadOnAnotherServerAsync()
    {
        var server = this.CreateServer(0);
        var offlinePlayer = await this.StartOfflineSessionAsync(server).ConfigureAwait(false);
        var other = this.CreateServer(1);

        var second = await this.LoginAsync(other).ConfigureAwait(false);
        var tickets = new WebLoginTicketStore();
        var withTicket = await this.CreatePlayerAtLoginScreenAsync(other).ConfigureAwait(false);
        await new LoginAction().LoginWithTicketAsync(withTicket, LoginName, tickets.Issue(LoginName).Ticket, tickets).ConfigureAwait(false);

        VerifyLoginResult(second, LoginResult.AccountAlreadyConnected);
        VerifyLoginResult(withTicket, LoginResult.AccountAlreadyConnected);
        Assert.That(offlinePlayer.LoginServerRegistration, Is.EqualTo(LoginName), "The offline session holds the registration.");
        Assert.That(second.Account, Is.Null);
        Assert.That(withTicket.Account, Is.Null);
        Assert.That(server.OfflinePlayerManager.IsActive(LoginName), Is.True, "The offline session isn't stopped.");
        Assert.That(offlinePlayer.SelectedCharacter?.Name, Is.EqualTo(CharacterName));
        Assert.That(await this._loginServer.GetSnapshotAsync().ConfigureAwait(false), Does.ContainKey(LoginName).WithValue((byte)0));
        Assert.That(await this._loginServer.TryReserveAccountAsync(LoginName, 1000).ConfigureAwait(false), Is.False);
    }

    /// <summary>
    /// A login on the game server of the offline session takes the session over: the session is stopped (it saves,
    /// then logs the account off), then the account is reserved for the new player and loaded. Afterwards, the new
    /// player holds the account, so a login on another game server is refused.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task LoginOnTheServerOfTheOfflineSessionTakesItOverAsync()
    {
        var server = this.CreateServer(0);
        await this.StartOfflineSessionAsync(server).ConfigureAwait(false);

        var next = await this.LoginAsync(server).ConfigureAwait(false);

        VerifyLoginResult(next, LoginResult.Ok);
        Assert.That(server.OfflinePlayerManager.IsActive(LoginName), Is.False);
        Assert.That(next.LoginServerRegistration, Is.EqualTo(LoginName));
        Assert.That(await this._loginServer.GetSnapshotAsync().ConfigureAwait(false), Does.ContainKey(LoginName).WithValue((byte)0));
        var elsewhere = await this.LoginAsync(this.CreateServer(1)).ConfigureAwait(false);
        VerifyLoginResult(elsewhere, LoginResult.AccountAlreadyConnected);
    }

    /// <summary>
    /// When the offline session ends (stopped, time over, sold out), it logs the account off after its save, and a
    /// login on another game server works.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task LoginAfterTheOfflineSessionEndedIsAllowedAsync()
    {
        var server = this.CreateServer(0);
        await this.StartOfflineSessionAsync(server).ConfigureAwait(false);
        await server.OfflinePlayerManager.StopAsync(LoginName).ConfigureAwait(false);

        Assert.That(await this._loginServer.GetSnapshotAsync().ConfigureAwait(false), Does.Not.ContainKey(LoginName));
        var next = await this.LoginAsync(this.CreateServer(1)).ConfigureAwait(false);
        VerifyLoginResult(next, LoginResult.Ok);
    }

    /// <summary>
    /// An offline player which is disconnected directly (e.g. by a game master), and not through the offline player
    /// manager, logs its account off after its save, so the account isn't locked until the player is disposed.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task DisconnectedOfflinePlayerReleasesTheAccountAsync()
    {
        var server = this.CreateServer(0);
        var offlinePlayer = await this.StartOfflineSessionAsync(server).ConfigureAwait(false);

        await offlinePlayer.DisconnectAsync().ConfigureAwait(false);

        Assert.That(await this._loginServer.GetSnapshotAsync().ConfigureAwait(false), Does.Not.ContainKey(LoginName));
        var next = await this.LoginAsync(this.CreateServer(1)).ConfigureAwait(false);
        VerifyLoginResult(next, LoginResult.Ok);
    }

    /// <summary>
    /// When the login which would take over the offline session is refused (here: the game server is full), the
    /// session keeps running and keeps its account logged in.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task RefusedTakeOverKeepsTheOfflineSessionLoggedInAsync()
    {
        var server = this.CreateServer(0, maximumPlayers: 1);
        var offlinePlayer = await this.StartOfflineSessionAsync(server).ConfigureAwait(false);
        await server.RemovePlayerAsync(offlinePlayer).ConfigureAwait(false);
        var blocker = await this.CreatePlayerAtLoginScreenAsync(server).ConfigureAwait(false);
        await blocker.PlayerState.TryAdvanceToAsync(PlayerState.Authenticated).ConfigureAwait(false);

        var next = await this.LoginAsync(server).ConfigureAwait(false);

        VerifyLoginResult(next, LoginResult.ServerIsFull);
        Assert.That(server.OfflinePlayerManager.IsActive(LoginName), Is.True);
        Assert.That(offlinePlayer.LoginServerRegistration, Is.EqualTo(LoginName));
        Assert.That(await this._loginServer.GetSnapshotAsync().ConfigureAwait(false), Does.ContainKey(LoginName));
    }

    private static void VerifyLoginResult(Player player, LoginResult result)
    {
        Mock.Get(player.ViewPlugIns.GetPlugIn<IShowLoginResultPlugIn>()!)
            .Verify(p => p.ShowLoginResultAsync(result), Times.AtLeastOnce);
    }

    /// <summary>
    /// Leaves the game like a closed connection: the player disconnects (and saves), then the game server logs it
    /// off at the login server and disposes it (see GameServer.OnPlayerDisconnectedAsync).
    /// </summary>
    private static async ValueTask LeaveGameAsync(Player player)
    {
        await player.DisconnectAsync().ConfigureAwait(false);
        await player.DisposeAsync().ConfigureAwait(false);
    }

    private GameServerContext CreateServer(byte serverId, short maximumPlayers = 10)
    {
        var server = LoginTestSetup.CreateGameServerContext(this._persistence, this._loginServer, maximumPlayers: maximumPlayers, serverId: serverId, gameConfiguration: this._configuration);
        this._servers.Add(server);
        return server;
    }

    private async ValueTask<Player> CreatePlayerAtLoginScreenAsync(IGameContext server)
    {
        var player = new LoginTestPlayer(server);
        this._players.Add(player);
        await server.AddPlayerAsync(player).ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
        return player;
    }

    private async ValueTask<Player> LoginAsync(IGameContext server)
    {
        var player = await this.CreatePlayerAtLoginScreenAsync(server).ConfigureAwait(false);
        await this.LoginAsync(player).ConfigureAwait(false);
        return player;
    }

    private async ValueTask LoginAsync(Player player)
    {
        await new LoginAction().LoginAsync(player, LoginName, Password).ConfigureAwait(false);
    }

    private async ValueTask<Player> EnterWorldAsync(IGameContext server)
    {
        var player = await this.LoginAsync(server).ConfigureAwait(false);
        VerifyLoginResult(player, LoginResult.Ok);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.CharacterSelection).ConfigureAwait(false);
        await player.SetSelectedCharacterAsync(player.Account!.Characters.Single()).ConfigureAwait(false);
        Assert.That(player.PlayerState.CurrentState, Is.EqualTo(PlayerState.EnteredWorld));
        return player;
    }

    private async ValueTask<OfflinePlayer> StartOfflineSessionAsync(GameServerContext server)
    {
        var player = await this.EnterWorldAsync(server).ConfigureAwait(false);
        Assert.That(await server.OfflinePlayerManager.StartAsync(player, LoginName).ConfigureAwait(false), Is.True);
        Assert.That(server.OfflinePlayerManager.TryGetPlayer(LoginName, out var offlinePlayer), Is.True);
        return offlinePlayer!;
    }
}
