// <copyright file="WssRelayForwarderTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.Tests;

using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Runtime.Versioning;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

/// <summary>
/// Unit and loopback integration tests for <see cref="WssRelayForwarder"/> (B5)
/// and <see cref="Launcher.CreateStartInfo"/> split <c>WebHost</c>/<c>WebScheme</c> (B4).
/// </summary>
[TestFixture]
[SupportedOSPlatform("windows")]
public sealed class WssRelayForwarderTests
{
    /// <summary>Verifies <c>/data/seasons.json</c> parsing across all 4 realms, chat 45980+offset, and admin/DB exclusion.</summary>
    [Test]
    public void ParsesSeasonsJson_All4Realms_Chat45980PlusOffset_AndExcludesAdminDbPorts()
    {
        const string seasonsJson = """
            {
              "s6": true,
              "s9": true,
              "arena": true,
              "classic": true,
              "connect": {
                "s6": 44406,
                "s9": 44506,
                "arena": 44606,
                "classic": 44706
              },
              "gamePorts": [45901, 5432, 8095, 8080, 443]
            }
            """;

        var plans = WssRelayForwarder.ParseSeasonsPorts(seasonsJson);
        var ports = plans.Select(p => p.Port).ToHashSet();

        // All 4 realms' connect + game + chat ports (45980 + 0/+100/+200/+300) present
        Assert.That(ports, Does.Contain(44406));
        Assert.That(ports, Does.Contain(44506));
        Assert.That(ports, Does.Contain(44606));
        Assert.That(ports, Does.Contain(44706));
        Assert.That(ports, Does.Contain(45901));
        Assert.That(ports, Does.Contain(46001));
        Assert.That(ports, Does.Contain(46101));
        Assert.That(ports, Does.Contain(46201));
        Assert.That(ports, Does.Contain(55901));
        Assert.That(ports, Does.Contain(56001));
        Assert.That(ports, Does.Contain(56101));
        Assert.That(ports, Does.Contain(56201));
        Assert.That(ports, Does.Contain(45980));
        Assert.That(ports, Does.Contain(46080));
        Assert.That(ports, Does.Contain(46180));
        Assert.That(ports, Does.Contain(46280));

        // Admin, DB, and Web ports are never forwarded
        Assert.That(ports, Does.Not.Contain(5432));
        Assert.That(ports, Does.Not.Contain(8095));
        Assert.That(ports, Does.Not.Contain(8195));
        Assert.That(ports, Does.Not.Contain(8295));
        Assert.That(ports, Does.Not.Contain(8395));
        Assert.That(ports, Does.Not.Contain(8080));
        Assert.That(ports, Does.Not.Contain(443));
    }

    /// <summary>Verifies <see cref="WssRelayForwarder.TryExtractWholeMuPacket"/> for C1/C3 and C2/C4 packets.</summary>
    [Test]
    public void MuPacketReframing_HandlesFragmentedAndCoalescedPackets()
    {
        byte[] c1 = [0xC1, 0x05, 0x00, 0x01, 0x02];
        byte[] c2 = [0xC2, 0x00, 0x06, 0xF4, 0x06, 0x99];
        byte[] combined = [.. c1, .. c2];

        // Fragmented C1 (< 5 bytes) waits cleanly
        Assert.That(WssRelayForwarder.TryExtractWholeMuPacket(c1.AsSpan(0, 3), out _, out var bad1), Is.False);
        Assert.That(bad1, Is.False);

        // Coalesced C1 + C2 extracts exact C1 length first, then C2
        Assert.That(WssRelayForwarder.TryExtractWholeMuPacket(combined.AsSpan(), out var len1, out _), Is.True);
        Assert.That(len1, Is.EqualTo(5));
        Assert.That(WssRelayForwarder.TryExtractWholeMuPacket(combined.AsSpan(5), out var len2, out _), Is.True);
        Assert.That(len2, Is.EqualTo(6));

        // Invalid header byte flags malformed
        Assert.That(WssRelayForwarder.TryExtractWholeMuPacket([0xAA, 0x04, 0x01, 0x02], out _, out var bad2), Is.False);
        Assert.That(bad2, Is.True);
    }

    /// <summary>Verifies TCP-to-WSS forwarding across all 4 realms + chat + transient upstream reconnect.</summary>
    [Test]
    public async Task EndToEndTcpToWebSocket_ForwardsPacketsAndRetriesTransientDisconnectAsync()
    {
        var dialedUris = new List<Uri>();
        var attempts = 0;

        await using var forwarder = new WssRelayForwarder(
            webSocketFactory: (uri, _) =>
            {
                lock (dialedUris)
                {
                    dialedUris.Add(uri);
                }

                if (Interlocked.Increment(ref attempts) == 1)
                {
                    throw new WebSocketException("Transient edge reset");
                }

                return Task.FromResult<WebSocket>(new EchoMuPacketWebSocket());
            },
            maxConnectAttempts: 3);

        var plans = new[]
        {
            new RelayPortPlan("s6", "connect", 44406),
            new RelayPortPlan("s9", "connect", 44506),
            new RelayPortPlan("arena", "connect", 44606),
            new RelayPortPlan("classic", "connect", 44706),
            new RelayPortPlan("classic", "chat", 46280),
        };

        forwarder.Start(plans, new Uri("https://play.example.com"), _ => 0);
        Assert.That(forwarder.BoundPorts, Has.Count.EqualTo(5));
        Assert.That(forwarder.Conflicts, Is.Empty);

        // Connect to the Classic chat forwarded listener and send coalesced C1 + C4 MU packets
        var chatLocalPort = forwarder.BoundPorts[4];
        using var tcp = new TcpClient();
        await tcp.ConnectAsync(IPAddress.Loopback, chatLocalPort).ConfigureAwait(false);
        await using var stream = tcp.GetStream();

        byte[] p1 = [0xC1, 0x04, 0x05, 0x77];
        byte[] p2 = [0xC4, 0x00, 0x05, 0x04, 0x88];
        await stream.WriteAsync(new byte[] { p1[0], p1[1] }).ConfigureAwait(false);
        await Task.Delay(25).ConfigureAwait(false);
        await stream.WriteAsync(new byte[] { p1[2], p1[3], p2[0], p2[1], p2[2], p2[3], p2[4] }).ConfigureAwait(false);

        var received = new byte[9];
        var total = 0;
        using var readTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (total < received.Length)
        {
            var n = await stream.ReadAsync(received.AsMemory(total), readTimeout.Token).ConfigureAwait(false);
            if (n <= 0)
            {
                break;
            }

            total += n;
        }

        Assert.That(total, Is.EqualTo(9));
        Assert.That(received, Is.EqualTo(new byte[] { 0xC1, 0x04, 0x05, 0x77, 0xC4, 0x00, 0x05, 0x04, 0x88 }));
        Assert.That(forwarder.ReconnectAttempts, Is.GreaterThanOrEqualTo(1));
        Assert.That(dialedUris.Any(u => u.ToString() == "wss://play.example.com/relay?host=127.0.0.1&port=46280&encrypted=0"), Is.True);
    }

    /// <summary>Verifies port-already-in-use conflicts are captured with EN/VI remediation without throwing.</summary>
    [Test]
    public void PortAlreadyInUse_CapturesLocalizedConflictWithoutThrowing()
    {
        using var blocker = new TcpListener(IPAddress.Loopback, 0);
        blocker.Server.ExclusiveAddressUse = true;
        blocker.Start();
        var busyPort = ((IPEndPoint)blocker.LocalEndpoint).Port;

        using var forwarder = new WssRelayForwarder();
        forwarder.Start(
            [new RelayPortPlan("s6", "connect", 44406)],
            new Uri("https://play.example.com"),
            _ => busyPort);

        Assert.That(forwarder.BoundPorts, Is.Empty);
        Assert.That(forwarder.Conflicts, Has.Count.EqualTo(1));
        Assert.That(forwarder.Conflicts[0].Port, Is.EqualTo(44406));
        Assert.That(forwarder.Conflicts[0].MessageEn, Does.Contain("already in use"));
        Assert.That(forwarder.Conflicts[0].MessageVi, Does.Contain("đang bị chương trình khác chiếm"));
    }

    /// <summary>Verifies B4 split <c>WebHost</c>/<c>WebScheme</c>/<c>WebPort</c> passed cleanly alongside loopback <c>ConnectHost</c>.</summary>
    [Test]
    public void Launcher_CreateStartInfo_PassesSplitWebHostAndLoopbackConnectHost()
    {
        var exePath = Path.Combine(Path.GetTempPath(), "hnmo-b4-games", "HNMO-game.exe");
        var info = Launcher.CreateStartInfo(
            exePath,
            "127.0.0.1",
            44406,
            webHost: "play.example.com",
            webScheme: "https",
            webPort: 443);

        Assert.That(info.UseShellExecute, Is.False);
        Assert.That(info.ArgumentList, Is.EqualTo(new[] { "connect", "/u127.0.0.1", "/p44406" }));
        Assert.That(info.Environment["HNMO_WEB_HOST"], Is.EqualTo("play.example.com"));
        Assert.That(info.Environment["HNMO_WEB_SCHEME"], Is.EqualTo("https"));
        Assert.That(info.Environment["HNMO_WEB_PORT"], Is.EqualTo("443"));
    }

    [Test]
    public void ParsesSeasonsJson_DefaultsChannels1To6_WhenGamePortsOmitted()
    {
        const string seasonsJson = """
        {
          "connect": {
            "s6": 44406,
            "s9": 44506,
            "arena": 44606,
            "classic": 44706
          }
        }
        """;

        var plans = WssRelayForwarder.ParseSeasonsPorts(seasonsJson);

        Assert.That(plans, Has.Some.EqualTo(new RelayPortPlan("s6", "game", 45903)));
        Assert.That(plans, Has.Some.EqualTo(new RelayPortPlan("s6", "game", 45906)));
        Assert.That(plans, Has.Some.EqualTo(new RelayPortPlan("s9", "game", 46003)));
        Assert.That(plans, Has.Some.EqualTo(new RelayPortPlan("arena", "game", 46103)));
        Assert.That(plans, Has.Some.EqualTo(new RelayPortPlan("classic", "game", 46203)));
    }

    [Test]
    public async Task EndToEndTcpToWebSocket_ForwardsChannel3GamePortAsync()
    {
        Uri? connectedUri = null;
        var ws = new EchoMuPacketWebSocket();
        await using var forwarder = new WssRelayForwarder(
            webSocketFactory: (uri, _) =>
            {
                connectedUri = uri;
                return Task.FromResult<WebSocket>(ws);
            });

        const string seasonsJson = """{ "connect": { "s6": 44406 } }""";
        var plans = WssRelayForwarder.ParseSeasonsPorts(seasonsJson)
            .Where(p => p.Port == 45903)
            .ToArray();
        Assert.That(plans, Has.Length.EqualTo(1));

        forwarder.Start(plans, new Uri("https://play.example.com"), _ => 0);
        Assert.That(forwarder.BoundPorts, Has.Count.EqualTo(1));

        using var tcp = new System.Net.Sockets.TcpClient();
        await tcp.ConnectAsync(System.Net.IPAddress.Loopback, forwarder.BoundPorts[0]);
        using var stream = tcp.GetStream();
        byte[] packet = [0xC1, 0x05, 0xF4, 0x03, 0x2A];
        await stream.WriteAsync(packet);
        await stream.FlushAsync();

        var echoed = new byte[packet.Length];
        var read = 0;
        while (read < echoed.Length)
        {
            var n = await stream.ReadAsync(echoed.AsMemory(read));
            Assert.That(n, Is.GreaterThan(0));
            read += n;
        }

        Assert.That(echoed, Is.EqualTo(packet));
        Assert.That(connectedUri?.ToString(), Is.EqualTo("wss://play.example.com/relay?host=127.0.0.1&port=45903&encrypted=0"));
    }

    [Test]
    public async Task LaunchGameForServerAsync_DisablesPlayButtonWhileConnecting_AndAbortsWithErrorOnRelayFailureAsync()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "hnmo-relay-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var exePath = Path.Combine(tempDir, GameExeLocator.DefaultFileName);
            Directory.CreateDirectory(Path.GetDirectoryName(exePath)!);
            await File.WriteAllBytesAsync(exePath, [0x4D, 0x5A]);
            var (keyPair, pubPem) = ClientUpdaterHardeningTests.GenerateTestEd25519KeyPair();
            var (pakBytes, manifestBytes) = ClientUpdaterHardeningTests.BuildValidPak();
            var sigBytes = ClientUpdaterHardeningTests.SignJsonDetached(keyPair, pubPem, manifestBytes, PakRepairAndUpdater.PakSignDomain);
            var dataDir = Path.Combine(tempDir, "Data");
            Directory.CreateDirectory(dataDir);
            TestClientPacks.Write(Path.GetDirectoryName(dataDir)!, TestClientPacks.Others);
            await File.WriteAllBytesAsync(Path.Combine(dataDir, "hnmo.pak"), pakBytes);
            await File.WriteAllBytesAsync(Path.Combine(dataDir, "hnmo.pak.manifest.json"), manifestBytes);
            await File.WriteAllBytesAsync(Path.Combine(dataDir, "hnmo.pak.manifest.json.sig"), sigBytes);
            var pingGate = new TaskCompletionSource<int?>(TaskCreationOptions.RunContinuationsAsynchronously);
            using var httpClient = new HttpClient(new StubStatusHttpMessageHandler(HttpStatusCode.BadGateway));
            using var form = new MainForm(null, httpClient, clientDirOverride: tempDir);
            form.TrustedPublicKeysPem = [pubPem];
            form.SuppressMessageBoxesForTests = true;
            var entry = new SavedServerEntry
            {
                ServerId = "relay-fail-test",
                Name = "Relay Fail Realm",
                Host = "127.0.0.1",
                Port = 44406,
                WebsiteUrl = "https://play.example.com",
                Status = "online",
            };
            form.SetTestServers([entry]);
            form.MeasurePingOverrideForTests = (_, _) => pingGate.Task;

            Assert.That(form.IsPlayButtonEnabled, Is.True);
            var launchTask = form.LaunchGameForServerAsync(entry, null, null);
            Assert.That(form.IsPlayButtonEnabled, Is.False);

            pingGate.SetResult(null);
            while (!launchTask.IsCompleted)
            {
                System.Windows.Forms.Application.DoEvents();
                Thread.Sleep(10);
            }

            await launchTask;

            Assert.That(form.IsPlayButtonEnabled, Is.True);
            Assert.That(form.LaunchBlockedCountForTests, Is.EqualTo(1));
            Assert.That(form.LastDialogMessageForTests, Does.Contain("44406"));
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Test]
    public async Task PrepareLaunchEndpointAsync_WhenTcpUnreachableAndSeasonsHttpFails_ReturnsOkFalseWithoutDirectFallbackAsync()
    {
        using var httpClient = new HttpClient(new StubStatusHttpMessageHandler(HttpStatusCode.ServiceUnavailable));
        using var form = new MainForm(null, httpClient);
        form.SuppressMessageBoxesForTests = true;
        form.MeasurePingOverrideForTests = (_, _) => Task.FromResult<int?>(null);

        var entry = new SavedServerEntry
        {
            ServerId = "relay-error-test",
            Name = "Tunnel Only Realm",
            Host = "198.51.100.10",
            Port = 44406,
            WebsiteUrl = "https://play.example.com",
            Status = "online",
        };

        var result = await form.PrepareLaunchEndpointAsync(entry);

        Assert.That(result.Ok, Is.False);
        Assert.That(form.LaunchBlockedCountForTests, Is.EqualTo(1));
        Assert.That(form.LastDialogMessageForTests, Does.Contain("44406"));
    }

    [Test]
    public async Task HandleFormClosingWithRelayCheck_WhenRelayGameRunning_MinimizesInsteadOfClosingUnlessConfirmedAsync()
    {
        using var httpClient = new HttpClient(new StubSeasonsHttpMessageHandler("""{ "connect": { "s6": 44406 } }"""));
        using var form = new MainForm(null, httpClient);
        form.SuppressMessageBoxesForTests = true;
        form.MeasurePingOverrideForTests = (_, _) => Task.FromResult<int?>(null);
        form.CreateRelayForwarderForTests = () => new WssRelayForwarder();

        var entry = new SavedServerEntry
        {
            ServerId = "relay-close-test",
            Name = "Tunnel Close Realm",
            Host = "198.51.100.10",
            Port = 44406,
            WebsiteUrl = "https://play.example.com",
            Status = "online",
        };

        var prep = await form.PrepareLaunchEndpointAsync(entry);
        Assert.That(prep.Ok, Is.True);
        Assert.That(prep.UsedRelay, Is.True);

        form.TrackRelayGameProcess(Process.GetCurrentProcess());
        Assert.That(form.HasRunningRelayGame(), Is.True);

        form.ConfirmCloseWhileRelayGameRunningForTests = () => false;
        var minimizeArgs = new FormClosingEventArgs(CloseReason.UserClosing, cancel: false);
        form.HandleFormClosingWithRelayCheck(minimizeArgs);

        Assert.That(minimizeArgs.Cancel, Is.True);
        Assert.That(form.WindowState, Is.EqualTo(FormWindowState.Minimized));

        form.ConfirmCloseWhileRelayGameRunningForTests = () => true;
        var closeArgs = new FormClosingEventArgs(CloseReason.UserClosing, cancel: false);
        form.HandleFormClosingWithRelayCheck(closeArgs);

        Assert.That(closeArgs.Cancel, Is.False);
    }

    [TestCase("http://127.0.0.1:8080", "127.0.0.1", "http", 8080, "s6")]
    [TestCase("http://127.0.0.1:18180", "127.0.0.1", "http", 18180, "s9")]
    [TestCase("http://192.168.5.26:18180", "192.168.5.26", "http", 18180, "arena")]
    [TestCase("https://play.example.com", "play.example.com", "https", 443, "classic")]
    public async Task PrepareLaunchEndpointAsync_PassesWebEndpointForHttpAndHttpsAcrossRealmsAsync(
        string websiteUrl,
        string expectedHost,
        string expectedScheme,
        int expectedPort,
        string season)
    {
        using var httpClient = new HttpClient(new StubStatusHttpMessageHandler(HttpStatusCode.OK));
        using var form = new MainForm(null, httpClient);
        form.SuppressMessageBoxesForTests = true;
        form.MeasurePingOverrideForTests = (_, _) => Task.FromResult<int?>(5);

        var entry = new SavedServerEntry
        {
            ServerId = "web-port-test",
            Name = "Web Port Realm",
            Host = expectedHost,
            Port = 45806,
            SelectedSeason = season,
            WebsiteUrl = websiteUrl,
            Status = "online",
        };

        var prep = await form.PrepareLaunchEndpointAsync(entry);

        Assert.Multiple(() =>
        {
            Assert.That(prep.Ok, Is.True);
            Assert.That(prep.UsedRelay, Is.False);
            Assert.That(prep.WebHost, Is.EqualTo(expectedHost));
            Assert.That(prep.WebScheme, Is.EqualTo(expectedScheme));
            Assert.That(prep.WebPort, Is.EqualTo(expectedPort));
        });
    }

    private sealed class StubStatusHttpMessageHandler(HttpStatusCode statusCode) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(new HttpResponseMessage(statusCode));
    }

    private sealed class StubSeasonsHttpMessageHandler(string json) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json"),
            });
    }

    private sealed class EchoMuPacketWebSocket : WebSocket
    {
        private readonly Queue<byte[]> _inbox = new();
        private readonly SemaphoreSlim _signal = new(0);
        private WebSocketState _state = WebSocketState.Open;

        public override WebSocketCloseStatus? CloseStatus => null;
        public override string? CloseStatusDescription => null;
        public override WebSocketState State => this._state;
        public override string? SubProtocol => null;

        public override void Abort() => this._state = WebSocketState.Aborted;

        public override Task CloseAsync(WebSocketCloseStatus closeStatus, string? statusDescription, CancellationToken cancellationToken)
        {
            this._state = WebSocketState.Closed;
            this._signal.Release();
            return Task.CompletedTask;
        }

        public override Task CloseOutputAsync(WebSocketCloseStatus closeStatus, string? statusDescription, CancellationToken cancellationToken)
            => this.CloseAsync(closeStatus, statusDescription, cancellationToken);

        public override void Dispose()
        {
            this._state = WebSocketState.Closed;
            this._signal.Dispose();
        }

        public override async Task<WebSocketReceiveResult> ReceiveAsync(ArraySegment<byte> buffer, CancellationToken cancellationToken)
        {
            await this._signal.WaitAsync(cancellationToken).ConfigureAwait(false);
            byte[]? packet;
            lock (this._inbox)
            {
                if (this._inbox.Count == 0)
                {
                    return new WebSocketReceiveResult(0, WebSocketMessageType.Close, true);
                }

                packet = this._inbox.Dequeue();
            }

            packet.CopyTo(buffer.Array!, buffer.Offset);
            return new WebSocketReceiveResult(packet.Length, WebSocketMessageType.Binary, true);
        }

        public override Task SendAsync(ArraySegment<byte> buffer, WebSocketMessageType messageType, bool endOfMessage, CancellationToken cancellationToken)
        {
            lock (this._inbox)
            {
                this._inbox.Enqueue(buffer.AsSpan().ToArray());
            }

            this._signal.Release();
            return Task.CompletedTask;
        }
    }
}
