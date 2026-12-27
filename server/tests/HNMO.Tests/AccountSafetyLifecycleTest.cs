// <copyright file="AccountSafetyLifecycleTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading;
using Moq;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.AccountSafety;
using HNMO.GameLogic.PlugIns.Moderation;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.Login;
using HNMO.GameServer;
using HNMO.Interfaces;
using HNMO.Persistence;

/// <summary>
/// The lifecycle of a game login in the account safety (<see cref="AccountSafetyPlugIn"/>) with the real
/// <see cref="LoginAction"/>, the real login server and the plug-in's real store on a test backend: where a success is
/// recorded, what a disconnect, a refusal or a failing history write does at each step, and when the new-address warning
/// is shown. A success stands for a game session which the server accepted: the account was assigned
/// (<see cref="Player.SetAccountAsync"/>) while the connection was alive; it's recorded once per connection.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class AccountSafetyLifecycleTest
{
    private const string Login = "safe1";
    private const string Password = "right";
    private const string AddressA = "198.51.100.7";
    private const string AddressB = "203.0.113.9";

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    private readonly List<GameServerContext> _contexts = new();

    private string _file = null!;
    private AccountSafetyTestBackend _backend = null!;
    private LoginServer.LoginServer _loginServer = null!;
    private Mock<IPlayerContext> _playerContext = null!;
    private GameServerContext _context = null!;
    private AccountSafetyPlugIn _plugIn = null!;
    private BanManagerService _banService = null!;
    private Func<string, Account?> _loadAccount = null!;
    private bool _authenticationThrows;

    /// <summary>
    /// A game server with the plug-in on its own state file (on <see cref="AccountSafetyTestBackend"/>).
    /// </summary>
    [SetUp]
    public void SetUp()
    {
        AccountSafetyEngine.WorkFactor = 4;
        LoginAttemptGuard.Reset();
        this._authenticationThrows = false;
        this._loadAccount = name => new Persistence.BasicModel.Account { LoginName = name };
        this._file = Path.Combine(Path.GetTempPath(), $"hnmo-safety-lifecycle-{Guid.NewGuid():N}.json");
        this._backend = new AccountSafetyTestBackend();
        HnmoPlayerStateRowStoreRegistry.RegisterBackend(HnmoStateStore.ResolveStateFilePath(this._file)!, this._backend);

        this._loginServer = new LoginServer.LoginServer();
        this._playerContext = new Mock<IPlayerContext> { DefaultValue = DefaultValue.Mock };
        this._playerContext
            .Setup(c => c.AuthenticateAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns((string _, string password, CancellationToken _) => this._authenticationThrows
                ? throw new InvalidOperationException("Simulated database failure while checking the password.")
                : new ValueTask<AccountState?>(password == Password ? AccountState.Normal : null));
        this._playerContext
            .Setup(c => c.GetAccountByLoginNameAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns((string name, CancellationToken _) => new ValueTask<Account?>(this._loadAccount(name)));
        this._banService = new BanManagerService(new InMemoryHnmoPlayerStateRowBackend());
        this._context = this.CreateContext(10);
        this._plugIn = this.ActivatePlugIn(this._context, new AccountSafetyConfiguration { FileName = this._file, NotifyNewAddress = true });
    }

    /// <summary>Disposes the contexts.</summary>
    /// <returns>The task.</returns>
    [TearDown]
    public async Task TearDownAsync()
    {
        foreach (var context in this._contexts)
        {
            await context.DisposeAsync().ConfigureAwait(false);
        }

        this._contexts.Clear();
        LoginAttemptGuard.Reset();
        File.Delete(this._file);
    }

    // ---- Section 1: the login lifecycle --------------------------------------------------------------------------

    /// <summary>
    /// A disconnect after the state became <see cref="PlayerState.Authenticated"/> but before the account was set: the
    /// plug-in's wait for the account goes with the connection, and an account set after that (the login racing past its
    /// own disconnect check) doesn't count as a success.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task DisconnectBeforeTheAccountIsSetLeavesNoHandlerAndNoSuccessAsync()
    {
        var player = await this.NewPlayerAsync(AddressA).ConfigureAwait(false);
        Assert.That(await player.PlayerState.TryAdvanceToAsync(PlayerState.Authenticated).ConfigureAwait(false), Is.True);
        Assert.That(LoggedInHandlers(player), Is.EqualTo(1), "the plug-in waits for the account");

        await player.DisconnectAsync().ConfigureAwait(false);
        Assert.That(LoggedInHandlers(player), Is.EqualTo(0), "the wait ends with the connection");

        await player.SetAccountAsync(new Persistence.BasicModel.Account { LoginName = Login }).ConfigureAwait(false);
        Assert.That(this.History(), Is.Empty, "no success for a connection which was gone before the account was set");
    }

    /// <summary>
    /// The same window through <see cref="LoginAction"/>: the connection drops while the account's
    /// <see cref="Player.PlayerLoggedIn"/> subscribers run, before the plug-in's. No success, nothing left subscribed,
    /// the login server registration released.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task DisconnectWhileTheAccountIsBeingSetRecordsNoSuccessAsync()
    {
        var player = await this.NewPlayerAsync(AddressA).ConfigureAwait(false);
        var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        player.PlayerLoggedIn += async _ =>
        {
            reached.TrySetResult();
            await release.Task.ConfigureAwait(false);
        };

        var login = Task.Run(async () => await this.Action().LoginAsync(player, Login, Password).ConfigureAwait(false));
        await reached.Task.WaitAsync(Timeout).ConfigureAwait(false);
        await player.DisconnectAsync().ConfigureAwait(false);
        release.SetResult();
        await login.WaitAsync(Timeout).ConfigureAwait(false);

        Assert.That(this.History(), Is.Empty);
        Assert.That(LoggedInHandlers(player), Is.EqualTo(1), "only the test's own gate is left");
        Assert.That(await this._loginServer.GetSnapshotAsync().ConfigureAwait(false), Does.Not.ContainKey(Login));
    }

    /// <summary>
    /// The connection drops while the plug-in saves the success: it stays one success (the server had accepted the
    /// session), saved once, and the registration is released.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task DisconnectDuringTheHistorySaveKeepsOneSuccessAsync()
    {
        var player = await this.NewPlayerAsync(AddressA).ConfigureAwait(false);
        using var gate = new ManualResetEventSlim(false);
        this._backend.Gate = gate;

        var login = Task.Run(async () => await this.Action().LoginAsync(player, Login, Password).ConfigureAwait(false));
        Assert.That(this._backend.Entered.Wait(Timeout), Is.True, "the save started");
        var disconnect = Task.Run(async () => await player.DisconnectAsync().ConfigureAwait(false));
        await Task.Delay(100).ConfigureAwait(false);
        gate.Set();
        await Task.WhenAll(login, disconnect).WaitAsync(Timeout).ConfigureAwait(false);
        this._backend.Gate = null;

        Assert.That(this.History().Select(l => (l.Address, l.Success)), Is.EqualTo(new[] { (AddressA, true) }));
        Assert.That(this.PersistedHistory(), Has.Count.EqualTo(1), "saved once");
        Assert.That(LoggedInHandlers(player), Is.EqualTo(0));
        Assert.That(await this._loginServer.GetSnapshotAsync().ConfigureAwait(false), Does.Not.ContainKey(Login));
    }

    /// <summary>
    /// The connection drops after the account was set but before the client got "Ok": one success (recorded when the
    /// account was set, before the "Ok"), the registration released.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task DisconnectBeforeTheOkKeepsOneSuccessAsync()
    {
        var player = await this.NewPlayerAsync(AddressA).ConfigureAwait(false);
        var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        LoginResults(player)
            .Setup(p => p.ShowLoginResultAsync(LoginResult.Ok))
            .Returns(() =>
            {
                reached.TrySetResult();
                return new ValueTask(release.Task);
            });

        var login = Task.Run(async () => await this.Action().LoginAsync(player, Login, Password).ConfigureAwait(false));
        await reached.Task.WaitAsync(Timeout).ConfigureAwait(false);
        Assert.That(this.History(), Has.Count.EqualTo(1), "recorded before the Ok");
        await player.DisconnectAsync().ConfigureAwait(false);
        release.SetResult();
        await login.WaitAsync(Timeout).ConfigureAwait(false);

        Assert.That(this.History().Count(l => l.Success), Is.EqualTo(1));
        Assert.That(LoggedInHandlers(player), Is.EqualTo(0));
        Assert.That(await this._loginServer.GetSnapshotAsync().ConfigureAwait(false), Does.Not.ContainKey(Login));
    }

    /// <summary>
    /// Documents the cleanup when sending "Ok" fails: <c>InvokeViewPlugInAsync</c> logs and swallows the error, so the
    /// login completes (one success, recorded before the "Ok"; the registration kept for the session), and the
    /// registration is released when the broken connection is disconnected.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task FailingOkDocumentsTheCleanupAsync()
    {
        var player = await this.NewPlayerAsync(AddressA).ConfigureAwait(false);
        LoginResults(player)
            .Setup(p => p.ShowLoginResultAsync(LoginResult.Ok))
            .Returns(() => ValueTask.FromException(new IOException("Simulated broken connection.")));

        await this.Action().LoginAsync(player, Login, Password).ConfigureAwait(false);

        Assert.That(this.History().Count(l => l.Success), Is.EqualTo(1));
        LoginResults(player).Verify(p => p.ShowLoginResultAsync(LoginResult.ConnectionError), Times.Never);
        Assert.That(player.PlayerState.CurrentState, Is.EqualTo(PlayerState.Authenticated));
        Assert.That(player.Account, Is.Not.Null);
        Assert.That(await this._loginServer.GetSnapshotAsync().ConfigureAwait(false), Contains.Key(Login));

        await player.DisconnectAsync().ConfigureAwait(false);
        Assert.That(await this._loginServer.GetSnapshotAsync().ConfigureAwait(false), Does.Not.ContainKey(Login));
        Assert.That(LoggedInHandlers(player), Is.EqualTo(0));
    }

    /// <summary>
    /// The account can't be loaded after the password check (none, or the database fails): no history entry (it's
    /// not a wrong password), no subscription, the registration released, the connection stays at the login screen.
    /// </summary>
    /// <param name="throws">Whether the load throws (else it finds nothing).</param>
    /// <returns>The task.</returns>
    [TestCase(false)]
    [TestCase(true)]
    public async Task AccountLoadFailureRecordsNothingAsync(bool throws)
    {
        await this.SeedSuccessAsync(AddressA).ConfigureAwait(false);
        this._loadAccount = _ => throws ? throw new InvalidOperationException("Simulated database failure.") : null;
        var player = await this.NewPlayerAsync(AddressB).ConfigureAwait(false);

        await this.Action().LoginAsync(player, Login, Password).ConfigureAwait(false);

        LoginResults(player).Verify(p => p.ShowLoginResultAsync(LoginResult.ConnectionError), Times.Once);
        Assert.That(player.PlayerState.CurrentState, Is.EqualTo(PlayerState.LoginScreen));
        Assert.That(this.History(), Has.Count.EqualTo(1), "only the seeded success");
        Assert.That(LoggedInHandlers(player), Is.EqualTo(0));
        Assert.That(await this._loginServer.GetSnapshotAsync().ConfigureAwait(false), Does.Not.ContainKey(Login));
    }

    /// <summary>
    /// Refused logins (the account is online, the server is full) aren't recorded and leave nothing subscribed.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task RefusedLoginsRecordNothingAsync()
    {
        await this.SeedSuccessAsync(AddressA).ConfigureAwait(false);

        // Online on another game server.
        Assert.That(await this._loginServer.TryLoginAsync(Login, 7).ConfigureAwait(false), Is.True);
        var online = await this.NewPlayerAsync(AddressB).ConfigureAwait(false);
        await this.Action().LoginAsync(online, Login, Password).ConfigureAwait(false);
        LoginResults(online).Verify(p => p.ShowLoginResultAsync(LoginResult.AccountAlreadyConnected), Times.Once);
        Assert.That(LoggedInHandlers(online), Is.EqualTo(0));
        await this._loginServer.LogOffAsync(Login, 7).ConfigureAwait(false);

        // A full game server (one place, taken by another account).
        var full = this.CreateContext(1);
        this.ActivatePlugIn(full, this._plugIn.Configuration!);
        var other = await this.NewPlayerAsync(AddressA, full).ConfigureAwait(false);
        await this.Action().LoginAsync(other, "other1", Password).ConfigureAwait(false);
        Assert.That(other.Account, Is.Not.Null);
        var refused = await this.NewPlayerAsync(AddressB, full).ConfigureAwait(false);
        await this.Action().LoginAsync(refused, Login, Password).ConfigureAwait(false);
        LoginResults(refused).Verify(p => p.ShowLoginResultAsync(LoginResult.ServerIsFull), Times.Once);
        Assert.That(LoggedInHandlers(refused), Is.EqualTo(0));

        Assert.That(this.History(), Has.Count.EqualTo(1), "only the seeded success");
        Assert.That(await this._loginServer.GetSnapshotAsync().ConfigureAwait(false), Does.Not.ContainKey(Login));
    }

    /// <summary>
    /// A login packet sent twice on one connection, one after the other or at the same time: one success.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task DuplicateLoginPacketsRecordOneSuccessAsync()
    {
        var player = await this.NewPlayerAsync(AddressA).ConfigureAwait(false);
        await this.Action().LoginAsync(player, Login, Password).ConfigureAwait(false);
        await this.Action().LoginAsync(player, Login, Password).ConfigureAwait(false);
        Assert.That(this.History().Count(l => l.Success), Is.EqualTo(1));
        await player.DisconnectAsync().ConfigureAwait(false);

        // The results are collected here: a mock which is used for the first time by both packets at once can miss a call.
        var twice = await this.NewPlayerAsync(AddressA).ConfigureAwait(false);
        var results = new ConcurrentQueue<LoginResult>();
        LoginResults(twice).Setup(p => p.ShowLoginResultAsync(It.IsAny<LoginResult>())).Returns((LoginResult result) =>
        {
            results.Enqueue(result);
            return ValueTask.CompletedTask;
        });
        await Task.WhenAll(
            Task.Run(async () => await this.Action().LoginAsync(twice, Login, Password).ConfigureAwait(false)),
            Task.Run(async () => await this.Action().LoginAsync(twice, Login, Password).ConfigureAwait(false))).WaitAsync(Timeout).ConfigureAwait(false);
        Assert.That(this.History().Count(l => l.Success), Is.EqualTo(2), "one more for the second connection");
        Assert.That(LoggedInHandlers(twice), Is.EqualTo(0));
        Assert.That(results.Count(r => r == LoginResult.Ok), Is.EqualTo(1), "one answer that the login worked");
    }

    /// <summary>
    /// The history backend fails while the success is saved: the login still succeeds (Ok, account, registration
    /// kept), and the entry is saved later, exactly once, without another login.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task HistoryWriteFailureDoesNotBreakAValidLoginAsync()
    {
        this._backend.FailNext(1);
        var player = await this.NewPlayerAsync(AddressA).ConfigureAwait(false);

        await this.Action().LoginAsync(player, Login, Password).ConfigureAwait(false);

        Assert.That(this._backend.Failures, Is.EqualTo(1), "the write failed");
        LoginResults(player).Verify(p => p.ShowLoginResultAsync(LoginResult.Ok), Times.Once);
        LoginResults(player).Verify(p => p.ShowLoginResultAsync(LoginResult.ConnectionError), Times.Never);
        Assert.That(player.Account?.LoginName, Is.EqualTo(Login));
        Assert.That(await this._loginServer.GetSnapshotAsync().ConfigureAwait(false), Contains.Key(Login), "the registration is kept for the live session");
        Assert.That(this.History(), Has.Count.EqualTo(1), "kept in memory");
        Assert.That(this.PersistedHistory(), Is.Empty, "not saved yet");

        // Any later save of the store (here: another account's login) retries it.
        var other = await this.NewPlayerAsync(AddressB).ConfigureAwait(false);
        await this.Action().LoginAsync(other, "other2", Password).ConfigureAwait(false);
        Assert.That(this.PersistedHistory(), Has.Count.EqualTo(1), "saved once by the retry");

        await player.DisconnectAsync().ConfigureAwait(false);
        Assert.That(await this._loginServer.GetSnapshotAsync().ConfigureAwait(false), Does.Not.ContainKey(Login));
    }

    /// <summary>
    /// The history backend fails while a wrong password is recorded: the login is refused normally and still counts
    /// for the wrong-password limit (<see cref="LoginAttemptGuard"/>).
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task HistoryWriteFailureKeepsTheWrongPasswordLimitAsync()
    {
        await this.SeedSuccessAsync(AddressA).ConfigureAwait(false);
        this._backend.FailNext(100);
        var player = await this.NewPlayerAsync(AddressB).ConfigureAwait(false);

        for (var i = 0; i < LoginAttemptGuard.MaximumFailuresPerAccount; i++)
        {
            await this.Action().LoginAsync(player, Login, "wrong").ConfigureAwait(false);
        }

        Assert.That(LoginAttemptGuard.IsLocked(Login, AddressB), Is.True);
        Assert.That(this.History().Count(l => !l.Success), Is.EqualTo(LoginAttemptGuard.MaximumFailuresPerAccount));
        this._backend.FailNext(0);
    }

    /// <summary>
    /// Owner policy: a database failure while the password is checked is not a wrong password. The player gets
    /// "ConnectionError" (not "InvalidPassword"), no failed login is recorded and nothing counts for the wrong-password
    /// limit, so the right password works as soon as the database is back.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task BackendErrorDuringThePasswordCheckIsNotAWrongPasswordAsync()
    {
        await this.SeedSuccessAsync(AddressA).ConfigureAwait(false);
        this._authenticationThrows = true;
        var player = await this.NewPlayerAsync(AddressB).ConfigureAwait(false);

        for (var i = 0; i < LoginAttemptGuard.MaximumFailuresPerAccount + 1; i++)
        {
            await this.Action().LoginAsync(player, Login, Password).ConfigureAwait(false);
        }

        LoginResults(player).Verify(p => p.ShowLoginResultAsync(LoginResult.ConnectionError), Times.Exactly(LoginAttemptGuard.MaximumFailuresPerAccount + 1));
        LoginResults(player).Verify(p => p.ShowLoginResultAsync(LoginResult.InvalidPassword), Times.Never);
        Assert.That(this.History().Count(l => !l.Success), Is.EqualTo(0), "no failed login recorded");
        Assert.That(LoginAttemptGuard.IsLocked(Login, AddressB), Is.False, "not throttled by backend errors");

        this._authenticationThrows = false;
        var next = await this.NewPlayerAsync(AddressB).ConfigureAwait(false);
        await this.Action().LoginAsync(next, Login, Password).ConfigureAwait(false);
        Assert.That(next.Account?.LoginName, Is.EqualTo(Login), "the right password works once the database is back");
    }

    /// <summary>
    /// Owner policy, ticket path: the shared ticket store can't be reached. "ConnectionError" (not "InvalidPassword"),
    /// no failed login, nothing counted; a rejected ticket still counts as before.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TicketStoreErrorIsNotAFailedLoginAsync()
    {
        await this.SeedSuccessAsync(AddressA).ConfigureAwait(false);
        var player = await this.NewPlayerAsync(AddressB).ConfigureAwait(false);

        for (var i = 0; i < LoginAttemptGuard.MaximumFailuresPerAccount + 1; i++)
        {
            await this.Action().LoginWithTicketAsync(player, Login, "ticket", () => ValueTask.FromException<bool>(new TimeoutException("Simulated shared ticket store failure."))).ConfigureAwait(false);
        }

        LoginResults(player).Verify(p => p.ShowLoginResultAsync(LoginResult.ConnectionError), Times.Exactly(LoginAttemptGuard.MaximumFailuresPerAccount + 1));
        LoginResults(player).Verify(p => p.ShowLoginResultAsync(LoginResult.InvalidPassword), Times.Never);
        Assert.That(this.History().Count(l => !l.Success), Is.EqualTo(0));
        Assert.That(LoginAttemptGuard.IsLocked(Login, AddressB), Is.False);

        await this.Action().LoginWithTicketAsync(player, Login, "ticket", () => ValueTask.FromResult(false)).ConfigureAwait(false);
        LoginResults(player).Verify(p => p.ShowLoginResultAsync(LoginResult.InvalidPassword), Times.Once);
        Assert.That(this.History().Count(l => !l.Success), Is.EqualTo(1), "a rejected ticket is still a failed login");
    }

    // ---- Section 2: logout, reconnect and the warning -------------------------------------------------------------

    /// <summary>
    /// From A, then from B: one success per connection; the warning is shown once, when B first enters the world;
    /// changing the character, going back to the selection, warping and a repeated client-ready don't repeat it.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OneWarningPerNewAddressSessionAsync()
    {
        await this.SeedSuccessAsync(AddressA).ConfigureAwait(false);
        var player = await this.NewPlayerAsync(AddressB).ConfigureAwait(false);
        await this.Action().LoginAsync(player, Login, Password).ConfigureAwait(false);

        await EnterWorldAsync(player).ConfigureAwait(false);
        Assert.That(Warnings(player), Has.Count.EqualTo(1));
        Assert.That(Warnings(player)[0], Does.Contain("198.51.x.x"), "A, masked");

        Assert.That(await player.PlayerState.TryAdvanceToAsync(PlayerState.ChangingMap).ConfigureAwait(false), Is.True, "warp");
        Assert.That(await player.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false), Is.True, "client ready");
        Assert.That(await player.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false), Is.False, "a repeated client ready");
        Assert.That(await player.PlayerState.TryAdvanceToAsync(PlayerState.CharacterSelection).ConfigureAwait(false), Is.True, "change the character");
        Assert.That(await player.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false), Is.True);
        Assert.That(await player.PlayerState.TryAdvanceToAsync(PlayerState.Authenticated).ConfigureAwait(false), Is.True, "back to the selection (LogoutAction)");
        await EnterWorldAsync(player).ConfigureAwait(false);

        Assert.That(Warnings(player), Has.Count.EqualTo(1));
        Assert.That(this.History().Select(l => (l.Address, l.Success)), Is.EqualTo(new[] { (AddressB, true), (AddressA, true) }));
    }

    /// <summary>
    /// A full logout and a new login from the same address: one more success each time, no warning.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ReloginFromTheSameAddressHasNoWarningAsync()
    {
        for (var i = 0; i < 3; i++)
        {
            var player = await this.NewPlayerAsync(AddressA).ConfigureAwait(false);
            await this.Action().LoginAsync(player, Login, Password).ConfigureAwait(false);
            await EnterWorldAsync(player).ConfigureAwait(false);
            Assert.That(Warnings(player), Is.Empty);
            await player.DisconnectAsync().ConfigureAwait(false);
        }

        Assert.That(this.History().Count(l => l.Success), Is.EqualTo(3));
        Assert.That(this.PersistedHistory(), Has.Count.EqualTo(3));
    }

    /// <summary>
    /// The web game's ticket login (also its reconnect) and the desktop's login (also its reconnect): one success per
    /// accepted session, a rejected ticket and a wrong password none; the warning once for the new address.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TicketAndDesktopReconnectRecordOneSuccessPerSessionAsync()
    {
        await this.SeedSuccessAsync(AddressA).ConfigureAwait(false);
        var tickets = new WebLoginTicketStore();

        var probe = await this.NewPlayerAsync(AddressB).ConfigureAwait(false);
        await this.Action().LoginWithTicketAsync(probe, Login, "not-a-ticket", tickets).ConfigureAwait(false);
        await this.Action().LoginAsync(probe, Login, "wrong").ConfigureAwait(false);
        Assert.That(probe.Account, Is.Null);

        var web = await this.NewPlayerAsync(AddressB).ConfigureAwait(false);
        await this.Action().LoginWithTicketAsync(web, Login, tickets.Issue(Login).Ticket, tickets).ConfigureAwait(false);
        await EnterWorldAsync(web).ConfigureAwait(false);
        Assert.That(Warnings(web), Has.Count.EqualTo(1));
        await web.DisconnectAsync().ConfigureAwait(false);

        // The web reconnect: a new ticket, a new connection, the same address.
        var webAgain = await this.NewPlayerAsync(AddressB).ConfigureAwait(false);
        await this.Action().LoginWithTicketAsync(webAgain, Login, tickets.Issue(Login).Ticket, tickets).ConfigureAwait(false);
        await EnterWorldAsync(webAgain).ConfigureAwait(false);
        Assert.That(Warnings(webAgain), Is.Empty);
        await webAgain.DisconnectAsync().ConfigureAwait(false);

        // The desktop reconnect: the login again on a new connection.
        var desktop = await this.NewPlayerAsync(AddressB).ConfigureAwait(false);
        await this.Action().LoginAsync(desktop, Login, Password).ConfigureAwait(false);
        await EnterWorldAsync(desktop).ConfigureAwait(false);
        Assert.That(Warnings(desktop), Is.Empty);

        Assert.That(this.History().Select(l => (l.Address, l.Success)), Is.EqualTo(new[]
        {
            (AddressB, true),
            (AddressB, true),
            (AddressB, true),
            (AddressB, false),
            (AddressB, false),
            (AddressA, true),
        }));
    }

    /// <summary>
    /// The warning is one message which fits one packet (241 bytes; <c>ShowMessagePlugIn</c> splits longer ones), in
    /// Vietnamese and English, with the longest times and addresses.
    /// </summary>
    /// <param name="culture">The player's culture.</param>
    /// <param name="previous">The previous address.</param>
    /// <returns>The task.</returns>
    [TestCase("vi-VN", "255.255.255.255")]
    [TestCase("en-AU", "255.255.255.255")]
    [TestCase("vi-VN", "fe80:ffff:ffff:ffff:ffff:ffff:ffff:ffff")]
    public async Task TheWarningFitsOnePacketAsync(string culture, string previous)
    {
        var engine = this._plugIn.GetEngine();
        engine.RecordLogin(Login, previous, "website", true, new DateTime(2026, 12, 31, 12, 59, 0, DateTimeKind.Utc));
        var player = await this.NewPlayerAsync(AddressB).ConfigureAwait(false);
        player.Culture = CultureInfo.GetCultureInfo(culture);
        await this.Action().LoginAsync(player, Login, Password).ConfigureAwait(false);
        await EnterWorldAsync(player).ConfigureAwait(false);

        var warnings = Warnings(player);
        Assert.That(warnings, Has.Count.EqualTo(1));
        Assert.That(Encoding.UTF8.GetByteCount(warnings[0]), Is.LessThanOrEqualTo(241), warnings[0]);
    }

    /// <summary>
    /// The same address written another way (IPv4 and IPv4-mapped IPv6, IPv6 with or without zeros) is not a new
    /// address; A, B, A warns twice; a missing address never warns. The masking stays as it was.
    /// </summary>
    [Test]
    public void TheSameAddressInAnotherNotationIsNotNew()
    {
        SafetyLoginEntry At(string address) => new() { Address = address, Success = true };

        Assert.That(AccountSafetyEngine.IsNewAddress(At(AddressA), "::ffff:" + AddressA), Is.False);
        Assert.That(AccountSafetyEngine.IsNewAddress(At("::FFFF:" + AddressA), AddressA), Is.False);
        Assert.That(AccountSafetyEngine.IsNewAddress(At("2001:db8::1"), "2001:0DB8:0:0:0:0:0:1"), Is.False);
        Assert.That(AccountSafetyEngine.IsNewAddress(At(AddressA), " " + AddressA + " "), Is.False);
        Assert.That(AccountSafetyEngine.IsNewAddress(At(AddressA), AddressB), Is.True);
        Assert.That(AccountSafetyEngine.IsNewAddress(At(AddressA), "::ffff:" + AddressB), Is.True);
        Assert.That(AccountSafetyEngine.IsNewAddress(At("2001:db8::1"), "2001:db8::2"), Is.True);
        Assert.That(AccountSafetyEngine.IsNewAddress(At(AddressA), null), Is.False);
        Assert.That(AccountSafetyEngine.IsNewAddress(At(string.Empty), AddressA), Is.False);
        Assert.That(AccountSafetyEngine.IsNewAddress(null, AddressA), Is.False);
        Assert.That(AccountSafetyEngine.IsNewAddress(At("not an address"), "NOT AN ADDRESS"), Is.False, "other text compares as before");

        Assert.That(AccountSafetyEngine.Mask("::ffff:" + AddressA), Is.EqualTo("198.51.x.x"));
        Assert.That(AccountSafetyEngine.Mask(AddressA), Is.EqualTo("198.51.x.x"));
        Assert.That(AccountSafetyEngine.Mask("2001:0db8:0:0:0:0:0:1"), Is.EqualTo("2001:db8:x:x"));
    }

    /// <summary>
    /// Through the plug-in: A, then A as an IPv4-mapped IPv6 address: no warning; B, then A: a warning each.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MappedAddressDoesNotWarnInTheGameAsync()
    {
        await this.SeedSuccessAsync(AddressA).ConfigureAwait(false);
        Assert.That(await this.LoginAndEnterAsync("::ffff:" + AddressA).ConfigureAwait(false), Is.Empty);
        Assert.That(await this.LoginAndEnterAsync(AddressB).ConfigureAwait(false), Has.Count.EqualTo(1));
        Assert.That(await this.LoginAndEnterAsync(AddressA).ConfigureAwait(false), Has.Count.EqualTo(1), "A after B");
        Assert.That(await this.LoginAndEnterAsync(null).ConfigureAwait(false), Is.Empty, "no address");
    }

    /// <summary>
    /// With <see cref="AccountSafetyConfiguration.NotifyNewAddress"/> off, the history still grows and nothing is shown.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task NoWarningWhenItsOffAsync()
    {
        this._plugIn.Configuration = new AccountSafetyConfiguration { FileName = this._file, NotifyNewAddress = false };
        await this.SeedSuccessAsync(AddressA).ConfigureAwait(false);
        Assert.That(await this.LoginAndEnterAsync(AddressB).ConfigureAwait(false), Is.Empty);
        Assert.That(this.History().Count(l => l.Success), Is.EqualTo(2));
    }

    /// <summary>
    /// Owner policy: the baseline moves only when a character enters the world. Logins from B which stop at the
    /// character selection (twice) record their success rows but don't consume the warning: the first login from B
    /// which enters the world warns about A; the next one from B doesn't.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task LoginWithoutEnteringTheWorldKeepsTheWarningAsync()
    {
        await this.SeedSuccessAsync(AddressA).ConfigureAwait(false);
        for (var i = 0; i < 2; i++)
        {
            var player = await this.NewPlayerAsync(AddressB).ConfigureAwait(false);
            await this.Action().LoginAsync(player, Login, Password).ConfigureAwait(false);
            Assert.That(await player.PlayerState.TryAdvanceToAsync(PlayerState.CharacterSelection).ConfigureAwait(false), Is.True);
            await player.DisconnectAsync().ConfigureAwait(false);
            Assert.That(Warnings(player), Is.Empty);
        }

        Assert.That(this.History().Count(l => l.Success), Is.EqualTo(3), "the success rows are still recorded at login");

        var warnings = await this.LoginAndEnterAsync(AddressB).ConfigureAwait(false);
        Assert.That(warnings, Has.Count.EqualTo(1), "the first world entry from B warns");
        Assert.That(warnings[0], Does.Contain("198.51.x.x"), "about A, the last world entry");
        Assert.That(await this.LoginAndEnterAsync(AddressB).ConfigureAwait(false), Is.Empty, "B is the baseline now");
        Assert.That(this.PersistedBaselineAddress(), Is.EqualTo(AddressB), "the baseline is saved");
    }

    /// <summary>
    /// Owner policy: a login from B which doesn't enter the world, then one from A which does: no warning (A is still
    /// the baseline), and B never became the baseline.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AnUnusedLoginFromANewAddressDoesNotWarnTheNextWorldEntryAsync()
    {
        await this.SeedSuccessAsync(AddressA).ConfigureAwait(false);
        var player = await this.NewPlayerAsync(AddressB).ConfigureAwait(false);
        await this.Action().LoginAsync(player, Login, Password).ConfigureAwait(false);
        await player.DisconnectAsync().ConfigureAwait(false);

        Assert.That(await this.LoginAndEnterAsync(AddressA).ConfigureAwait(false), Is.Empty);
        Assert.That(this.PersistedBaselineAddress(), Is.EqualTo(AddressA));
    }

    /// <summary>
    /// Owner policy (unchanged): a website success from B just before the game login from B (the account page,
    /// <c>POST api/website/account-safety/account</c>) moves the baseline, so the game doesn't warn about the last world
    /// entry from A. A website success from B after the game entered the world from A, then a world entry from A: the
    /// website login is the baseline, so it warns about B.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task WebsiteSuccessMovesTheBaselineAsync()
    {
        await this.SeedSuccessAsync(AddressA).ConfigureAwait(false);
        this._plugIn.GetEngine().RecordLogin(Login, AddressB, "website", true, DateTime.UtcNow);
        var tickets = new WebLoginTicketStore();
        var web = await this.NewPlayerAsync(AddressB).ConfigureAwait(false);
        await this.Action().LoginWithTicketAsync(web, Login, tickets.Issue(Login).Ticket, tickets).ConfigureAwait(false);
        await EnterWorldAsync(web).ConfigureAwait(false);
        Assert.That(Warnings(web), Is.Empty);
        await web.DisconnectAsync().ConfigureAwait(false);

        this._plugIn.GetEngine().RecordLogin(Login, AddressB, "website", true, DateTime.UtcNow);
        var desktop = await this.NewPlayerAsync(AddressA).ConfigureAwait(false);
        await this.Action().LoginAsync(desktop, Login, Password).ConfigureAwait(false);
        await EnterWorldAsync(desktop).ConfigureAwait(false);
        Assert.That(Warnings(desktop), Has.Count.EqualTo(1));
        Assert.That(Warnings(desktop)[0], Does.Contain("203.0.x.x").And.Contain("the website"));

        this._plugIn.GetEngine().RecordLogin(Login, AddressA, "website", false, DateTime.UtcNow);
        Assert.That(this._plugIn.GetEngine().Baseline(Login)?.Address, Is.EqualTo(AddressA), "a failed website login isn't a baseline");
    }

    /// <summary>
    /// Accounts saved before the baseline existed: their last successful login is the baseline until the first world
    /// entry, so the first world entry from another address still warns.
    /// </summary>
    [Test]
    public void AnOldRecordStartsFromItsLastSuccess()
    {
        var engine = this._plugIn.GetEngine();
        engine.Store.Data.Accounts[Login] = new SafetyAccountRecord
        {
            Logins = { new SafetyLoginEntry { AtUtc = DateTime.UtcNow.AddHours(-1), Address = AddressA, Source = "game", Success = true } },
        };

        engine.RecordLogin(Login, AddressB, "game", true, DateTime.UtcNow);
        var (previous, isNew) = engine.EnterWorld(Login, AddressB, DateTime.UtcNow);
        Assert.That(previous?.Address, Is.EqualTo(AddressA));
        Assert.That(isNew, Is.True);
        Assert.That(engine.EnterWorld(Login, AddressB, DateTime.UtcNow).IsNew, Is.False);
    }

    private static int LoggedInHandlers(Player player) =>
        (typeof(Player).GetField(nameof(Player.PlayerLoggedIn), BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(player) as Delegate)?.GetInvocationList().Length ?? 0;

    private static Mock<IShowLoginResultPlugIn> LoginResults(Player player) => Mock.Get(player.ViewPlugIns.GetPlugIn<IShowLoginResultPlugIn>()!);

    private static List<string> Warnings(Player player) =>
        Mock.Get(player.ViewPlugIns.GetPlugIn<IShowMessagePlugIn>()!).Invocations
            .Where(i => i.Method.Name == nameof(IShowMessagePlugIn.ShowMessageAsync))
            .Select(i => (string)i.Arguments[0])
            .Where(m => m.Contains("another address", StringComparison.Ordinal) || m.Contains("địa chỉ khác", StringComparison.Ordinal))
            .ToList();

    private static async Task EnterWorldAsync(Player player)
    {
        Assert.That(await player.PlayerState.TryAdvanceToAsync(PlayerState.CharacterSelection).ConfigureAwait(false), Is.True);
        Assert.That(await player.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false), Is.True);
    }

    private LoginAction Action() => new(this._banService);

    private IReadOnlyList<SafetyLoginEntry> History() => this._plugIn.GetEngine().Logins(Login, 100);

    /// <summary>The history as a new store reads it from the backend (like a restarted process).</summary>
    private IReadOnlyList<SafetyLoginEntry> PersistedHistory() =>
        new AccountSafetyEngine(new AccountSafetyConfiguration(), new AccountSafetyStore(this._file)).Logins(Login, 100);

    /// <summary>The baseline as a new store reads it from the backend.</summary>
    private string? PersistedBaselineAddress() =>
        new AccountSafetyEngine(new AccountSafetyConfiguration(), new AccountSafetyStore(this._file)).Baseline(Login)?.Address;

    private async Task SeedSuccessAsync(string address)
    {
        var player = await this.NewPlayerAsync(address).ConfigureAwait(false);
        await this.Action().LoginAsync(player, Login, Password).ConfigureAwait(false);
        Assert.That(player.Account, Is.Not.Null);
        await EnterWorldAsync(player).ConfigureAwait(false);
        await player.DisconnectAsync().ConfigureAwait(false);
    }

    private async Task<List<string>> LoginAndEnterAsync(string? address)
    {
        var player = await this.NewPlayerAsync(address).ConfigureAwait(false);
        await this.Action().LoginAsync(player, Login, Password).ConfigureAwait(false);
        Assert.That(player.Account, Is.Not.Null);
        await EnterWorldAsync(player).ConfigureAwait(false);
        await player.DisconnectAsync().ConfigureAwait(false);
        return Warnings(player);
    }

    private async Task<SafetyTestPlayer> NewPlayerAsync(string? address, GameServerContext? context = null)
    {
        context ??= this._context;
        var player = new SafetyTestPlayer(context, address);
        await context.AddPlayerAsync(player).ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
        player.PlayerDisconnected += async disconnected =>
        {
            // Like the game server: log off at the login server, then remove the player.
            if (disconnected.ReleaseLoginServerRegistration() is { } name)
            {
                await context.LoginServer.LogOffAsync(name, context.Id).ConfigureAwait(false);
            }

            await context.RemovePlayerAsync(disconnected).ConfigureAwait(false);
        };
        return player;
    }

    private GameServerContext CreateContext(short maximumPlayers)
    {
        var context = LoginTestSetup.CreateGameServerContext(LoginTestSetup.CreatePersistence(this._playerContext.Object), this._loginServer, maximumPlayers: maximumPlayers);
        this._contexts.Add(context);
        return context;
    }

    private AccountSafetyPlugIn ActivatePlugIn(GameServerContext context, AccountSafetyConfiguration configuration)
    {
        if (AccountSafetyPlugIn.Get(context) is null)
        {
            context.PlugInManager.RegisterPlugInAtPlugInPoint<IPlayerStateChangedPlugIn>(new AccountSafetyPlugIn());
        }

        var plugIn = AccountSafetyPlugIn.Get(context)!;
        plugIn.Configuration = configuration;
        return plugIn;
    }

    /// <summary>A login test player with an address.</summary>
    private sealed class SafetyTestPlayer : LoginTestPlayer, IHasIpAddress
    {
        public SafetyTestPlayer(IGameContext gameContext, string? address)
            : base(gameContext)
        {
            this.IpAddress = address;
        }

        public string? IpAddress { get; }
    }
}
