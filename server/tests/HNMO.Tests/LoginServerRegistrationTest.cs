// <copyright file="LoginServerRegistrationTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlugIns;
using HNMO.GameServer;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using BasicModel = HNMO.Persistence.BasicModel;

/// <summary>
/// Tests that the registration of a player at the login server is released, so that the account
/// isn't registered as connected after the session ended.
/// </summary>
[TestFixture]
public class LoginServerRegistrationTest
{
    private const string LoginName = "owner";
    private const string Password = "password";

    private readonly List<GameServerContext> _contexts = new();

    /// <summary>
    /// Disposes the game server contexts of the test, which stops their timers.
    /// </summary>
    /// <returns>The task.</returns>
    [TearDown]
    public async Task TearDownAsync()
    {
        foreach (var context in this._contexts)
        {
            await context.DisposeAsync().ConfigureAwait(false);
        }

        this._contexts.Clear();
    }

    /// <summary>
    /// Tests that a player which disconnects after the login server accepted its login, but before
    /// the account was assigned, still has its registration, so that it's logged off.
    /// Previously, the account was logged off by the assigned account, so it stayed registered as
    /// connected and every further login was rejected.
    /// </summary>
    [Test]
    public async ValueTask DisconnectDuringLoginReleasesTheRegistrationAsync()
    {
        Player? player = null;
        Task? disconnect = null;
        var logOffCount = 0;
        var loginServer = new Mock<ILoginServer>();
        loginServer
            .Setup(server => server.TryLoginAsync(LoginName, It.IsAny<byte>()))
            .Returns(() =>
            {
                // The connection is lost while the login server accepts the login.
                disconnect = Task.Run(() => player!.DisconnectAsync().AsTask());
                return Task.FromResult(true);
            });
        loginServer
            .Setup(server => server.LogOffAsync(LoginName, It.IsAny<byte>()))
            .Callback(() => System.Threading.Interlocked.Increment(ref logOffCount))
            .Returns(ValueTask.CompletedTask);
        var gameContext = await this.CreateGameServerContextAsync(loginServer.Object).ConfigureAwait(false);
        player = new LoginTestPlayer(gameContext);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
        string? releasedAtDisconnect = null;
        player.PlayerDisconnected += disconnectedPlayer =>
        {
            releasedAtDisconnect = disconnectedPlayer.ReleaseLoginServerRegistration();
            return ValueTask.CompletedTask;
        };

        await new LoginAction().LoginAsync(player, LoginName, Password).ConfigureAwait(false);
        await disconnect!.ConfigureAwait(false);

        // Either CompleteLoginAsync (if it sees Disconnected first) or PlayerDisconnected releases the registration, exactly once.
        var releasedByDisconnect = releasedAtDisconnect == LoginName ? 1 : 0;
        Assert.That(releasedByDisconnect + logOffCount, Is.EqualTo(1));
        Assert.That(player.ReleaseLoginServerRegistration(), Is.Null);
    }

    /// <summary>
    /// Tests that the registration is released by a failed login, so that it isn't logged off twice.
    /// </summary>
    [Test]
    public async ValueTask FailedLoginLogsOffOnceAsync()
    {
        var loginServer = new Mock<ILoginServer>();
        loginServer.Setup(server => server.TryLoginAsync(LoginName, It.IsAny<byte>())).ReturnsAsync(true);
        var gameContext = await this.CreateGameServerContextAsync(loginServer.Object).ConfigureAwait(false);
        var player = new FailingLoginPlayer(gameContext);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);

        await new LoginAction().LoginAsync(player, LoginName, Password).ConfigureAwait(false);

        loginServer.Verify(server => server.LogOffAsync(LoginName, It.IsAny<byte>()), Times.Once);
        Assert.That(player.ReleaseLoginServerRegistration(), Is.Null);
    }

    /// <summary>
    /// Tests that an orphaned registration on the same game server (no live player and no active offline player)
    /// is automatically released on the next login attempt (J7 stale login cleanup).
    /// </summary>
    [Test]
    public async ValueTask StaleRegistrationOnSameServerIsReleasedOnNextLoginAsync()
    {
        var loginServer = new HNMO.LoginServer.LoginServer();
        var gameContext = await this.CreateGameServerContextAsync(loginServer).ConfigureAwait(false);
        Assert.That(await loginServer.TryLoginAsync(LoginName, gameContext.Id).ConfigureAwait(false), Is.True);

        var player = new LoginTestPlayer(gameContext);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
        await new LoginAction().LoginAsync(player, LoginName, Password).ConfigureAwait(false);

        Assert.That(player.PlayerState.CurrentState, Is.EqualTo(PlayerState.Authenticated));
        Assert.That(player.ReleaseLoginServerRegistration(), Is.EqualTo(LoginName));
    }

    /// <summary>
    /// Tests that an active offline player (<see cref="HNMO.GameLogic.Offline.OfflinePlayerManager.IsActive"/>)
    /// prevents stale-registration cleanup from logging off the account on the same server.
    /// </summary>
    [Test]
    public async ValueTask ActiveOfflinePlayerRegistrationIsNotReleasedOnNextLoginAsync()
    {
        var loginServer = new HNMO.LoginServer.LoginServer();
        var gameContext = await this.CreateGameServerContextAsync(loginServer).ConfigureAwait(false);
        Assert.That(await loginServer.TryLoginAsync(LoginName, gameContext.Id).ConfigureAwait(false), Is.True);

        var offlinePlayer = new HNMO.GameLogic.Offline.OfflinePlayer(gameContext);
        Assert.That(gameContext.OfflinePlayerManager.TryAdd(LoginName, offlinePlayer), Is.True);
        try
        {
            var player = new LoginTestPlayer(gameContext);
            await player.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
            await new LoginAction().LoginAsync(player, LoginName, Password).ConfigureAwait(false);

            Assert.That(player.PlayerState.CurrentState, Is.Not.EqualTo(PlayerState.Authenticated));
            Assert.That(player.ReleaseLoginServerRegistration(), Is.Null);
            var snapshot = await loginServer.GetSnapshotAsync().ConfigureAwait(false);
            Assert.That(snapshot.ContainsKey(LoginName), Is.True);
        }
        finally
        {
            await gameContext.OfflinePlayerManager.StopAsync(LoginName).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// A sign-in is remembered for the clean-up of inactive accounts. When that fails the player still gets in.
    /// </summary>
    /// <param name="storeWorks">Whether the time can be saved.</param>
    /// <returns>The task.</returns>
    [Test]
    public async ValueTask SignInTimeIsRecordedAndNeverStopsTheLoginAsync([Values] bool storeWorks)
    {
        var saved = new TaskCompletionSource<HnmoFeatureRow>(TaskCreationOptions.RunContinuationsAsynchronously);
        var store = new Mock<IHnmoPlayerStateRowBackend>();
        store.Setup(s => s.LoadAll(It.IsAny<string>())).Returns([]);
        store.Setup(s => s.UpsertBatch(It.IsAny<IReadOnlyList<HnmoFeatureRow>>(), It.IsAny<IReadOnlyList<(string Feature, string ScopeId)>>()))
            .Callback<IReadOnlyList<HnmoFeatureRow>, IReadOnlyList<(string Feature, string ScopeId)>>((rows, _) =>
            {
                if (rows.FirstOrDefault(r => r.Feature == AccountLastLogin.FeatureKey) is not { } row)
                {
                    return;
                }

                saved.TrySetResult(row);
                if (!storeWorks)
                {
                    throw new InvalidOperationException("The database is away.");
                }
            });
        var key = HnmoStateStore.ResolveStateFilePath(HnmoStateStore.StateFileName) ?? System.IO.Path.GetFullPath(HnmoStateStore.StateFileName);
        var previousStore = HnmoPlayerStateRowStoreRegistry.GetBackend(key);
        HnmoPlayerStateRowStoreRegistry.RegisterBackend(key, store.Object);
        try
        {
            var gameContext = await this.CreateGameServerContextAsync(new HNMO.LoginServer.LoginServer()).ConfigureAwait(false);
            var player = new LoginTestPlayer(gameContext);
            await player.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);

            await new LoginAction().LoginAsync(player, LoginName, Password).ConfigureAwait(false);

            Assert.That(player.PlayerState.CurrentState, Is.EqualTo(PlayerState.Authenticated));
            var row = await saved.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
            Assert.That(row.ScopeId, Is.EqualTo(LoginName));
            Assert.That(row.PayloadJson, Does.Contain("lastLoginUtc"));
            Assert.That(player.PlayerState.CurrentState, Is.EqualTo(PlayerState.Authenticated));
        }
        finally
        {
            HnmoPlayerStateRowStoreRegistry.RegisterBackend(key, previousStore);
        }
    }

    private async ValueTask<GameServerContext> CreateGameServerContextAsync(ILoginServer loginServer)
    {
        var persistenceContextProvider = new InMemoryPersistenceContextProvider();
        using (var context = persistenceContextProvider.CreateNewContext())
        {
            var account = context.CreateNew<Account>();
            account.LoginName = LoginName;
            account.PasswordHash = BCrypt.Net.BCrypt.HashPassword(Password);
            await context.SaveChangesAsync().ConfigureAwait(false);
        }

        var gameServerContext = LoginTestSetup.CreateGameServerContext(persistenceContextProvider, loginServer);
        this._contexts.Add(gameServerContext);
        return gameServerContext;
    }

    /// <summary>
    /// A player whose login fails after the login server accepted it, because assigning the account fails.
    /// </summary>
    private sealed class FailingLoginPlayer : LoginTestPlayer
    {
        public FailingLoginPlayer(IGameContext gameContext)
            : base(gameContext)
        {
            this.PlayerLoggedIn += _ => throw new InvalidOperationException("Login failed.");
        }
    }
}
