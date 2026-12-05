// <copyright file="SecondLoadTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.ExceptionServices;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Offline;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.Views.Login;
using HNMO.GameServer;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.Startup;

/// <summary>
/// A character which is in the game can't be loaded a second time: two loads of a character save over each other
/// (e.g. the older Zen over the newer). The game servers of one program share the login server, which keeps every
/// account in the game logged in - also while its offline session (offline leveling or <c>/offtrade</c>) plays the
/// character. A second login is refused until the old session ended; the old session isn't kicked. Only an offline
/// session is taken over by a login on any game server of the program: it's stopped (it saves, then logs off), and the
/// character is loaded after that. The tests use game servers of one program on one database, like the default HNMO
/// folder, which reach each other through the program's <see cref="InMemoryEventPublisher"/>.
/// </summary>
[TestFixture]
public class SecondLoadTests
{
    private const string LoginName = "secondload";

    private const string Password = "pw";

    private const string CharacterName = "SecondLoadDk";

    private readonly List<GameServerContext> _servers = new();

    private readonly List<Player> _players = new();

    private readonly Dictionary<int, IGameServer> _gameServers = new();

    /// <summary>What happened, in order: saves and loads of characters, logins and log-offs at the login server.</summary>
    private readonly ConcurrentQueue<string> _events = new();

    private InMemoryPersistenceContextProvider _persistence = null!;

    private IPersistenceContextProvider _recordingPersistence = null!;

    private GameConfiguration _configuration = null!;

    private ILoginServer _loginServer = null!;

    private Mock<IEventPublisher> _eventPublisher = null!;

    /// <summary>Stops an offline session on another game server; by default through the program's publisher.</summary>
    private Func<byte, string, ValueTask<bool>> _stopOfflineSession = null!;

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

        this._recordingPersistence = RecordingProxy<IPersistenceContextProvider>.Create(this._persistence, this.RecordPersistenceCall);
        this._loginServer = new RecordingLoginServer(new LoginServer.LoginServer(), this._events);
        this._events.Clear();

        // The publisher of the program, which reaches the game servers of this process (see Program).
        var programPublisher = new InMemoryEventPublisher(
            this._gameServers,
            new Mock<IFriendServer>().Object,
            new Mock<IGuildServer>().Object,
            Array.Empty<IGameEventListener>(),
            NullLogger<InMemoryEventPublisher>.Instance);
        this._stopOfflineSession = programPublisher.StopOfflineSessionAsync;
        this._eventPublisher = new Mock<IEventPublisher>();
        this._eventPublisher
            .Setup(p => p.StopOfflineSessionAsync(It.IsAny<byte>(), It.IsAny<string>()))
            .Returns((byte serverId, string loginName) => this._stopOfflineSession(serverId, loginName));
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
        this._gameServers.Clear();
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
        Assert.That(first.PlayerState.CurrentState, Is.EqualTo(PlayerState.EnteredWorld), "A real player isn't kicked.");
        Assert.That(first.LoginServerRegistration, Is.EqualTo(LoginName));
        this._eventPublisher.Verify(p => p.StopOfflineSessionAsync(0, LoginName), Times.Once, "Only an offline session would be stopped.");
        Assert.That(this._events, Has.None.StartsWith("logoff:"), "The first session keeps the account.");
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
    /// While the offline session plays the character, the account stays logged in at the login server, so an
    /// administrative write of the website can't reserve the account.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OfflineSessionCountsAsOnlineForTheWebsiteAsync()
    {
        var server = this.CreateServer(0);
        var offlinePlayer = await this.StartOfflineSessionAsync(server).ConfigureAwait(false);

        Assert.That(offlinePlayer.LoginServerRegistration, Is.EqualTo(LoginName), "The offline session holds the registration.");
        Assert.That(await this._loginServer.GetSnapshotAsync().ConfigureAwait(false), Does.ContainKey(LoginName).WithValue((byte)0));
        Assert.That(await this._loginServer.TryReserveAccountAsync(LoginName, 1000).ConfigureAwait(false), Is.False);
    }

    /// <summary>
    /// A login on another game server of the program takes the offline session over, with the password and with a
    /// website ticket: the game server of the session stops it (it saves, then logs the account off), then the account
    /// is reserved for the new player and loaded. Afterwards, the new player holds the account.
    /// </summary>
    /// <param name="withTicket">Whether the login uses a website ticket instead of the password.</param>
    /// <returns>The task.</returns>
    [TestCase(false)]
    [TestCase(true)]
    public async Task LoginOnAnotherServerTakesOverTheOfflineSessionAsync(bool withTicket)
    {
        var server = this.CreateServer(0);
        await this.StartOfflineSessionAsync(server).ConfigureAwait(false);
        var next = await this.CreatePlayerAtLoginScreenAsync(this.CreateServer(1)).ConfigureAwait(false);

        if (withTicket)
        {
            var tickets = new WebLoginTicketStore();
            await new LoginAction().LoginWithTicketAsync(next, LoginName, tickets.Issue(LoginName).Ticket, tickets).ConfigureAwait(false);
        }
        else
        {
            await this.LoginAsync(next).ConfigureAwait(false);
        }

        VerifyLoginResult(next, LoginResult.Ok);
        Assert.That(next.Account?.LoginName, Is.EqualTo(LoginName));
        Assert.That(server.OfflinePlayerManager.IsActive(LoginName), Is.False, "The offline session is stopped.");
        Assert.That(next.LoginServerRegistration, Is.EqualTo(LoginName));
        Assert.That(await this._loginServer.GetSnapshotAsync().ConfigureAwait(false), Does.ContainKey(LoginName).WithValue((byte)1));
        var elsewhere = await this.LoginAsync(server).ConfigureAwait(false);
        VerifyLoginResult(elsewhere, LoginResult.AccountAlreadyConnected);
        Assert.That(next.Account?.LoginName, Is.EqualTo(LoginName), "The new player isn't kicked.");
    }

    /// <summary>
    /// The offline session saves the character and logs the account off before the login on the other game server
    /// reserves the account and loads the character, so the load sees that save.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TakeOverSavesTheOfflineSessionBeforeTheNewLoadAsync()
    {
        var server = this.CreateServer(0);
        var offlinePlayer = await this.StartOfflineSessionAsync(server).ConfigureAwait(false);
        var offlineContext = TagOf(offlinePlayer);
        var next = await this.CreatePlayerAtLoginScreenAsync(this.CreateServer(1)).ConfigureAwait(false);
        this._events.Clear();

        await this.LoginAsync(next).ConfigureAwait(false);

        VerifyLoginResult(next, LoginResult.Ok);
        var events = this._events.ToList();
        var description = string.Join(", ", events);
        var save = events.LastIndexOf($"saved:{offlineContext}");
        var logOff = events.IndexOf("logoff:0");
        var reserve = events.IndexOf("login:1:True");
        var load = events.IndexOf($"load:{TagOf(next)}");
        Assert.That(new[] { save, logOff, reserve, load }, Is.All.GreaterThanOrEqualTo(0), description);
        Assert.That(new[] { save, logOff, reserve, load }, Is.Ordered, description);
    }

    /// <summary>
    /// When the offline session doesn't stop in time, the login is refused and the session isn't touched; once the
    /// stop finished (it saves, then logs off), nobody holds the account, and the next try of the client gets in.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SlowTakeOverIsRefusedAndTheNextTryGetsInAsync()
    {
        var server = this.CreateServer(0);
        var offlinePlayer = await this.StartOfflineSessionAsync(server).ConfigureAwait(false);
        var release = new TaskCompletionSource();
        Task<bool>? stop = null;
        var programStop = this._stopOfflineSession;
        this._stopOfflineSession = (serverId, loginName) =>
        {
            stop = StopLaterAsync();
            return new ValueTask<bool>(stop);

            async Task<bool> StopLaterAsync()
            {
                await release.Task.ConfigureAwait(false);
                return await programStop(serverId, loginName).ConfigureAwait(false);
            }
        };

        var early = await this.CreatePlayerAtLoginScreenAsync(this.CreateServer(1)).ConfigureAwait(false);
        await new LoginAction { OfflineSessionStopTimeout = TimeSpan.FromMilliseconds(100) }.LoginAsync(early, LoginName, Password).ConfigureAwait(false);

        VerifyLoginResult(early, LoginResult.AccountAlreadyConnected);
        Assert.That(early.Account, Is.Null);
        Assert.That(early.LoginServerRegistration, Is.Null);
        Assert.That(server.OfflinePlayerManager.IsActive(LoginName), Is.True, "The offline session keeps running.");
        Assert.That(offlinePlayer.LoginServerRegistration, Is.EqualTo(LoginName));
        Assert.That(await this._loginServer.GetSnapshotAsync().ConfigureAwait(false), Does.ContainKey(LoginName).WithValue((byte)0));

        release.SetResult();
        Assert.That(await stop!.ConfigureAwait(false), Is.True);
        Assert.That(await this._loginServer.GetSnapshotAsync().ConfigureAwait(false), Does.Not.ContainKey(LoginName), "Nobody holds the account.");

        this._stopOfflineSession = programStop;
        await this.LoginAsync(early).ConfigureAwait(false);
        VerifyLoginResult(early, LoginResult.Ok);
    }

    /// <summary>
    /// When the other game server can't stop the offline session (an error, or it can't be reached this way, like in
    /// a distributed installation), the login is refused, and the session keeps running and holding the account.
    /// </summary>
    /// <param name="throws">Whether the stop fails with an error, instead of reporting that nothing was stopped.</param>
    /// <returns>The task.</returns>
    [TestCase(true)]
    [TestCase(false)]
    public async Task FailedTakeOverKeepsTheOfflineSessionAsync(bool throws)
    {
        var server = this.CreateServer(0);
        var offlinePlayer = await this.StartOfflineSessionAsync(server).ConfigureAwait(false);
        this._stopOfflineSession = (_, _) => throws
            ? throw new InvalidOperationException("The game server can't be reached.")
            : ValueTask.FromResult(false);

        var next = await this.LoginAsync(this.CreateServer(1)).ConfigureAwait(false);

        VerifyLoginResult(next, LoginResult.AccountAlreadyConnected);
        Assert.That(next.Account, Is.Null);
        Assert.That(next.LoginServerRegistration, Is.Null);
        Assert.That(server.OfflinePlayerManager.IsActive(LoginName), Is.True);
        Assert.That(offlinePlayer.LoginServerRegistration, Is.EqualTo(LoginName));
        Assert.That(await this._loginServer.GetSnapshotAsync().ConfigureAwait(false), Does.ContainKey(LoginName).WithValue((byte)0));
    }

    /// <summary>
    /// Two logins on two other game servers race for the offline session: exactly one gets the character, the other
    /// one is refused, and the account is held by the winner.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    [Repeat(10)]
    public async Task TwoLoginsRacingForTheTakeOverExactlyOneWinsAsync()
    {
        var server = this.CreateServer(0);
        var offlineContext = TagOf(await this.StartOfflineSessionAsync(server).ConfigureAwait(false));
        var first = await this.CreatePlayerAtLoginScreenAsync(this.CreateServer(1)).ConfigureAwait(false);
        var second = await this.CreatePlayerAtLoginScreenAsync(this.CreateServer(2)).ConfigureAwait(false);
        var programStop = this._stopOfflineSession;
        this._stopOfflineSession = async (serverId, loginName) =>
        {
            await Task.Yield();
            return await programStop(serverId, loginName).ConfigureAwait(false);
        };
        this._events.Clear();

        await Task.WhenAll(
            Task.Run(() => this.LoginAsync(first).AsTask()),
            Task.Run(() => this.LoginAsync(second).AsTask())).ConfigureAwait(false);

        var winners = new[] { first, second }.Where(p => p.Account is not null).ToList();
        Assert.That(winners, Has.Count.EqualTo(1));
        var winner = winners.Single();
        var loser = winner == first ? second : first;
        VerifyLoginResult(winner, LoginResult.Ok);
        VerifyLoginResult(loser, LoginResult.AccountAlreadyConnected);
        Assert.That(loser.LoginServerRegistration, Is.Null);
        Assert.That(server.OfflinePlayerManager.IsActive(LoginName), Is.False);
        Assert.That(
            await this._loginServer.GetSnapshotAsync().ConfigureAwait(false),
            Does.ContainKey(LoginName).WithValue(((IGameServerContext)winner.GameContext).Id));
        var events = this._events.ToList();
        Assert.That(events.IndexOf($"saved:{offlineContext}"), Is.LessThan(events.IndexOf($"load:{TagOf(winner)}")).And.GreaterThanOrEqualTo(0), "The winner loads after the save: " + string.Join(", ", events));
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
        var server = LoginTestSetup.CreateGameServerContext(this._recordingPersistence, this._loginServer, this._eventPublisher.Object, maximumPlayers, serverId, this._configuration);
        this._servers.Add(server);
        var gameServer = new Mock<IGameServer>();
        gameServer.As<IGameServerContextProvider>().Setup(p => p.Context).Returns(server);
        this._gameServers[serverId] = gameServer.Object;
        return server;
    }

    private static string TagOf(Player player) => RecordingProxy<IPlayerContext>.TagOf(player.PersistenceContext);

    private object? RecordPersistenceCall(MethodInfo method, object?[]? arguments, object? result, object proxy)
    {
        return method.Name == nameof(IPersistenceContextProvider.CreateNewPlayerContext) && result is IPlayerContext playerContext
            ? RecordingProxy<IPlayerContext>.Create(playerContext, this.RecordPlayerContextCall)
            : result;
    }

    private object? RecordPlayerContextCall(MethodInfo method, object?[]? arguments, object? result, object proxy)
    {
        var tag = RecordingProxy<IPlayerContext>.TagOf(proxy);
        if (method.Name == nameof(IContext.SaveChangesAsync) && result is ValueTask<bool> pending)
        {
            return RecordWhenSavedAsync(pending);
        }

        if (method.Name == nameof(IPlayerContext.GetAccountByLoginNameAsync) && arguments?.Length == 2)
        {
            this._events.Enqueue($"load:{tag}");
        }

        return result;

        async ValueTask<bool> RecordWhenSavedAsync(ValueTask<bool> save)
        {
            var saved = await save.ConfigureAwait(false);
            this._events.Enqueue($"saved:{tag}");
            return saved;
        }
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

    /// <summary>
    /// Forwards the calls of an interface to its target, and lets the test record them.
    /// </summary>
    /// <typeparam name="T">The interface.</typeparam>
    public class RecordingProxy<T> : DispatchProxy
        where T : class
    {
        private static int _lastTag;

        private T _target = null!;

        private Func<MethodInfo, object?[]?, object?, object, object?> _onCall = null!;

        private string _tag = string.Empty;

        /// <summary>Creates a proxy of the target.</summary>
        /// <param name="target">The target.</param>
        /// <param name="onCall">Called after each call, with the result; returns the result for the caller.</param>
        /// <returns>The proxy.</returns>
        public static T Create(T target, Func<MethodInfo, object?[]?, object?, object, object?> onCall)
        {
            var proxy = Create<T, RecordingProxy<T>>();
            var recording = (RecordingProxy<T>)(object)proxy;
            recording._target = target;
            recording._onCall = onCall;
            recording._tag = System.Threading.Interlocked.Increment(ref _lastTag).ToString(System.Globalization.CultureInfo.InvariantCulture);
            return proxy;
        }

        /// <summary>Gets the tag of a proxy, which tells it apart from the others in the recorded calls.</summary>
        /// <param name="proxy">The proxy.</param>
        /// <returns>The tag.</returns>
        public static string TagOf(object proxy) => ((RecordingProxy<T>)proxy)._tag;

        /// <inheritdoc />
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            object? result;
            try
            {
                result = targetMethod!.Invoke(this._target, args);
            }
            catch (TargetInvocationException ex) when (ex.InnerException is not null)
            {
                ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
                throw;
            }

            return this._onCall(targetMethod, args, result, this);
        }
    }

    /// <summary>
    /// A login server which records the logins and log-offs.
    /// </summary>
    private sealed class RecordingLoginServer : ILoginServer
    {
        private readonly ILoginServer _target;

        private readonly ConcurrentQueue<string> _events;

        public RecordingLoginServer(ILoginServer target, ConcurrentQueue<string> events)
        {
            this._target = target;
            this._events = events;
        }

        public ValueTask<bool> TryReserveAccountAsync(string accountName, int reservationId) => this._target.TryReserveAccountAsync(accountName, reservationId);

        public ValueTask ReleaseAccountReservationAsync(string accountName, int reservationId) => this._target.ReleaseAccountReservationAsync(accountName, reservationId);

        public async Task<bool> TryLoginAsync(string accountName, byte serverId)
        {
            var result = await this._target.TryLoginAsync(accountName, serverId).ConfigureAwait(false);
            this._events.Enqueue($"login:{serverId}:{result}");
            return result;
        }

        public async ValueTask LogOffAsync(string accountName, byte serverId)
        {
            await this._target.LogOffAsync(accountName, serverId).ConfigureAwait(false);
            this._events.Enqueue($"logoff:{serverId}");
        }

        public ValueTask<Dictionary<string, byte>> GetSnapshotAsync() => this._target.GetSnapshotAsync();
    }
}
