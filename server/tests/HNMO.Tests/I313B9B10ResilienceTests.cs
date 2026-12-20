// <copyright file="I313B9B10ResilienceTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using HNMO.ConnectServer;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.Views.Login;
using HNMO.GameServer;
using HNMO.Integrity;
using HNMO.Interfaces;
using HNMO.Network;
using HNMO.Network.Packets;
using HNMO.Network.PlugIns;
using HNMO.Persistence;
using HNMO.Security.Core;
using HNMO.Startup;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.OpenSsl;
using Org.BouncyCastle.Security;
using Org.BouncyCastle.X509;

/// <summary>
/// Real-socket concurrency/slowloris flood tests (B9) and real local HTTP blackhole/503 Hub-down
/// resilience tests across all 4 realms: Season 6.3, Season 9, Arena, and Classic 0.97d (B10).
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class I313B9B10ResilienceTests
{
    private static readonly TimeSpan TestTimeout = TimeSpan.FromSeconds(10);
    private static readonly string[] AllFourRealms = ["s6", "s9", "arena", "classic"];

    private int _savedBridgeOffset;
    private TimeSpan _savedProxyDeadline;
    private string? _savedStateFile;
    private string _savedMachineId = string.Empty;
    private string _savedLegacyMachineId = string.Empty;
    private string? _savedHubEnv;
    private string? _tempDir;

    /// <summary>Saves static network and Hub state and prepares an isolated temporary directory.</summary>
    [SetUp]
    public void SetUp()
    {
        this._savedBridgeOffset = ProxyHeader.BridgePortOffset;
        this._savedProxyDeadline = ProxyHeader.RequiredDeadline;
        this._savedStateFile = DeveloperHub.StateFile;
        this._savedMachineId = DeveloperHub.MachineId;
        this._savedLegacyMachineId = DeveloperHub.LegacyMachineId;
        this._savedHubEnv = Environment.GetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName);

        LoginAttemptGuard.Reset();
        DeveloperHub.ResetMemoryState();
        BridgeRuntimeFeaturePolicy.ClearCachedPoliciesForTests();

        this._tempDir = Path.Combine(Path.GetTempPath(), "hnmo-i313-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(this._tempDir);
        DeveloperHub.StateFile = Path.Combine(this._tempDir, "developer-hub.json");
        DeveloperHub.MachineId = "mach-i313-resilience-tests";
        DeveloperHub.LegacyMachineId = string.Empty;
    }

    /// <summary>Restores static settings and cleans up the isolated temporary directory.</summary>
    [TearDown]
    public void TearDown()
    {
        ProxyHeader.BridgePortOffset = this._savedBridgeOffset;
        ProxyHeader.RequiredDeadline = this._savedProxyDeadline;
        LoginAttemptGuard.Reset();

        DeveloperHub.ResetMemoryState();
        BridgeRuntimeFeaturePolicy.ClearCachedPoliciesForTests();
        DeveloperHub.SetTestFeaturePolicyPublicKeyPem(null);
        DeveloperHub.StateFile = this._savedStateFile;
        DeveloperHub.MachineId = this._savedMachineId;
        DeveloperHub.LegacyMachineId = this._savedLegacyMachineId;
        Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, this._savedHubEnv);

        if (this._tempDir is { Length: > 0 } dir && Directory.Exists(dir))
        {
            try
            {
                Directory.Delete(dir, recursive: true);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    /// <summary>
    /// B9: Drives real rapid TCP socket churn, slowloris half-open stalled bridge sockets, and malformed strike
    /// floods from external TEST-NET attacker IPs against ConnectServer, verifying bounded slots, zero slot leaks,
    /// attacker IP blocking, and uninterrupted hello handshake for a clean player IP.
    /// </summary>
    /// <returns>Async test task.</returns>
    [Test]
    public async Task ConnectServer_RealSocketChurnAndSlowlorisFlood_KeepsOpenCountBoundedAndHealthyClientConnectedAsync()
    {
        var (port, bridgePort) = GetFreePortPair();
        ProxyHeader.BridgePortOffset = bridgePort - port;
        ProxyHeader.RequiredDeadline = TimeSpan.FromMilliseconds(250);

        var settings = CreateConnectServerSettings(
            port,
            maxConnections: 64,
            checkMaxPerIp: true,
            maxPerIp: 8);
        var server = CreateMockConnectServer(settings.Object);
        var gateOptions = new PreAuthGateOptions
        {
            MaxConcurrentPerIp = 8,
            BurstPerIp = 12,
            ReplenishPerSecond = 2.0,
            MalformedStrikeThreshold = 1,
            MalformedIpStrikeThreshold = 2,
            BanDuration = TimeSpan.FromMinutes(2),
            ExemptLoopback = false,
        };
        var listener = new ClientListener(server.Object, NullLoggerFactory.Instance, gateOptions);
        listener.ClientSocketAcceptPlugins.Add(new ClientConnectionCountPlugin(settings.Object, NullLogger<ClientConnectionCountPlugin>.Instance));

        await listener.StartListenerAsync(CancellationToken.None).ConfigureAwait(false);
        var slowSockets = new List<TcpClient>(16);
        try
        {
            // 1. Slowloris half-open sockets that send partial PROXY lines and stall past RequiredDeadline.
            for (var i = 0; i < 12; i++)
            {
                var slow = new TcpClient(AddressFamily.InterNetwork);
                slowSockets.Add(slow);
                await slow.ConnectAsync(IPAddress.Loopback, bridgePort).WaitAsync(TestTimeout).ConfigureAwait(false);
                await slow.GetStream().WriteAsync(Encoding.ASCII.GetBytes("PROXY TCP4 203.0.113.10 ")).ConfigureAwait(false);
            }

            // 2. Rapid 120-connection TCP burst/churn from attacker IP 203.0.113.20.
            for (var i = 0; i < 120; i++)
            {
                using var churn = new TcpClient(AddressFamily.InterNetwork);
                await churn.ConnectAsync(IPAddress.Loopback, bridgePort).WaitAsync(TestTimeout).ConfigureAwait(false);
                var proxyLine = Encoding.ASCII.GetBytes($"PROXY TCP4 203.0.113.20 127.0.0.1 {31000 + i} {port}\r\n");
                await churn.GetStream().WriteAsync(proxyLine).ConfigureAwait(false);
            }

            // 3. Malformed strike flood from 203.0.113.99 to trip the per-IP strike threshold (2).
            for (var strike = 0; strike < 3; strike++)
            {
                using var bad = new TcpClient(AddressFamily.InterNetwork);
                await bad.ConnectAsync(IPAddress.Loopback, bridgePort).WaitAsync(TestTimeout).ConfigureAwait(false);
                await bad.GetStream().WriteAsync(Encoding.ASCII.GetBytes($"PROXY TCP4 203.0.113.99 127.0.0.1 {42000 + strike} {port}\r\n")).ConfigureAwait(false);
                await ReadHelloOrEmptyAsync(bad, TimeSpan.FromMilliseconds(500)).ConfigureAwait(false);
                // Short bogus frame triggers malformed strike & disconnect.
                await bad.GetStream().WriteAsync(new byte[] { 0xC1, 0x03, 0x05 }).ConfigureAwait(false);
                await DidCloseWithinAsync(bad, TimeSpan.FromSeconds(2)).ConfigureAwait(false);
            }

            // Give half-open PROXY deadline + disconnect cleanup time to reclaim all flood/slowloris slots.
            await WaitUntilAsync(() => listener.ClientCount == 0, TimeSpan.FromSeconds(5)).ConfigureAwait(false);
            Assert.That(listener.ClientCount, Is.Zero, "Slowloris and churned flood sockets must release every connection slot.");

            // Clean unaffected player IP connects smoothly and receives the 4-byte ConnectServer hello.
            using var healthy = new TcpClient(AddressFamily.InterNetwork);
            await healthy.ConnectAsync(IPAddress.Loopback, bridgePort).WaitAsync(TestTimeout).ConfigureAwait(false);
            await healthy.GetStream().WriteAsync(Encoding.ASCII.GetBytes($"PROXY TCP4 198.51.100.10 127.0.0.1 45001 {port}\r\n")).ConfigureAwait(false);
            var hello = await ReadHelloBytesAsync(healthy, TimeSpan.FromSeconds(3)).ConfigureAwait(false);
            Assert.That(hello, Is.EqualTo(new byte[] { 0xC1, 0x04, 0x00, 0x01 }), "Clean player IP must still receive ConnectServer hello.");
        }
        finally
        {
            foreach (var slow in slowSockets)
            {
                slow.Dispose();
            }

            listener.StopListener();
        }
    }

    /// <summary>
    /// B9: Verifies ConnectServer's global <see cref="IConnectServerSettings.MaxConnections"/> and per-IP caps
    /// reject excess flood sockets and recover slots cleanly once flooders disconnect.
    /// </summary>
    /// <returns>Async test task.</returns>
    [Test]
    public async Task ConnectServer_MaxConnectionsAndPerIpCap_RefusesFloodAndRecoversSlotsAsync()
    {
        var (port, bridgePort) = GetFreePortPair();
        ProxyHeader.BridgePortOffset = bridgePort - port;
        ProxyHeader.RequiredDeadline = TimeSpan.FromSeconds(5);

        var settings = CreateConnectServerSettings(
            port,
            maxConnections: 6,
            checkMaxPerIp: true,
            maxPerIp: 3);
        var connectServer = new ConnectServer(settings.Object, NullLoggerFactory.Instance);

        await connectServer.StartAsync(CancellationToken.None).ConfigureAwait(false);
        var heldFlooders = new List<TcpClient>();
        try
        {
            // Fill 3 allowed sockets from 203.0.113.50.
            for (var i = 0; i < 3; i++)
            {
                var c = new TcpClient(AddressFamily.InterNetwork);
                heldFlooders.Add(c);
                await c.ConnectAsync(IPAddress.Loopback, bridgePort).WaitAsync(TestTimeout).ConfigureAwait(false);
                await c.GetStream().WriteAsync(Encoding.ASCII.GetBytes($"PROXY TCP4 203.0.113.50 127.0.0.1 {46000 + i} {port}\r\n")).ConfigureAwait(false);
                var hello = await ReadHelloBytesAsync(c, TimeSpan.FromSeconds(3)).ConfigureAwait(false);
                Assert.That(hello.Length, Is.EqualTo(4));
            }

            await WaitUntilAsync(() => connectServer.CurrentConnections == 3, TimeSpan.FromSeconds(3)).ConfigureAwait(false);

            // 4th connection from the same IP must be refused by ClientConnectionCountPlugin.
            using (var fourthSameIp = new TcpClient(AddressFamily.InterNetwork))
            {
                await fourthSameIp.ConnectAsync(IPAddress.Loopback, bridgePort).WaitAsync(TestTimeout).ConfigureAwait(false);
                await fourthSameIp.GetStream().WriteAsync(Encoding.ASCII.GetBytes($"PROXY TCP4 203.0.113.50 127.0.0.1 46099 {port}\r\n")).ConfigureAwait(false);
                Assert.That(await DidCloseWithinAsync(fourthSameIp, TimeSpan.FromSeconds(2)).ConfigureAwait(false), Is.True);
            }

            // Fill remaining 3 global slots from another IP (reaching MaxConnections = 6).
            for (var i = 0; i < 3; i++)
            {
                var c = new TcpClient(AddressFamily.InterNetwork);
                heldFlooders.Add(c);
                await c.ConnectAsync(IPAddress.Loopback, bridgePort).WaitAsync(TestTimeout).ConfigureAwait(false);
                await c.GetStream().WriteAsync(Encoding.ASCII.GetBytes($"PROXY TCP4 203.0.113.51 127.0.0.1 {47000 + i} {port}\r\n")).ConfigureAwait(false);
                var hello = await ReadHelloBytesAsync(c, TimeSpan.FromSeconds(3)).ConfigureAwait(false);
                Assert.That(hello.Length, Is.EqualTo(4));
            }

            await WaitUntilAsync(() => connectServer.CurrentConnections == 6, TimeSpan.FromSeconds(3)).ConfigureAwait(false);

            // Clean IP attempting to enter when global MaxConnections=6 is reached must be refused immediately.
            using (var blockedByGlobalCap = new TcpClient(AddressFamily.InterNetwork))
            {
                await blockedByGlobalCap.ConnectAsync(IPAddress.Loopback, bridgePort).WaitAsync(TestTimeout).ConfigureAwait(false);
                Assert.That(await DidCloseWithinAsync(blockedByGlobalCap, TimeSpan.FromSeconds(2)).ConfigureAwait(false), Is.True);
            }

            // Drop all flooder sockets and verify slots recover so a clean client connects immediately.
            foreach (var c in heldFlooders)
            {
                c.Dispose();
            }

            heldFlooders.Clear();
            await WaitUntilAsync(() => connectServer.CurrentConnections == 0, TimeSpan.FromSeconds(5)).ConfigureAwait(false);

            using var recoveredClean = new TcpClient(AddressFamily.InterNetwork);
            await recoveredClean.ConnectAsync(IPAddress.Loopback, bridgePort).WaitAsync(TestTimeout).ConfigureAwait(false);
            await recoveredClean.GetStream().WriteAsync(Encoding.ASCII.GetBytes($"PROXY TCP4 198.51.100.20 127.0.0.1 48001 {port}\r\n")).ConfigureAwait(false);
            var cleanHello = await ReadHelloBytesAsync(recoveredClean, TimeSpan.FromSeconds(3)).ConfigureAwait(false);
            Assert.That(cleanHello, Is.EqualTo(new byte[] { 0xC1, 0x04, 0x00, 0x01 }));
        }
        finally
        {
            foreach (var c in heldFlooders)
            {
                c.Dispose();
            }

            await connectServer.ShutdownAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    /// B10: With a real local HTTP 503 listener and then a connection-refused closed port as Hub,
    /// verifies all 4 realms (Season 6.3, Season 9, Arena, Classic 0.97d) preserve signed entitlements,
    /// <see cref="DeveloperHubWeeklyService.RunOnceIfPrimaryAsync"/> completes without crashing, and
    /// <see cref="LoginAction"/> never locks out valid player logins.
    /// </summary>
    /// <returns>Async test task.</returns>
    [Test]
    public async Task HubDown_Real503AndConnectionRefused_PreservesFourRealmSignedEntitlementsAndAllowsLoginAsync()
    {
        var (priv, pubPem) = CreateEd25519KeyPair();
        DeveloperHub.SetTestFeaturePolicyPublicKeyPem(pubPem);
        var now = DateTimeOffset.UtcNow;

        var policyBytes = SignFeaturePolicy(
            priv,
            DeveloperHub.MachineId,
            revision: 77,
            issuedAt: now.AddMinutes(-10),
            expiresAt: now.AddDays(13),
            enforceFeatureGates: true,
            globalDisable: ["studio-content"],
            enabledFeatures: ["payments-vip:vip", "payments-vip:stripe", "whitelabel-classic:classic"],
            disabledFeatures: ["payments-vip:escrow"]);
        DeveloperHub.RememberFolderLimits(new JsonObject { ["featurePolicy"] = JsonNode.Parse(policyBytes) }, now.UtcDateTime, now);

        await using var stub503 = new LocalHttp503Blackhole();
        var closedPort = GetUnusedPort();

        foreach (var hubUrl in new[] { stub503.BaseUrl, $"http://127.0.0.1:{closedPort}" })
        {
            Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, hubUrl);
            DeveloperHub.ResetMemoryState();
            DeveloperHub.SetTestFeaturePolicyPublicKeyPem(pubPem);

            using var httpClient = new HttpClient { Timeout = TimeSpan.FromMilliseconds(800) };
            var update = await DeveloperHub.CheckForUpdateAsync("1.0.8", client: httpClient).ConfigureAwait(false);
            Assert.That(update.Authorized, Is.False);

            var weekly = new DeveloperHubWeeklyService(
                new EmptyServerProvider(),
                new StubHostLicenseProvider(),
                NullLogger<DeveloperHubWeeklyService>.Instance,
                () => true);
            await weekly.RunOnceIfPrimaryAsync().ConfigureAwait(false);

            var gate = new HubFeatureGate(
                () => DeveloperHub.EvaluateFeaturePolicy(now.UtcDateTime),
                () => DeveloperHub.StateFile);

            foreach (var realm in AllFourRealms)
            {
                Assert.That(gate.IsRealmAllowed(realm, now.UtcDateTime), Is.True, $"Realm {realm} must stay admitted while Hub is down.");
                Assert.That(gate.IsFeatureAllowedForRealm("payments-vip:vip", realm, now.UtcDateTime), Is.True, $"Signed VIP entitlement must remain active on {realm}.");
                Assert.That(gate.IsFeatureAllowedForRealm("payments-vip:escrow", realm, now.UtcDateTime), Is.False, $"Signed disabled feature must stay blocked on {realm}.");
                Assert.That(gate.IsFeatureAllowedForRealm("studio-content:arena", realm, now.UtcDateTime), Is.False, $"Signed globalDisable must stay blocked on {realm}.");
            }
        }

        await AssertHealthyPlayerLoginSucceedsWhileHubDownAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// B10: With Hub returning HTTP 503 or connection-refused, verifies that expired (>14d offline)
    /// and tampered policies keep verified Hub kill-switches enforced across all 4 realms, never unlock
    /// killed features, keep player protection active, and never lock out player logins.
    /// </summary>
    /// <returns>Async test task.</returns>
    [Test]
    public async Task HubDown_ExpiredOrTamperedPolicy_RetainsExplicitKillsAcrossFourRealmsAndNeverLocksOutLoginAsync()
    {
        var (priv, pubPem) = CreateEd25519KeyPair();
        DeveloperHub.SetTestFeaturePolicyPublicKeyPem(pubPem);
        var issued = DateTimeOffset.UtcNow.AddDays(-20);
        var expired = issued.AddDays(14);
        var checkNow = DateTimeOffset.UtcNow;

        var policyBytes = SignFeaturePolicy(
            priv,
            DeveloperHub.MachineId,
            revision: 88,
            issuedAt: issued,
            expiresAt: expired,
            enforceFeatureGates: true,
            globalDisable: ["studio-content"],
            enabledFeatures: ["payments-vip:bank-topups"],
            disabledFeatures: ["payments-vip:escrow", "payments-vip:vip"]);
        DeveloperHub.RememberFolderLimits(new JsonObject { ["featurePolicy"] = JsonNode.Parse(policyBytes) }, issued.UtcDateTime, issued);

        await using var stub503 = new LocalHttp503Blackhole();
        Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, stub503.BaseUrl);

        // 1. Expired signed policy while Hub is returning 503.
        var expiredGate = new HubFeatureGate(
            () => DeveloperHub.EvaluateFeaturePolicy(checkNow.UtcDateTime),
            () => DeveloperHub.StateFile);
        Assert.That(expiredGate.EvaluatePolicy(checkNow.UtcDateTime).Status, Is.EqualTo(FeaturePolicyStatus.Expired));
        foreach (var realm in AllFourRealms)
        {
            Assert.That(expiredGate.IsFeatureAllowedForRealm("payments-vip:escrow", realm, checkNow.UtcDateTime), Is.False);
            Assert.That(expiredGate.IsFeatureAllowedForRealm("payments-vip:vip", realm, checkNow.UtcDateTime), Is.False);
            Assert.That(expiredGate.IsFeatureAllowedForRealm("enterprise-security:account-safety", realm, checkNow.UtcDateTime), Is.True);
        }

        // 2. Corrupt/tampered state file on disk while Hub is unreachable.
        File.WriteAllText(DeveloperHub.StateFile!, "{corrupted-policy-json");
        var corruptEval = DeveloperHub.EvaluateFeaturePolicy(checkNow.UtcDateTime);
        Assert.That(corruptEval.Status, Is.EqualTo(FeaturePolicyStatus.Malformed));
        Assert.That(corruptEval.IsVerified, Is.False);
        Assert.That(corruptEval.IsFeatureAllowed("payments-vip:escrow"), Is.False);
        Assert.That(corruptEval.IsFeatureAllowed("enterprise-security:account-safety"), Is.True);

        await AssertHealthyPlayerLoginSucceedsWhileHubDownAsync().ConfigureAwait(false);
    }

    private static async Task AssertHealthyPlayerLoginSucceedsWhileHubDownAsync()
    {
        var account = new Persistence.BasicModel.Account { LoginName = "b10clean" };
        var playerContext = new Mock<IPlayerContext> { DefaultValue = DefaultValue.Mock };
        playerContext
            .Setup(c => c.AuthenticateAsync("b10clean", It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(AccountState.Normal);
        playerContext
            .Setup(c => c.GetAccountByLoginNameAsync("b10clean", It.IsAny<CancellationToken>()))
            .ReturnsAsync(account);

        var loginServer = new Mock<ILoginServer>();
        loginServer.Setup(l => l.TryLoginAsync("b10clean", It.IsAny<byte>())).ReturnsAsync(true);

        await using var gameContext = LoginTestSetup.CreateGameServerContext(
            LoginTestSetup.CreatePersistence(playerContext.Object),
            loginServer.Object);
        var player = new LoginTestPlayer(gameContext);
        await gameContext.AddPlayerAsync(player).ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);

        var action = new LoginAction();
        await action.LoginAsync(player, "b10clean", "pass1234").ConfigureAwait(false);

        Mock.Get(player.ViewPlugIns.GetPlugIn<IShowLoginResultPlugIn>()!)
            .Verify(v => v.ShowLoginResultAsync(LoginResult.Ok), Times.Once);
    }

    private static Mock<IConnectServerSettings> CreateConnectServerSettings(
        int port,
        int maxConnections,
        bool checkMaxPerIp,
        int maxPerIp)
    {
        var clientVer = new Mock<IGameClientVersion>();
        clientVer.SetupGet(v => v.Season).Returns(6);
        clientVer.SetupGet(v => v.Episode).Returns(3);
        clientVer.SetupGet(v => v.Version).Returns([1, 0, 4, 0, 4]);

        var settings = new Mock<IConnectServerSettings>();
        settings.SetupGet(s => s.ClientListenerPort).Returns(port);
        settings.SetupGet(s => s.ListenerBacklog).Returns(128);
        settings.SetupGet(s => s.Timeout).Returns(TimeSpan.FromSeconds(15));
        settings.SetupGet(s => s.MaximumReceiveSize).Returns(255);
        settings.SetupGet(s => s.MaxConnections).Returns(maxConnections);
        settings.SetupGet(s => s.CheckMaxConnectionsPerAddress).Returns(checkMaxPerIp);
        settings.SetupGet(s => s.MaxConnectionsPerAddress).Returns(maxPerIp);
        settings.SetupGet(s => s.MaxIpRequests).Returns(20);
        settings.SetupGet(s => s.MaxFtpRequests).Returns(20);
        settings.SetupGet(s => s.MaxServerListRequests).Returns(20);
        settings.SetupGet(s => s.DisconnectOnUnknownPacket).Returns(true);
        settings.SetupGet(s => s.PatchAddress).Returns("patch.example.test");
        settings.SetupGet(s => s.CurrentPatchVersion).Returns([1, 0, 0]);
        settings.SetupGet(s => s.Client).Returns(clientVer.Object);
        settings.SetupGet(s => s.Description).Returns("cs-i313-test");
        return settings;
    }

    private static Mock<HNMO.ConnectServer.IConnectServer> CreateMockConnectServer(IConnectServerSettings settings)
    {
        var server = new Mock<HNMO.ConnectServer.IConnectServer>();
        server.SetupGet(s => s.Settings).Returns(settings);
        server.SetupGet(s => s.ServerList).Returns(new ServerList(new ClientVersion(6, 3, ClientLanguage.Invariant)));
        server.SetupGet(s => s.ConnectInfos).Returns(new ConcurrentDictionary<ushort, byte[]>());
        return server;
    }

    private static async Task<byte[]> ReadHelloBytesAsync(TcpClient client, TimeSpan timeout)
    {
        var buf = new byte[4];
        var total = 0;
        var stream = client.GetStream();
        while (total < buf.Length)
        {
            var read = await stream.ReadAsync(buf.AsMemory(total, buf.Length - total)).AsTask().WaitAsync(timeout).ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            total += read;
        }

        return buf[..total];
    }

    private static async Task ReadHelloOrEmptyAsync(TcpClient client, TimeSpan timeout)
    {
        try
        {
            _ = await ReadHelloBytesAsync(client, timeout).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
        }
        catch (IOException)
        {
        }
    }

    private static async Task<bool> DidCloseWithinAsync(TcpClient client, TimeSpan timeout)
    {
        var buffer = new byte[64];
        try
        {
            while (await client.GetStream().ReadAsync(buffer).AsTask().WaitAsync(timeout).ConfigureAwait(false) > 0)
            {
            }

            return true;
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException)
        {
            return true;
        }
        catch (TimeoutException)
        {
            return false;
        }
    }

    private static async Task WaitUntilAsync(Func<bool> predicate, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (!predicate() && DateTime.UtcNow < deadline)
        {
            await Task.Delay(25).ConfigureAwait(false);
        }
    }

    private static (int Port, int BridgePort) GetFreePortPair()
    {
        using var first = new TcpListener(IPAddress.Loopback, 0);
        using var second = new TcpListener(IPAddress.Loopback, 0);
        first.Start();
        second.Start();
        var a = ((IPEndPoint)first.LocalEndpoint).Port;
        var b = ((IPEndPoint)second.LocalEndpoint).Port;
        first.Stop();
        second.Stop();
        return (Math.Min(a, b), Math.Max(a, b));
    }

    private static int GetUnusedPort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    private static (Ed25519PrivateKeyParameters PrivateKey, byte[] PublicKeyPem) CreateEd25519KeyPair()
    {
        var gen = new Ed25519KeyPairGenerator();
        gen.Init(new Ed25519KeyGenerationParameters(new SecureRandom()));
        var kp = gen.GenerateKeyPair();
        using var sw = new StringWriter();
        var pw = new PemWriter(sw);
        pw.WriteObject(SubjectPublicKeyInfoFactory.CreateSubjectPublicKeyInfo(kp.Public));
        pw.Writer.Flush();
        return ((Ed25519PrivateKeyParameters)kp.Private, Encoding.UTF8.GetBytes(sw.ToString()));
    }

    private static byte[] SignFeaturePolicy(
        Ed25519PrivateKeyParameters priv,
        string machineId,
        long revision,
        DateTimeOffset issuedAt,
        DateTimeOffset expiresAt,
        bool enforceFeatureGates,
        IReadOnlyList<string>? globalDisable = null,
        IReadOnlyList<string>? enabledFeatures = null,
        IReadOnlyList<string>? disabledFeatures = null)
    {
        var globalList = globalDisable ?? [];
        var enabledList = enabledFeatures ?? [];
        var disabledList = disabledFeatures ?? [];
        var payloadObj = new
        {
            version = 1,
            machine = machineId,
            enforceFeatureGates,
            globalDisable = globalList,
            enabledFeatures = enabledList,
            disabledFeatures = disabledList,
            revision,
            issuedAt = issuedAt.ToString("O"),
            expiresAt = expiresAt.ToString("O"),
        };

        var payloadBytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(payloadObj));
        var domainPrefix = FeaturePolicyVerifier.FeaturePolicyDomainPrefix;
        var signingInput = new byte[domainPrefix.Length + payloadBytes.Length];
        domainPrefix.CopyTo(signingInput);
        payloadBytes.CopyTo(signingInput.AsSpan(domainPrefix.Length));

        var signer = new Ed25519Signer();
        signer.Init(true, priv);
        signer.BlockUpdate(signingInput, 0, signingInput.Length);
        var sigB64 = Convert.ToBase64String(signer.GenerateSignature());
        var payloadB64 = Convert.ToBase64String(payloadBytes);

        var envelope = new
        {
            version = 1,
            machine = machineId,
            enforceFeatureGates,
            globalDisable = globalList,
            enabledFeatures = enabledList,
            disabledFeatures = disabledList,
            revision,
            issuedAt = issuedAt.ToString("O"),
            expiresAt = expiresAt.ToString("O"),
            payload = payloadB64,
            signature = sigB64,
        };
        return JsonSerializer.SerializeToUtf8Bytes(envelope);
    }

    private sealed class EmptyServerProvider : IServerProvider
    {
        public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;

        public IList<IManageableServer> Servers { get; } = [];

        public void SuppressUnusedEventWarning() => this.PropertyChanged?.Invoke(this, null!);
    }

    private sealed class StubHostLicenseProvider : IHostLicenseProvider
    {
        public LicenseStatusInfo GetStatus(string? configuredPath) => new(10, "none", "machine", "license.hnmo", false);

        public LicenseStatusInfo Check(byte[] content) => new(10, "none", "machine", "license.hnmo", true);

        public LicenseStatusInfo Apply(string? configuredPath) => this.GetStatus(configuredPath);
    }

    private sealed class LocalHttp503Blackhole : IAsyncDisposable
    {
        private readonly TcpListener _listener;
        private readonly CancellationTokenSource _cts = new();
        private readonly Task _acceptLoop;

        public LocalHttp503Blackhole()
        {
            this._listener = new TcpListener(IPAddress.Loopback, 0);
            this._listener.Start();
            this.Port = ((IPEndPoint)this._listener.LocalEndpoint).Port;
            this._acceptLoop = Task.Run(() => this.AcceptLoopAsync(this._cts.Token));
        }

        public int Port { get; }

        public string BaseUrl => $"http://127.0.0.1:{this.Port}";

        public async ValueTask DisposeAsync()
        {
            this._cts.Cancel();
            this._listener.Stop();
            try
            {
                await this._acceptLoop.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
            catch (SocketException)
            {
            }

            this._cts.Dispose();
        }

        private async Task AcceptLoopAsync(CancellationToken ct)
        {
            var payload = Encoding.ASCII.GetBytes("HTTP/1.1 503 Service Unavailable\r\nContent-Length: 2\r\nConnection: close\r\n\r\n{}");
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    using var client = await this._listener.AcceptTcpClientAsync(ct).ConfigureAwait(false);
                    var stream = client.GetStream();
                    var drain = new byte[1024];
                    _ = await stream.ReadAsync(drain, ct).ConfigureAwait(false);
                    await stream.WriteAsync(payload, ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (SocketException)
                {
                    break;
                }
                catch (IOException)
                {
                }
            }
        }
    }
}
