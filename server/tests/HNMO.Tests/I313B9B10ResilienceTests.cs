// <copyright file="I313B9B10ResilienceTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Collections.Concurrent;
using System.Diagnostics;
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
using HNMO.Integrity;
using HNMO.Interfaces;
using HNMO.Network;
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
        LicensedPlayerLimit.ResetVerification();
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
        LicensedPlayerLimit.ResetVerification();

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
    /// B9: Drives real rapid TCP socket churn (exceeding per-IP burst bucket), slowloris half-open stalled
    /// bridge sockets, and malformed strike floods from external TEST-NET attacker IPs against ConnectServer,
    /// verifying slowloris disconnects, zero slot leaks in both <see cref="ClientListener"/> and
    /// <see cref="ClientConnectionCountPlugin"/>, attacker rate-limit and strike blocking, and uninterrupted
    /// hello handshake for a clean player IP.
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
            ReplenishPerSecond = 0.2,
            MalformedStrikeThreshold = 1,
            MalformedIpStrikeThreshold = 2,
            BanDuration = TimeSpan.FromMinutes(2),
            ExemptLoopback = false,
        };
        var countPlugin = new ClientConnectionCountPlugin(settings.Object, NullLogger<ClientConnectionCountPlugin>.Instance);
        var listener = new ClientListener(server.Object, NullLoggerFactory.Instance, gateOptions);
        listener.ClientSocketAcceptPlugins.Add(countPlugin);

        await listener.StartListenerAsync(CancellationToken.None).ConfigureAwait(false);
        var slowSockets = new List<TcpClient>(12);
        try
        {
            // 1. Slowloris half-open sockets that send partial PROXY lines and stall past RequiredDeadline.
            for (var i = 0; i < 12; i++)
            {
                var slow = new TcpClient(AddressFamily.InterNetwork);
                slowSockets.Add(slow);
                await slow.ConnectAsync(IPAddress.Loopback, bridgePort).WaitAsync(TestTimeout).ConfigureAwait(false);
                await TryWriteAsync(slow, Encoding.ASCII.GetBytes("PROXY TCP4 203.0.113.10 ")).ConfigureAwait(false);
            }

            // 2. Rapid 120-connection TCP burst/churn from attacker IP 203.0.113.20 (exhausts BurstPerIp=12).
            for (var i = 0; i < 120; i++)
            {
                using var churn = new TcpClient(AddressFamily.InterNetwork);
                await churn.ConnectAsync(IPAddress.Loopback, bridgePort).WaitAsync(TestTimeout).ConfigureAwait(false);
                var proxyLine = Encoding.ASCII.GetBytes($"PROXY TCP4 203.0.113.20 127.0.0.1 {31000 + i} {port}\r\n");
                await TryWriteAsync(churn, proxyLine).ConfigureAwait(false);
            }

            // Verify rate-limited churn IP cannot immediately open another session while its token bucket is empty.
            using (var rateLimitedProbe = new TcpClient(AddressFamily.InterNetwork))
            {
                await rateLimitedProbe.ConnectAsync(IPAddress.Loopback, bridgePort).WaitAsync(TestTimeout).ConfigureAwait(false);
                await TryWriteAsync(rateLimitedProbe, Encoding.ASCII.GetBytes($"PROXY TCP4 203.0.113.20 127.0.0.1 39999 {port}\r\n")).ConfigureAwait(false);
                var limitedHello = await ReadHelloOrEmptyAsync(rateLimitedProbe, TimeSpan.FromSeconds(1)).ConfigureAwait(false);
                Assert.That(limitedHello, Is.Empty, "Rate-limited churn IP must not receive ConnectServer hello.");
                Assert.That(await DidCloseWithinAsync(rateLimitedProbe, TimeSpan.FromSeconds(2)).ConfigureAwait(false), Is.True, "Rate-limited churn socket must be closed.");
            }

            // 3. Malformed strike flood from 203.0.113.99 to trip the per-IP strike threshold (2).
            for (var strike = 0; strike < 3; strike++)
            {
                using var bad = new TcpClient(AddressFamily.InterNetwork);
                await bad.ConnectAsync(IPAddress.Loopback, bridgePort).WaitAsync(TestTimeout).ConfigureAwait(false);
                await TryWriteAsync(bad, Encoding.ASCII.GetBytes($"PROXY TCP4 203.0.113.99 127.0.0.1 {42000 + strike} {port}\r\n")).ConfigureAwait(false);
                await ReadHelloOrEmptyAsync(bad, TimeSpan.FromSeconds(2)).ConfigureAwait(false);
                // Short bogus frame triggers malformed strike & disconnect; tolerate EPIPE/ECONNRESET if already banned.
                await TryWriteAsync(bad, new byte[] { 0xC1, 0x03, 0x05 }).ConfigureAwait(false);
                Assert.That(await DidCloseWithinAsync(bad, TimeSpan.FromSeconds(5)).ConfigureAwait(false), Is.True, $"Malformed strike {strike + 1} socket must close.");
            }

            // Verify 203.0.113.99 is actually banned on a subsequent connection (BurstPerIp=12 still has plenty of tokens).
            using (var bannedProbe = new TcpClient(AddressFamily.InterNetwork))
            {
                await bannedProbe.ConnectAsync(IPAddress.Loopback, bridgePort).WaitAsync(TestTimeout).ConfigureAwait(false);
                await TryWriteAsync(bannedProbe, Encoding.ASCII.GetBytes($"PROXY TCP4 203.0.113.99 127.0.0.1 42999 {port}\r\n")).ConfigureAwait(false);
                var bannedHello = await ReadHelloOrEmptyAsync(bannedProbe, TimeSpan.FromSeconds(1)).ConfigureAwait(false);
                Assert.That(bannedHello, Is.Empty, "Banned attacker IP must not receive ConnectServer hello.");
                Assert.That(await DidCloseWithinAsync(bannedProbe, TimeSpan.FromSeconds(2)).ConfigureAwait(false), Is.True, "Banned attacker IP socket must be closed.");
            }

            // Assert every slowloris half-open socket was actively closed by the bridge deadline (they never enter Clients).
            for (var i = 0; i < slowSockets.Count; i++)
            {
                Assert.That(await DidCloseWithinAsync(slowSockets[i], TimeSpan.FromSeconds(3)).ConfigureAwait(false), Is.True, $"Slowloris socket #{i} must be closed after RequiredDeadline.");
            }

            // Give disconnect cleanup time to reclaim all flood/slowloris slots.
            Assert.That(await WaitUntilAsync(() => listener.ClientCount == 0, TimeSpan.FromSeconds(5)).ConfigureAwait(false), Is.True, "Timed out waiting for ConnectServer client count to return to 0.");
            Assert.That(listener.ClientCount, Is.Zero, "Slowloris and churned flood sockets must release every connection slot.");
            Assert.That(countPlugin.GetConnectionCount(IPAddress.Parse("203.0.113.10")), Is.Zero, "Slowloris IP counter must return to 0.");
            Assert.That(countPlugin.GetConnectionCount(IPAddress.Parse("203.0.113.20")), Is.Zero, "Churn flood IP counter must return to 0.");
            Assert.That(countPlugin.GetConnectionCount(IPAddress.Parse("203.0.113.99")), Is.Zero, "Banned attacker IP counter must return to 0.");

            // Clean unaffected player IP connects smoothly and receives the 4-byte ConnectServer hello.
            using (var healthy = new TcpClient(AddressFamily.InterNetwork))
            {
                await healthy.ConnectAsync(IPAddress.Loopback, bridgePort).WaitAsync(TestTimeout).ConfigureAwait(false);
                await healthy.GetStream().WriteAsync(Encoding.ASCII.GetBytes($"PROXY TCP4 198.51.100.10 127.0.0.1 45001 {port}\r\n")).ConfigureAwait(false);
                var hello = await ReadHelloBytesAsync(healthy, TimeSpan.FromSeconds(3)).ConfigureAwait(false);
                Assert.That(hello, Is.EqualTo(new byte[] { 0xC1, 0x04, 0x00, 0x01 }), "Clean player IP must still receive ConnectServer hello.");
            }

            Assert.That(await WaitUntilAsync(() => countPlugin.GetConnectionCount(IPAddress.Parse("198.51.100.10")) == 0, TimeSpan.FromSeconds(3)).ConfigureAwait(false), Is.True, "Clean player IP counter must return to 0 after disconnect.");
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

            Assert.That(await WaitUntilAsync(() => connectServer.CurrentConnections == 3, TimeSpan.FromSeconds(3)).ConfigureAwait(false), Is.True, "Expected 3 active connections from 203.0.113.50.");
            Assert.That(connectServer.CurrentConnections, Is.EqualTo(3));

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

            Assert.That(await WaitUntilAsync(() => connectServer.CurrentConnections == 6, TimeSpan.FromSeconds(3)).ConfigureAwait(false), Is.True, "Expected 6 active connections reaching global MaxConnections.");
            Assert.That(connectServer.CurrentConnections, Is.EqualTo(6));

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
            Assert.That(await WaitUntilAsync(() => connectServer.CurrentConnections == 0, TimeSpan.FromSeconds(5)).ConfigureAwait(false), Is.True, "Expected all 6 connection slots to recover to 0 after flooders disconnect.");
            Assert.That(connectServer.CurrentConnections, Is.Zero);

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
        var targets = new[] { (Label: "503", Url: stub503.BaseUrl), (Label: "closed", Url: string.Empty) };

        foreach (var target in targets)
        {
            var hubUrl = target.Label == "closed" ? $"http://127.0.0.1:{GetUnusedPort()}" : target.Url;
            Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, hubUrl);
            DeveloperHub.ResetMemoryState();
            DeveloperHub.SetTestFeaturePolicyPublicKeyPem(pubPem);
            DeveloperHub.ChangeState(s =>
            {
                s.SetupTriedUtc = null;
                s.LastWeeklyTryUtc = null;
            });

            using var httpClient = new HttpClient { Timeout = TimeSpan.FromMilliseconds(800) };
            var update = await DeveloperHub.CheckForUpdateAsync("1.0.8", client: httpClient).ConfigureAwait(false);
            Assert.That(update.Authorized, Is.False);
            Assert.That(update.Denied, Is.False);
            Assert.That(update.Error, Is.Not.Empty);
            Assert.That(update.Error, Does.Not.Contain("No hub or machine id."));
            if (target.Label == "503")
            {
                Assert.That(update.Error, Does.Contain("503"));
            }

            // Note: DeveloperHubWeeklyService.RunOnceIfPrimaryAsync() uses DeveloperHub's DefaultClient (30 s timeout),
            // which returns promptly here because local 127.0.0.1 503 and connection-refused fail immediately.
            var weekly = new DeveloperHubWeeklyService(
                new EmptyServerProvider(),
                new StubHostLicenseProvider(),
                NullLogger<DeveloperHubWeeklyService>.Instance,
                () => true);
            var ranPrimary = await weekly.RunOnceIfPrimaryAsync().ConfigureAwait(false);
            Assert.That(ranPrimary, Is.True, $"Expected weekly service to execute against {target.Label} Hub target.");

            var afterState = DeveloperHub.ReadState();
            Assert.That(afterState.SetupTriedUtc, Is.Not.Null, $"Expected SendSetupAsync attempt against {target.Label} Hub target (not skipped by backoff).");
            Assert.That(afterState.LastWeeklyTryUtc, Is.Not.Null, $"Expected SendWeeklyAsync attempt against {target.Label} Hub target (not skipped by backoff).");
            if (target.Label == "503")
            {
                Assert.That(stub503.RequestCount, Is.GreaterThanOrEqualTo(3), "Expected update-check, setup, and weekly calls to hit local HTTP 503 stub.");
            }

            var gate = new HubFeatureGate(
                () => DeveloperHub.EvaluateFeaturePolicy(now.UtcDateTime),
                () => DeveloperHub.StateFile);
            var evaluated = gate.EvaluatePolicy(now.UtcDateTime);
            Assert.That(evaluated.Status, Is.EqualTo(FeaturePolicyStatus.Valid));
            Assert.That(evaluated.IsVerified, Is.True);

            foreach (var realm in AllFourRealms)
            {
                Assert.That(gate.IsRealmAllowed(realm, now.UtcDateTime), Is.True, $"Realm {realm} must stay admitted while Hub is down ({target.Label}).");
                Assert.That(gate.IsFeatureAllowedForRealm("payments-vip:vip", realm, now.UtcDateTime), Is.True, $"Signed VIP entitlement must remain active on {realm} ({target.Label}).");
                Assert.That(gate.IsFeatureAllowedForRealm("payments-vip:escrow", realm, now.UtcDateTime), Is.False, $"Signed disabled feature must stay blocked on {realm} ({target.Label}).");
                Assert.That(gate.IsFeatureAllowedForRealm("studio-content:arena", realm, now.UtcDateTime), Is.False, $"Signed globalDisable must stay blocked on {realm} ({target.Label}).");
            }
        }

        await AssertHealthyPlayerLoginSucceedsWhileHubDownAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// B10: With a real local HTTP 503 listener as Hub, verifies that expired (&gt;14d offline),
    /// invalid-signature (tampered well-formed envelope), and corrupt/truncated JSON policies keep
    /// verified Hub kill-switches enforced across all 4 realms, never retain expired entitlements,
    /// keep player protection active, and never lock out player logins.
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
        using var httpClient = new HttpClient { Timeout = TimeSpan.FromMilliseconds(800) };
        var update = await DeveloperHub.CheckForUpdateAsync("1.0.8", client: httpClient).ConfigureAwait(false);
        Assert.That(update.Authorized, Is.False);
        Assert.That(update.Denied, Is.False);
        Assert.That(update.Error, Does.Contain("503"));
        Assert.That(stub503.RequestCount, Is.GreaterThan(0), "Expected Hub check to hit the local HTTP 503 listener.");

        // 1. Expired signed policy while Hub is returning 503.
        var expiredGate = new HubFeatureGate(
            () => DeveloperHub.EvaluateFeaturePolicy(checkNow.UtcDateTime),
            () => DeveloperHub.StateFile);
        var expiredEval = expiredGate.EvaluatePolicy(checkNow.UtcDateTime);
        Assert.That(expiredEval.Status, Is.EqualTo(FeaturePolicyStatus.Expired));
        Assert.That(expiredEval.IsVerified, Is.False);
        Assert.That(expiredEval.EnforceFeatureGates, Is.False);
        Assert.That(expiredEval.EnabledFeatures, Is.Empty, "Expired policy must clear enabledFeatures entitlements.");
        AssertFourRealmKillAndProtectionBehavior(expiredGate, checkNow.UtcDateTime, "expired");

        // 2. Tampered Ed25519 signature inside an otherwise well-formed persisted state & envelope.
        var stateJson = JsonNode.Parse(File.ReadAllText(DeveloperHub.StateFile!))!.AsObject();
        var policyObj = stateJson["FeaturePolicy"]!.AsObject();
        var sigBytes = Convert.FromBase64String(policyObj["signature"]!.GetValue<string>());
        sigBytes[0] ^= 0xFF;
        policyObj["signature"] = Convert.ToBase64String(sigBytes);
        File.WriteAllText(DeveloperHub.StateFile!, stateJson.ToJsonString());

        var tamperedGate = new HubFeatureGate(
            () => DeveloperHub.EvaluateFeaturePolicy(checkNow.UtcDateTime),
            () => DeveloperHub.StateFile);
        var tamperedEval = tamperedGate.EvaluatePolicy(checkNow.UtcDateTime);
        Assert.That(tamperedEval.Status, Is.EqualTo(FeaturePolicyStatus.InvalidSignature));
        Assert.That(tamperedEval.IsVerified, Is.False);
        Assert.That(tamperedEval.EnforceFeatureGates, Is.False);
        Assert.That(tamperedEval.EnabledFeatures, Is.Empty);
        AssertFourRealmKillAndProtectionBehavior(tamperedGate, checkNow.UtcDateTime, "invalid-signature");

        // 3. Corrupt/truncated state file on disk while Hub is unreachable.
        File.WriteAllText(DeveloperHub.StateFile!, "{corrupted-policy-json");
        var corruptGate = new HubFeatureGate(
            () => DeveloperHub.EvaluateFeaturePolicy(checkNow.UtcDateTime),
            () => DeveloperHub.StateFile);
        var corruptEval = corruptGate.EvaluatePolicy(checkNow.UtcDateTime);
        Assert.That(corruptEval.Status, Is.EqualTo(FeaturePolicyStatus.Malformed));
        Assert.That(corruptEval.IsVerified, Is.False);
        Assert.That(corruptEval.EnforceFeatureGates, Is.False);
        Assert.That(corruptEval.EnabledFeatures, Is.Empty);
        AssertFourRealmKillAndProtectionBehavior(corruptGate, checkNow.UtcDateTime, "malformed");

        await AssertHealthyPlayerLoginSucceedsWhileHubDownAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// B10: Verifies cold-restart fail-safe behavior when tampered or corrupt policy JSON is on disk
    /// with zero prior in-memory <c>LastVerifiedKillsByStore</c> warmup and Hub returning 503.
    /// </summary>
    /// <returns>Async test task.</returns>
    [Test]
    public async Task HubDown_ColdRestartWithTamperedOrCorruptPolicy_FailsSafeWithoutInMemoryWarmupAsync()
    {
        var (priv, pubPem) = CreateEd25519KeyPair();
        var issued = DateTimeOffset.UtcNow.AddDays(-1);
        var checkNow = DateTimeOffset.UtcNow;

        var policyBytes = SignFeaturePolicy(
            priv,
            DeveloperHub.MachineId,
            revision: 99,
            issuedAt: issued,
            expiresAt: issued.AddDays(14),
            enforceFeatureGates: true,
            globalDisable: [],
            enabledFeatures: ["payments-vip:bank-topups"],
            disabledFeatures: []);
        DeveloperHub.SetTestFeaturePolicyPublicKeyPem(pubPem);
        DeveloperHub.RememberFolderLimits(new JsonObject { ["featurePolicy"] = JsonNode.Parse(policyBytes) }, issued.UtcDateTime, issued);

        var stateJson = JsonNode.Parse(File.ReadAllText(DeveloperHub.StateFile!))!.AsObject();
        var policyObj = stateJson["FeaturePolicy"]!.AsObject();
        var sigBytes = Convert.FromBase64String(policyObj["signature"]!.GetValue<string>());
        sigBytes[0] ^= 0xFF;
        policyObj["signature"] = Convert.ToBase64String(sigBytes);
        File.WriteAllText(DeveloperHub.StateFile!, stateJson.ToJsonString());

        await using var stub503 = new LocalHttp503Blackhole();
        Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, stub503.BaseUrl);

        // Cold-restart simulation: clear all in-memory Hub/policy caches before evaluating tampered disk state.
        DeveloperHub.ResetMemoryState();
        BridgeRuntimeFeaturePolicy.ClearCachedPoliciesForTests();
        DeveloperHub.SetTestFeaturePolicyPublicKeyPem(pubPem);

        var tamperedGate = new HubFeatureGate(
            () => DeveloperHub.EvaluateFeaturePolicy(checkNow.UtcDateTime),
            () => DeveloperHub.StateFile);
        var tamperedEval = tamperedGate.EvaluatePolicy(checkNow.UtcDateTime);
        Assert.That(tamperedEval.Status, Is.EqualTo(FeaturePolicyStatus.InvalidSignature));
        Assert.That(tamperedEval.IsVerified, Is.False);
        Assert.That(tamperedEval.EnforceFeatureGates, Is.False);
        Assert.That(tamperedEval.EnabledFeatures, Is.Empty);
        foreach (var realm in AllFourRealms)
        {
            Assert.That(tamperedGate.IsRealmAllowed(realm, checkNow.UtcDateTime), Is.True, $"Realm {realm} must stay allowed on cold-restart invalid signature.");
            Assert.That(tamperedGate.IsFeatureAllowedForRealm("enterprise-security:account-safety", realm, checkNow.UtcDateTime), Is.True, $"Account safety protection must stay active on {realm} (cold-restart invalid-signature).");
        }

        // Cold-restart with corrupt/truncated state file on disk and empty in-memory caches.
        File.WriteAllText(DeveloperHub.StateFile!, "{corrupted-policy-json");
        DeveloperHub.ResetMemoryState();
        BridgeRuntimeFeaturePolicy.ClearCachedPoliciesForTests();
        DeveloperHub.SetTestFeaturePolicyPublicKeyPem(pubPem);

        var corruptGate = new HubFeatureGate(
            () => DeveloperHub.EvaluateFeaturePolicy(checkNow.UtcDateTime),
            () => DeveloperHub.StateFile);
        var corruptEval = corruptGate.EvaluatePolicy(checkNow.UtcDateTime);
        Assert.That(corruptEval.Status, Is.EqualTo(FeaturePolicyStatus.Malformed));
        Assert.That(corruptEval.IsVerified, Is.False);
        Assert.That(corruptEval.EnforceFeatureGates, Is.False);
        Assert.That(corruptEval.EnabledFeatures, Is.Empty);
        foreach (var realm in AllFourRealms)
        {
            Assert.That(corruptGate.IsRealmAllowed(realm, checkNow.UtcDateTime), Is.True, $"Realm {realm} must stay allowed on cold-restart malformed policy.");
            Assert.That(corruptGate.IsFeatureAllowedForRealm("enterprise-security:account-safety", realm, checkNow.UtcDateTime), Is.True, $"Account safety protection must stay active on {realm} (cold-restart malformed).");
        }

        await AssertHealthyPlayerLoginSucceedsWhileHubDownAsync().ConfigureAwait(false);
    }

    private static void AssertFourRealmKillAndProtectionBehavior(HubFeatureGate gate, DateTime checkNowUtc, string label)
    {
        foreach (var realm in AllFourRealms)
        {
            Assert.That(gate.IsRealmAllowed(realm, checkNowUtc), Is.True, $"Realm {realm} must stay allowed ({label}).");
            Assert.That(gate.IsFeatureAllowedForRealm("studio-content:arena", realm, checkNowUtc), Is.False, $"globalDisable must remain blocked on {realm} ({label}).");
            Assert.That(gate.IsFeatureAllowedForRealm("payments-vip:escrow", realm, checkNowUtc), Is.False, $"disabledFeatures escrow must remain blocked on {realm} ({label}).");
            Assert.That(gate.IsFeatureAllowedForRealm("payments-vip:vip", realm, checkNowUtc), Is.False, $"disabledFeatures vip must remain blocked on {realm} ({label}).");
            Assert.That(gate.IsFeatureAllowedForRealm("enterprise-security:account-safety", realm, checkNowUtc), Is.True, $"Account safety protection must stay active on {realm} ({label}).");
        }
    }

    /// <summary>Verifies <see cref="LoginAction"/> completes with <see cref="LoginResult.Ok"/> while the Hub endpoint is down.</summary>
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

    private static async Task TryWriteAsync(TcpClient client, byte[] bytes)
    {
        try
        {
            await client.GetStream().WriteAsync(bytes).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or SocketException or ObjectDisposedException || (ex is InvalidOperationException && !client.Connected))
        {
        }
    }

    private static async Task<byte[]> ReadHelloOrEmptyAsync(TcpClient client, TimeSpan timeout)
    {
        try
        {
            return await ReadHelloBytesAsync(client, timeout).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is TimeoutException or IOException or SocketException or ObjectDisposedException || (ex is InvalidOperationException && !client.Connected))
        {
            return [];
        }
    }

    private static async Task<bool> DidCloseWithinAsync(TcpClient client, TimeSpan timeout)
    {
        var buffer = new byte[64];
        var startTimestamp = Stopwatch.GetTimestamp();
        try
        {
            while (true)
            {
                var remaining = timeout - Stopwatch.GetElapsedTime(startTimestamp);
                if (remaining <= TimeSpan.Zero)
                {
                    return false;
                }

                var read = await client.GetStream().ReadAsync(buffer).AsTask().WaitAsync(remaining).ConfigureAwait(false);
                if (read <= 0)
                {
                    return true;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException || (ex is InvalidOperationException && !client.Connected))
        {
            return true;
        }
        catch (TimeoutException)
        {
            return false;
        }
    }

    private static async Task<bool> WaitUntilAsync(Func<bool> predicate, TimeSpan timeout)
    {
        var startTimestamp = Stopwatch.GetTimestamp();
        while (!predicate())
        {
            if (Stopwatch.GetElapsedTime(startTimestamp) >= timeout)
            {
                return false;
            }

            await Task.Delay(25).ConfigureAwait(false);
        }

        return true;
    }

    /// <summary>
    /// Reserves two distinct ephemeral loopback ports simultaneously before releasing them for ConnectServer bind.
    /// A brief TOCTOU window remains because <see cref="ClientListener"/> binds its own socket using <see cref="ProxyHeader.BridgePortOffset"/>.
    /// </summary>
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
        private static readonly byte[] ResponsePayload =
            Encoding.ASCII.GetBytes("HTTP/1.1 503 Service Unavailable\r\nContent-Length: 2\r\nConnection: close\r\n\r\n{}");

        private static readonly byte[] HeaderTerminator = "\r\n\r\n"u8.ToArray();

        private readonly TcpListener _listener;
        private readonly CancellationTokenSource _cts = new();
        private readonly ConcurrentDictionary<int, Task> _inFlight = new();
        private readonly Task _acceptLoop;
        private int _nextClientId;
        private int _requestCount;

        public LocalHttp503Blackhole()
        {
            this._listener = new TcpListener(IPAddress.Loopback, 0);
            this._listener.Start();
            this.Port = ((IPEndPoint)this._listener.LocalEndpoint).Port;
            this._acceptLoop = Task.Run(() => this.AcceptLoopAsync(this._cts.Token));
        }

        public int Port { get; }

        public int RequestCount => Volatile.Read(ref this._requestCount);

        public string BaseUrl => $"http://127.0.0.1:{this.Port}";

        public async ValueTask DisposeAsync()
        {
            this._cts.Cancel();
            this._listener.Stop();
            try
            {
                await this._acceptLoop.ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is OperationCanceledException or SocketException)
            {
            }

            if (!this._inFlight.IsEmpty)
            {
                try
                {
                    await Task.WhenAll(this._inFlight.Values).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is OperationCanceledException or SocketException or IOException)
                {
                }
            }

            this._cts.Dispose();
        }

        private async Task AcceptLoopAsync(CancellationToken ct)
        {
            while (!ct.IsCancellationRequested)
            {
                TcpClient client;
                try
                {
                    client = await this._listener.AcceptTcpClientAsync(ct).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is OperationCanceledException or SocketException)
                {
                    break;
                }

                var id = Interlocked.Increment(ref this._nextClientId);
                var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                var task = Task.Run(() => this.HandleClientAsync(id, client, gate.Task, ct));
                this._inFlight[id] = task;
                gate.SetResult();
            }
        }

        private static int ParseContentLength(ReadOnlySpan<byte> headerBytes)
        {
            var headers = Encoding.ASCII.GetString(headerBytes);
            foreach (var rawLine in headers.Split("\r\n"))
            {
                const string prefix = "Content-Length:";
                if (rawLine.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                    && int.TryParse(rawLine.AsSpan(prefix.Length).Trim(), out var len)
                    && len > 0)
                {
                    return len;
                }
            }

            return 0;
        }

        private async Task HandleClientAsync(int id, TcpClient client, Task gate, CancellationToken serverCt)
        {
            try
            {
                await gate.ConfigureAwait(false);
                using (client)
                using (var connCts = CancellationTokenSource.CreateLinkedTokenSource(serverCt))
                {
                    connCts.CancelAfter(TimeSpan.FromSeconds(2));
                    var stream = client.GetStream();
                    var buffer = new byte[16 * 1024];
                    var total = 0;
                    var headerEnd = -1;
                    while (total < buffer.Length)
                    {
                        var read = await stream.ReadAsync(buffer.AsMemory(total, buffer.Length - total), connCts.Token).ConfigureAwait(false);
                        if (read == 0)
                        {
                            break;
                        }

                        total += read;
                        var termIdx = buffer.AsSpan(0, total).IndexOf(HeaderTerminator);
                        if (termIdx >= 0)
                        {
                            headerEnd = termIdx + HeaderTerminator.Length;
                            break;
                        }
                    }

                    if (headerEnd > 0)
                    {
                        var contentLength = ParseContentLength(buffer.AsSpan(0, headerEnd));
                        var bodyRead = total - headerEnd;
                        var scratch = new byte[4096];
                        while (bodyRead < contentLength)
                        {
                            var toRead = Math.Min(scratch.Length, contentLength - bodyRead);
                            var read = await stream.ReadAsync(scratch.AsMemory(0, toRead), connCts.Token).ConfigureAwait(false);
                            if (read == 0)
                            {
                                break;
                            }

                            bodyRead += read;
                        }
                    }

                    Interlocked.Increment(ref this._requestCount);
                    await stream.WriteAsync(ResponsePayload, connCts.Token).ConfigureAwait(false);
                    await stream.FlushAsync(connCts.Token).ConfigureAwait(false);
                    try
                    {
                        client.Client.Shutdown(SocketShutdown.Send);
                    }
                    catch (SocketException)
                    {
                    }
                }
            }
            catch (Exception ex) when (ex is OperationCanceledException or SocketException or IOException)
            {
            }
            finally
            {
                this._inFlight.TryRemove(id, out _);
            }
        }
    }
}
