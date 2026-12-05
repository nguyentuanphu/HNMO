// <copyright file="BridgeIpPolicyTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.AccountSafety;
using HNMO.GameLogic.PlugIns.Moderation;
using HNMO.GameServer;
using HNMO.GameServer.RemoteView;
using HNMO.Interfaces;
using HNMO.Network;
using HNMO.Network.PlugIns;
using HNMO.Persistence;

/// <summary>
/// The address based policies see the browser's address of a web bridge session (the source of its "PROXY" line), not
/// the bridge's loopback address: two browsers (<see cref="AddressA"/>, <see cref="AddressB"/>) come in through the same
/// bridge listener of a real <see cref="DefaultTcpGameServerListener"/>, and the <see cref="RemotePlayer"/>s it creates
/// log in with the real <see cref="LoginAction"/> (which the login packet handler calls after decrypting the packet).
/// </summary>
[TestFixture]
[NonParallelizable]
public class BridgeIpPolicyTest
{
    private const string AddressA = "198.51.100.7";
    private const string AddressB = "203.0.113.9";
    private const string Password = "right";

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    private readonly List<TcpClient> _clients = new();

    private GameServerContext _context = null!;
    private DefaultTcpGameServerListener _listener = null!;
    private Mock<IPlayerContext> _playerContext = null!;
    private Mock<ILoginServer> _loginServer = null!;
    private BanManagerService _banService = null!;
    private TaskCompletionSource<RemotePlayer> _nextPlayer = null!;
    private int _port;
    private int _bridgePort;
    private int _savedOffset;
    private TimeSpan _savedDeadline;
    private string? _safetyFile;

    /// <summary>
    /// Starts a game server listener with its bridge listener on free ports; wrong passwords unless it's <see cref="Password"/>.
    /// </summary>
    /// <returns>The task.</returns>
    [SetUp]
    public async Task SetUpAsync()
    {
        this._savedOffset = ProxyHeader.BridgePortOffset;
        this._savedDeadline = ProxyHeader.RequiredDeadline;
        ProxyHeader.RequiredDeadline = TimeSpan.FromSeconds(2);
        LoginAttemptGuard.Reset();

        this._loginServer = new Mock<ILoginServer>();
        this._loginServer.Setup(l => l.TryLoginAsync(It.IsAny<string>(), It.IsAny<byte>())).ReturnsAsync(true);
        this._playerContext = new Mock<IPlayerContext> { DefaultValue = DefaultValue.Mock };
        this._playerContext
            .Setup(c => c.AuthenticateAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string _, string password, CancellationToken _) => password == Password ? AccountState.Normal : null);
        this._playerContext
            .Setup(c => c.GetAccountByLoginNameAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string loginName, CancellationToken _) => new Persistence.BasicModel.Account { LoginName = loginName });
        this._context = LoginTestSetup.CreateGameServerContext(LoginTestSetup.CreatePersistence(this._playerContext.Object), this._loginServer.Object);
        this._banService = new BanManagerService(new InMemoryHnmoPlayerStateRowBackend());

        (this._port, this._bridgePort) = GetFreePortPair();
        ProxyHeader.BridgePortOffset = this._bridgePort - this._port;
        this._listener = CreateListener(this._context, this._port);
        this._listener.PlayerConnected += async args =>
        {
            // Like GameServer.OnPlayerConnectedAsync.
            var player = (RemotePlayer)args.ConntectedPlayer;
            await this._context.AddPlayerAsync(player).ConfigureAwait(false);
            await player.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
            this._nextPlayer.TrySetResult(player);
        };

        await this._listener.StartAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// Stops the listener and restores the static settings.
    /// </summary>
    /// <returns>The task.</returns>
    [TearDown]
    public async Task TearDownAsync()
    {
        this._listener.Stop();
        foreach (var client in this._clients)
        {
            client.Dispose();
        }

        this._clients.Clear();
        await this._context.DisposeAsync().ConfigureAwait(false);
        ProxyHeader.BridgePortOffset = this._savedOffset;
        ProxyHeader.RequiredDeadline = this._savedDeadline;
        LoginAttemptGuard.Reset();
        if (this._safetyFile is not null)
        {
            File.Delete(this._safetyFile);
            this._safetyFile = null;
        }
    }

    /// <summary>
    /// Policy: <see cref="LoginAttemptGuard"/> (always on; no plug-in). Twenty wrong passwords from browser A, over two
    /// bridge connections, lock address A; browser B through the same bridge listener isn't locked.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task FailedLoginsLockOnlyTheBrowserAddressAsync()
    {
        var a1 = await this.ConnectAsync(AddressA).ConfigureAwait(false);
        var a2 = await this.ConnectAsync(AddressA).ConfigureAwait(false);
        var b = await this.ConnectAsync(AddressB).ConfigureAwait(false);
        var action = new LoginAction(this._banService);

        for (var i = 0; i < LoginAttemptGuard.MaximumFailuresPerAddress; i++)
        {
            // Other accounts each time: only the address limit (20) is reached, not an account's (5).
            await action.LoginAsync(i % 2 == 0 ? a1 : a2, $"guess{i}", "wrong").ConfigureAwait(false);
        }

        Assert.That(LoginAttemptGuard.IsLocked("someone", AddressA), Is.True);
        Assert.That(LoginAttemptGuard.IsLocked("someone", AddressB), Is.False);
        Assert.That(LoginAttemptGuard.IsLocked("someone", "127.0.0.1"), Is.False);

        await action.LoginAsync(a1, "freshA", Password).ConfigureAwait(false);
        await action.LoginAsync(b, "freshB", Password).ConfigureAwait(false);

        this.VerifyAuthenticated("freshA", Times.Never(), "address A is locked");
        this.VerifyAuthenticated("freshB", Times.Once(), "address B isn't");
        Assert.That(a1.Account, Is.Null);
        Assert.That(b.Account?.LoginName, Is.EqualTo("freshB"));
    }

    /// <summary>
    /// Policy: <see cref="LoginAttemptGuard"/>. A session on the players' port from this computer (127.0.0.1, no line) is
    /// still exempt from the address limit, as before.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task LoopbackSessionStaysExemptAsync()
    {
        var local = await this.ConnectAsync(null).ConfigureAwait(false);
        Assert.That(local.IpAddress, Is.EqualTo("127.0.0.1"));
        var action = new LoginAction(this._banService);

        for (var i = 0; i < LoginAttemptGuard.MaximumFailuresPerAddress + 5; i++)
        {
            await action.LoginAsync(local, $"guess{i}", "wrong").ConfigureAwait(false);
        }

        Assert.That(LoginAttemptGuard.IsLocked("someone", "127.0.0.1"), Is.False);
        await action.LoginAsync(local, "freshLocal", Password).ConfigureAwait(false);
        this.VerifyAuthenticated("freshLocal", Times.Once(), "loopback isn't counted per address");
        Assert.That(local.Account?.LoginName, Is.EqualTo("freshLocal"));
    }

    /// <summary>
    /// Policy: network and account bans of <see cref="BanManagerService"/> (an isolated in-memory store, passed to
    /// <see cref="LoginAction"/>). A network ban of browser address A refuses A's login, not B's; an account ban still
    /// refuses that account from B.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task NetworkBanRefusesOnlyTheBannedBrowserAddressAsync()
    {
        this._banService.Issue(BanTargetKind.NetworkBan, AddressA, "Abuse", "Lạm dụng", "test", DateTime.UtcNow, null);
        this._banService.Issue(BanTargetKind.AccountBan, "carol", "Abuse", "Lạm dụng", "test", DateTime.UtcNow, null);
        var a = await this.ConnectAsync(AddressA).ConfigureAwait(false);
        var b = await this.ConnectAsync(AddressB).ConfigureAwait(false);
        var b2 = await this.ConnectAsync(AddressB).ConfigureAwait(false);
        var action = new LoginAction(this._banService);

        await action.LoginAsync(a, "ann", Password).ConfigureAwait(false);
        await action.LoginAsync(b, "bob", Password).ConfigureAwait(false);
        await action.LoginAsync(b2, "carol", Password).ConfigureAwait(false);

        this.VerifyAuthenticated("ann", Times.Never(), "address A is banned");
        this.VerifyAuthenticated("bob", Times.Once(), "address B isn't");
        this.VerifyAuthenticated("carol", Times.Never(), "the account ban applies from B");
        Assert.That(a.Account, Is.Null);
        Assert.That(b.Account?.LoginName, Is.EqualTo("bob"));
        Assert.That(b2.Account, Is.Null);
    }

    /// <summary>
    /// Policy: <see cref="AccountSafetyPlugIn"/> (registered and active, NotifyNewAddress on, own state file). The login
    /// history keeps browser A and browser B apart: A's success, B's wrong password and B's success, and B's login is a
    /// new address compared to A's.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task LoginHistoryRecordsEachBrowserAddressAsync()
    {
        this._safetyFile = Path.Combine(Path.GetTempPath(), $"hnmo-bridge-safety-{Guid.NewGuid():N}.json");
        if (AccountSafetyPlugIn.Get(this._context) is null)
        {
            this._context.PlugInManager.RegisterPlugInAtPlugInPoint<IPlayerStateChangedPlugIn>(new AccountSafetyPlugIn());
        }

        var plugIn = AccountSafetyPlugIn.Get(this._context)!;
        plugIn.Configuration = new AccountSafetyConfiguration { FileName = this._safetyFile, NotifyNewAddress = true };
        var action = new LoginAction(this._banService);

        var a = await this.ConnectAsync(AddressA).ConfigureAwait(false);
        await action.LoginAsync(a, "dana", Password).ConfigureAwait(false);
        Assert.That(a.Account?.LoginName, Is.EqualTo("dana"));
        await a.Connection!.DisconnectAsync().ConfigureAwait(false);
        await WaitUntilAsync(() => a.PlayerState.CurrentState == PlayerState.Finished || a.PlayerState.CurrentState == PlayerState.Disconnected).ConfigureAwait(false);
        await this._context.RemovePlayerAsync(a).ConfigureAwait(false);

        var b = await this.ConnectAsync(AddressB).ConfigureAwait(false);
        await action.LoginAsync(b, "dana", "wrong").ConfigureAwait(false);
        await action.LoginAsync(b, "dana", Password).ConfigureAwait(false);
        Assert.That(b.Account?.LoginName, Is.EqualTo("dana"));

        var logins = plugIn.GetEngine().Logins("dana", 10);
        Assert.That(logins.Select(l => (l.Address, l.Success, l.Source)), Is.EqualTo(new[]
        {
            (AddressB, true, "game"),
            (AddressB, false, "game"),
            (AddressA, true, "game"),
        }));
        Assert.That(logins.Select(l => l.Address), Has.None.EqualTo("127.0.0.1"));
        Assert.That(AccountSafetyEngine.IsNewAddress(logins[2], AddressB), Is.True, "B's login is from another address than A's");
    }

    /// <summary>
    /// Policy: <see cref="AccountSafetyPlugIn"/> (as above), its hooks called directly on the bridge's
    /// <see cref="RemotePlayer"/>s with the account set: the history and the failed login record A and B apart.
    /// (Through <see cref="LoginAction"/> the successful login isn't recorded at all, see
    /// <see cref="LoginHistoryRecordsEachBrowserAddressAsync"/>.)
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AccountSafetyHooksRecordEachBrowserAddressAsync()
    {
        this._safetyFile = Path.Combine(Path.GetTempPath(), $"hnmo-bridge-safety-{Guid.NewGuid():N}.json");
        if (AccountSafetyPlugIn.Get(this._context) is null)
        {
            this._context.PlugInManager.RegisterPlugInAtPlugInPoint<IPlayerStateChangedPlugIn>(new AccountSafetyPlugIn());
        }

        var plugIn = AccountSafetyPlugIn.Get(this._context)!;
        plugIn.Configuration = new AccountSafetyConfiguration { FileName = this._safetyFile, NotifyNewAddress = true };

        var a = await this.ConnectAsync(AddressA).ConfigureAwait(false);
        var b = await this.ConnectAsync(AddressB).ConfigureAwait(false);
        a.Account = new Persistence.BasicModel.Account { LoginName = "erin" };
        b.Account = new Persistence.BasicModel.Account { LoginName = "erin" };

        await plugIn.PlayerStateChangedAsync(a, PlayerState.LoginScreen, PlayerState.Authenticated).ConfigureAwait(false);
        AccountSafetyPlugIn.RecordFailedLogin(b, "erin");
        await plugIn.PlayerStateChangedAsync(b, PlayerState.LoginScreen, PlayerState.Authenticated).ConfigureAwait(false);

        var logins = plugIn.GetEngine().Logins("erin", 10);
        Assert.That(logins.Select(l => (l.Address, l.Success)), Is.EqualTo(new[]
        {
            (AddressB, true),
            (AddressB, false),
            (AddressA, true),
        }));
        Assert.That(AccountSafetyEngine.IsNewAddress(logins[2], b.IpAddress), Is.True, "B's login is from another address than A's");
        Assert.That(AccountSafetyEngine.IsNewAddress(logins[2], a.IpAddress), Is.False);
    }

    /// <summary>
    /// Policy: <see cref="MaximumConnectionsPerIpPlugIn"/> (registered and active, MaximumConnectionsPerIp = 1). The
    /// sessions of A and B are counted apart, and not together under the bridge's 127.0.0.1: one login each from A, B and
    /// a loopback session succeeds; a second from A is refused.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MaximumConnectionsPerIpCountsEachBrowserAddressAsync()
    {
        var plugIn = new MaximumConnectionsPerIpPlugIn { Configuration = new MaximumConnectionsPerIpPlugInConfiguration { MaximumConnectionsPerIp = 1 } };
        this._context.PlugInManager.RegisterPlugInAtPlugInPoint<IPlayerStateChangingPlugIn>(plugIn);
        var action = new LoginAction(this._banService);

        var a1 = await this.ConnectAsync(AddressA).ConfigureAwait(false);
        var b = await this.ConnectAsync(AddressB).ConfigureAwait(false);
        var local = await this.ConnectAsync(null).ConfigureAwait(false);
        var a2 = await this.ConnectAsync(AddressA).ConfigureAwait(false);

        await action.LoginAsync(a1, "a1", Password).ConfigureAwait(false);
        await action.LoginAsync(b, "b1", Password).ConfigureAwait(false);
        await action.LoginAsync(local, "l1", Password).ConfigureAwait(false);
        await action.LoginAsync(a2, "a2", Password).ConfigureAwait(false);

        Assert.That(a1.Account?.LoginName, Is.EqualTo("a1"));
        Assert.That(b.Account?.LoginName, Is.EqualTo("b1"), "B isn't counted with A");
        Assert.That(local.Account?.LoginName, Is.EqualTo("l1"), "the bridge sessions aren't counted under 127.0.0.1");
        Assert.That(a2.Account, Is.Null, "the second session of A is over the limit");
        Assert.That(a2.PlayerState.CurrentState, Is.EqualTo(PlayerState.LoginScreen));
        this.VerifyAuthenticated("a2", Times.Once(), "the password was right: the plug-in refused the state change");
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var until = DateTime.UtcNow + Timeout;
        while (!condition())
        {
            if (DateTime.UtcNow > until)
            {
                Assert.Fail("Timed out.");
            }

            await Task.Delay(20).ConfigureAwait(false);
        }
    }

    private static DefaultTcpGameServerListener CreateListener(GameServerContext gameContext, int port)
    {
        var resolver = new Mock<IIpAddressResolver>();
        resolver.Setup(r => r.ResolveIPv4Async()).ReturnsAsync(IPAddress.Loopback);
        var endpoint = new Persistence.BasicModel.GameServerEndpoint
        {
            NetworkPort = port,
            Client = new Persistence.BasicModel.GameClientDefinition { Season = 6, Episode = 3, Language = ClientLanguage.English },
        };
        var serverInfo = new ServerInfo(0, "test", 0, gameContext.ServerConfiguration.MaximumPlayers);
        return new DefaultTcpGameServerListener(endpoint, serverInfo, gameContext, new Mock<IGameServerStateObserver>().Object, resolver.Object, new NullLoggerFactory());
    }

    private static (int Port, int BridgePort) GetFreePortPair()
    {
        var first = new TcpListener(IPAddress.Loopback, 0);
        var second = new TcpListener(IPAddress.Loopback, 0);
        first.Start();
        second.Start();
        var a = ((IPEndPoint)first.LocalEndpoint).Port;
        var b = ((IPEndPoint)second.LocalEndpoint).Port;
        first.Stop();
        second.Stop();
        return (Math.Min(a, b), Math.Max(a, b));
    }

    /// <summary>
    /// Connects like the web bridge (to the bridge port, with a line of the browser's address) or, without an address,
    /// like a desktop client on this computer (to the players' port).
    /// </summary>
    private async Task<RemotePlayer> ConnectAsync(string? browserAddress)
    {
        this._nextPlayer = new TaskCompletionSource<RemotePlayer>(TaskCreationOptions.RunContinuationsAsynchronously);
        var client = new TcpClient(AddressFamily.InterNetwork);
        this._clients.Add(client);
        await client.ConnectAsync(IPAddress.Loopback, browserAddress is null ? this._port : this._bridgePort).WaitAsync(Timeout).ConfigureAwait(false);
        if (browserAddress is not null)
        {
            var line = $"PROXY TCP4 {browserAddress} 127.0.0.1 51234 {this._port}\r\n";
            await client.GetStream().WriteAsync(Encoding.ASCII.GetBytes(line)).ConfigureAwait(false);
        }

        var player = await this._nextPlayer.Task.WaitAsync(Timeout).ConfigureAwait(false);
        Assert.That(player.IpAddress, Is.EqualTo(browserAddress ?? "127.0.0.1"));
        Assert.That(((IPEndPoint)player.Connection!.EndPoint!).Address.ToString(), Is.EqualTo(browserAddress ?? "127.0.0.1"));
        return player;
    }

    private void VerifyAuthenticated(string loginName, Times times, string because)
        => this._playerContext.Verify(c => c.AuthenticateAsync(loginName, It.IsAny<string>(), It.IsAny<CancellationToken>()), times, because);
}
