// <copyright file="DomainTunnelTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using HNMO.Interfaces;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

namespace HNMO.Launcher.Tests;

[TestFixture]
[NonParallelizable]
public sealed class DomainTunnelTests
{
    private string? _tempRoot;
    private string? _saveDir;
    private string? _tokenStoreDir;
    private string? _prevStoreOverride;
    private string? _prevCloudflaredEnv;

    [SetUp]
    public void SetUp()
    {
        this._tempRoot = Path.Combine(Path.GetTempPath(), "hnmo-109-dt-" + Guid.NewGuid().ToString("N"));
        this._saveDir = Path.Combine(this._tempRoot, "save");
        this._tokenStoreDir = Path.Combine(this._tempRoot, "token-store");
        Directory.CreateDirectory(this._saveDir);
        Directory.CreateDirectory(this._tokenStoreDir);
        this._prevStoreOverride = CloudflaredTokenStore.StoreDirectoryOverrideForTests;
        this._prevCloudflaredEnv = Environment.GetEnvironmentVariable("HNMO_CLOUDFLARED_PATH");
        CloudflaredTokenStore.StoreDirectoryOverrideForTests = this._tokenStoreDir;
    }

    [TearDown]
    public void TearDown()
    {
        CloudflaredTokenStore.StoreDirectoryOverrideForTests = this._prevStoreOverride;
        Environment.SetEnvironmentVariable("HNMO_CLOUDFLARED_PATH", this._prevCloudflaredEnv);
        if (this._tempRoot is { Length: > 0 } dir && Directory.Exists(dir))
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

    private static string MakeSampleTunnelValue()
        => Convert.ToBase64String(Encoding.UTF8.GetBytes("""{"a":"acct109","t":"tunnel-id-109","s":"fixture"}"""));

    [Test]
    public void CloudflaredTokenStore_EncryptsAtRest_WriteOnlyApi_AndNeverWritesToHostSettingsJson()
    {
        var sampleVal = MakeSampleTunnelValue();
        Assert.That(CloudflaredTokenStore.HasToken(this._saveDir), Is.False);
        Assert.That(CloudflaredTokenStore.SaveToken(this._saveDir, sampleVal), Is.True);
        Assert.That(CloudflaredTokenStore.HasToken(this._saveDir), Is.True);

        // Encrypted file on disk must not contain plaintext token bytes.
        var storeFiles = Directory.GetFiles(this._tokenStoreDir!);
        Assert.That(storeFiles, Has.Length.EqualTo(1));
        var rawStoreText = Encoding.UTF8.GetString(File.ReadAllBytes(storeFiles[0]));
        Assert.That(rawStoreText, Does.Not.Contain(sampleVal));

        Assert.That(CloudflaredTokenStore.TryReadToken(this._saveDir, out var decrypted), Is.True);
        Assert.That(decrypted, Is.EqualTo(sampleVal));

        // HostSettingsStore persists non-secret domain config and strips any accidental secret extension key.
        var settingsPath = Path.Combine(this._saveDir!, HostSettingsStore.FileName);
        var settings = new HostSettings
        {
            PublicDomainUrl = "https://play.example.com",
            CloudflaredMode = "named",
            CloudflaredAutoStart = true,
            CloudflaredBinaryPath = "tools/cloudflared.exe",
            CloudflaredExpectedSha256 = new string('a', 64),
            CloudflaredExposeAdminOptIn = false,
            ExtensionData = new Dictionary<string, JsonElement>
            {
                ["tunnelToken"] = JsonSerializer.SerializeToElement(sampleVal),
            },
        };
        HostSettingsStore.Save(settingsPath, settings);

        var rawSettingsJson = File.ReadAllText(settingsPath);
        Assert.That(rawSettingsJson, Does.Not.Contain(sampleVal));
        Assert.That(rawSettingsJson, Does.Not.Contain("tunnelToken"));

        var reloaded = HostSettingsStore.LoadOrMigrate(settingsPath);
        Assert.That(reloaded.PublicDomainUrl, Is.EqualTo("https://play.example.com"));
        Assert.That(reloaded.CloudflaredMode, Is.EqualTo("named"));
        Assert.That(reloaded.CloudflaredAutoStart, Is.True);
        Assert.That(reloaded.CloudflaredBinaryPath, Is.EqualTo("tools/cloudflared.exe"));
        Assert.That(reloaded.CloudflaredExpectedSha256, Is.EqualTo(new string('a', 64)));
        Assert.That(reloaded.CloudflaredExposeAdminOptIn, Is.False);

        Assert.That(CloudflaredTokenStore.ClearToken(this._saveDir), Is.True);
        Assert.That(CloudflaredTokenStore.HasToken(this._saveDir), Is.False);
    }

    [Test]
    public void VerifyBinary_RejectsTamperedOrUnpinnedBinary_FailClosed()
    {
        var binPath = Path.Combine(this._tempRoot!, OperatingSystem.IsWindows() ? "cloudflared.exe" : "cloudflared");
        var originalBytes = Encoding.UTF8.GetBytes("official-stub-binary-v1");
        File.WriteAllBytes(binPath, originalBytes);
        var originalSha = Convert.ToHexStringLower(SHA256.HashData(originalBytes));

        var okResult = CloudflaredTunnelService.VerifyBinary(binPath, originalSha);
        Assert.That(okResult.Ok, Is.True, okResult.Error);
        Assert.That(okResult.ActualSha256, Is.EqualTo(originalSha));

        // Modify 1 byte -> fails SHA-256 check fail-closed.
        originalBytes[0] ^= 0xFF;
        File.WriteAllBytes(binPath, originalBytes);
        var tamperedResult = CloudflaredTunnelService.VerifyBinary(binPath, originalSha);
        Assert.That(tamperedResult.Ok, Is.False);
        Assert.That(tamperedResult.Error, Does.Contain("SHA-256"));

        // Unpinned binary without expectedSha256 -> fails against pinned official SHA-256 table.
        var unpinnedResult = CloudflaredTunnelService.VerifyBinary(binPath, expectedSha256: null);
        Assert.That(unpinnedResult.Ok, Is.False);
        Assert.That(unpinnedResult.Error, Does.Contain("pinned official"));
    }

    [Test]
    public async Task TunnelEndpoints_NeverLeakTokenInStatusResponsesOrLogsAsync()
    {
        var sampleVal = MakeSampleTunnelValue();
        var logFile = Path.Combine(this._tempRoot!, "stub-observed.txt");
        var exePath = CompileStubExe(
            this._tempRoot!,
            "cloudflared.exe",
            $$"""
            using System;
            using System.IO;
            using System.Threading;
            class Program {
                static int Main(string[] args) {
                    var tok = Environment.GetEnvironmentVariable("TUNNEL_TOKEN") ?? "";
                    Console.WriteLine("INF Starting tunnel with TUNNEL_TOKEN=" + tok);
                    Console.Error.WriteLine("ERR test line --token " + tok);
                    File.WriteAllText(@"{{logFile}}", tok);
                    Thread.Sleep(600);
                    return 0;
                }
            }
            """);
        var exeSha = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(exePath)));
        Environment.SetEnvironmentVariable("HNMO_CLOUDFLARED_PATH", exePath);

        var recorder = new RecordingLogger();
        var settings = new HostSettings
        {
            WebPort = 18080,
            PublicDomainUrl = "https://play.example.com",
            CloudflaredMode = "named",
            CloudflaredExpectedSha256 = exeSha,
        };
        using var tunnel = new CloudflaredTunnelService(
            this._tempRoot!,
            recorder,
            isAutoTunnelAllowed: () => true,
            saveDir: this._saveDir!,
            settingsProvider: () => settings);

        var hostSecret = "host-secret-" + Guid.NewGuid().ToString("N");
        var launcherOpts = new LauncherOptions
        {
            WebPort = 18080,
            HostSetupToken = hostSecret,
        };

        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddRateLimiter(BridgeRateLimiter.Configure);
        await using var app = builder.Build();
        app.UseRateLimiter();
        TunnelEndpoints.Map(app, launcherOpts, tunnel, () => settings, this._saveDir!);
        await app.StartAsync().ConfigureAwait(false);
        try
        {
            var baseUrl = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
            using var client = new HttpClient { BaseAddress = new Uri(baseUrl) };
            client.DefaultRequestHeaders.Add(HostSetupSecret.HeaderName, hostSecret);

            // Save token (write-only)
            using var saveResp = await client.PostAsync(
                "/api/control/domain-tunnel/token",
                new StringContent(JsonSerializer.Serialize(new { token = sampleVal }), Encoding.UTF8, "application/json")).ConfigureAwait(false);
            var saveBody = await saveResp.Content.ReadAsStringAsync().ConfigureAwait(false);
            Assert.That(saveResp.StatusCode, Is.EqualTo(HttpStatusCode.OK), saveBody);
            Assert.That(saveBody, Does.Contain("\"hasToken\":true"));
            Assert.That(saveBody, Does.Not.Contain(sampleVal));

            // Start tunnel via stored encrypted token
            using var startResp = await client.PostAsync("/api/control/domain-tunnel/start", content: null).ConfigureAwait(false);
            var startBody = await startResp.Content.ReadAsStringAsync().ConfigureAwait(false);
            Assert.That(startResp.StatusCode, Is.EqualTo(HttpStatusCode.OK), startBody);
            Assert.That(startBody, Does.Not.Contain(sampleVal));

            await Task.Delay(250).ConfigureAwait(false);

            // Status must never echo token even if process output echoed it
            var statusBody = await client.GetStringAsync("/api/control/domain-tunnel/status").ConfigureAwait(false);
            Assert.That(statusBody, Does.Contain("\"hasToken\":true"));
            Assert.That(statusBody, Does.Not.Contain(sampleVal));

            // Stop tunnel
            using var stopResp = await client.PostAsync("/api/control/domain-tunnel/stop", content: null).ConfigureAwait(false);
            var stopBody = await stopResp.Content.ReadAsStringAsync().ConfigureAwait(false);
            Assert.That(stopResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(stopBody, Does.Not.Contain(sampleVal));

            // Recorded ILogger messages must never contain token
            Assert.That(string.Join('\n', recorder.Messages), Does.Not.Contain(sampleVal));
        }
        finally
        {
            await tunnel.StopAsync().ConfigureAwait(false);
            await app.StopAsync().ConfigureAwait(false);
        }
    }

    [Test]
    public async Task CheckDomainAsync_HandlesOffline_WrongToken_And3xxRedirectCleanlyAsync()
    {
        var sampleVal = MakeSampleTunnelValue();
        CloudflaredTokenStore.SaveToken(this._saveDir, sampleVal);
        var settings = new HostSettings
        {
            WebPort = 18080,
            ConnectServerPort = 44406,
            PublicDomainUrl = "https://play.example.com",
            CloudflaredMode = "named",
            SeasonSixEnabled = true,
            SeasonNineEnabled = true,
            ArenaEnabled = true,
            ClassicEnabled = true,
        };

        // 1) Offline / unreachable HTTP & WSS -> clean structured failures, no exceptions
        using (var offlineTunnel = new CloudflaredTunnelService(
            this._tempRoot!,
            NullLogger.Instance,
            isAutoTunnelAllowed: () => true,
            saveDir: this._saveDir!,
            settingsProvider: () => settings))
        {
            var offlineReport = await offlineTunnel.CheckDomainAsync(
                settings,
                this._saveDir!,
                CancellationToken.None,
                httpHandlerFactory: () => new StubHttpHandler(_ => throw new HttpRequestException("Network is unreachable")),
                webSocketProbe: (_, _, _) => throw new WebSocketException("Offline")).ConfigureAwait(false);

            Assert.That(offlineReport.AllPassed, Is.False);
            Assert.That(offlineReport.Checks.First(c => c.Key == "httpsRoot").Status, Is.EqualTo("fail"));
            Assert.That(offlineReport.Checks.First(c => c.Key == "seasonsJson").Status, Is.EqualTo("fail"));
            Assert.That(offlineReport.Checks.First(c => c.Key == "wssRelay").Status, Is.EqualTo("fail"));
            Assert.That(offlineReport.Checks.First(c => c.Key == "httpsRoot").RemediationVi, Is.Not.Null.And.Not.Empty);
        }

        // 2) Wrong token exit -> clean wrong-token remediation
        var badTokenExe = CompileStubExe(
            this._tempRoot!,
            "cloudflared.exe",
            """
            using System;
            class Program {
                static int Main() {
                    Console.Error.WriteLine("ERR Provided Tunnel token is not valid: Unauthorized");
                    return 1;
                }
            }
            """);
        var badTokenSha = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(badTokenExe)));
        Environment.SetEnvironmentVariable("HNMO_CLOUDFLARED_PATH", badTokenExe);
        settings.CloudflaredExpectedSha256 = badTokenSha;

        using (var badTunnel = new CloudflaredTunnelService(
            this._tempRoot!,
            NullLogger.Instance,
            isAutoTunnelAllowed: () => true,
            saveDir: this._saveDir!,
            settingsProvider: () => settings))
        {
            var (ok, statusCode, err, _) = await badTunnel.StartConfiguredAsync(18080, settings, CancellationToken.None).ConfigureAwait(false);
            Assert.That(ok, Is.False);
            Assert.That(statusCode, Is.EqualTo(StatusCodes.Status502BadGateway));
            Assert.That(err, Does.Contain("unauthorized").IgnoreCase);

            var wrongTokenReport = await badTunnel.CheckDomainAsync(
                settings,
                this._saveDir!,
                CancellationToken.None,
                httpHandlerFactory: () => new StubHttpHandler(req =>
                    req.RequestUri!.AbsolutePath == "/data/seasons.json"
                        ? new HttpResponseMessage(HttpStatusCode.Redirect) { Headers = { Location = new Uri("https://play.example.com/other") } }
                        : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("ok") }),
                webSocketProbe: (_, _, _) => Task.FromResult<(bool, string?)>((true, null))).ConfigureAwait(false);

            var tunnelCheck = wrongTokenReport.Checks.First(c => c.Key == "tunnel");
            Assert.That(tunnelCheck.Status, Is.EqualTo("fail"));
            Assert.That(tunnelCheck.RemediationEn, Does.Contain("token"));

            var seasonsCheck = wrongTokenReport.Checks.First(c => c.Key == "seasonsJson");
            Assert.That(seasonsCheck.Status, Is.EqualTo("fail"));
            Assert.That(seasonsCheck.DetailEn, Does.Contain("redirect"));
        }

        // 3) Healthy running tunnel + 200 JSON + WSS + all 4 realms passing
        var goodExe = CompileStubExe(
            this._tempRoot!,
            "cloudflared.exe",
            """
            using System.Threading;
            class Program {
                static int Main() {
                    Thread.Sleep(2000);
                    return 0;
                }
            }
            """);
        settings.CloudflaredExpectedSha256 = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(goodExe)));
        Environment.SetEnvironmentVariable("HNMO_CLOUDFLARED_PATH", goodExe);

        using var goodTunnel = new CloudflaredTunnelService(
            this._tempRoot!,
            NullLogger.Instance,
            isAutoTunnelAllowed: () => true,
            saveDir: this._saveDir!,
            settingsProvider: () => settings);
        var started = await goodTunnel.StartConfiguredAsync(18080, settings, CancellationToken.None).ConfigureAwait(false);
        Assert.That(started.Ok, Is.True, started.Error);
        try
        {
            var passReport = await goodTunnel.CheckDomainAsync(
                settings,
                this._saveDir!,
                CancellationToken.None,
                httpHandlerFactory: () => new StubHttpHandler(req =>
                    req.RequestUri!.AbsolutePath == "/data/seasons.json"
                        ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"s6":true,"s9":true,"arena":true,"classic":true}""", Encoding.UTF8, "application/json") }
                        : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("<html>ok</html>", Encoding.UTF8, "text/html") }),
                webSocketProbe: (_, _, _) => Task.FromResult<(bool, string?)>((true, null))).ConfigureAwait(false);

            Assert.That(passReport.AllPassed, Is.True);
            Assert.That(passReport.Checks.Select(c => c.Key), Is.SupersetOf(new[] { "tunnel", "httpsRoot", "seasonsJson", "wssRelay", "realm_s6", "realm_s9", "realm_arena", "realm_classic" }));
            Assert.That(passReport.Checks.All(c => c.Status == "pass"), Is.True);
        }
        finally
        {
            await goodTunnel.StopAsync().ConfigureAwait(false);
        }
    }

    [Test]
    public async Task BridgeSecurityGate_BlocksAdminAndControlOverTunnelByDefault_AndServesAllFourRealmsAsync()
    {
        var settings = new HostSettings
        {
            WebPort = 18080,
            PublicDomainUrl = "https://mu.example.com",
            SeasonSixEnabled = true,
            SeasonNineEnabled = true,
            ArenaEnabled = true,
            ClassicEnabled = true,
            CloudflaredExposeAdminOptIn = false,
        };
        var hostSecret = "host-secret-" + Guid.NewGuid().ToString("N");
        var launcherOpts = new LauncherOptions
        {
            WebPort = 18080,
            HostSetupToken = hostSecret,
            SeasonSixEnabled = true,
            SeasonNineEnabled = true,
            ArenaEnabled = true,
            ClassicEnabled = true,
        };

        using var tunnel = new CloudflaredTunnelService(
            this._tempRoot!,
            NullLogger.Instance,
            isAutoTunnelAllowed: () => true,
            saveDir: this._saveDir!,
            settingsProvider: () => settings);

        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddRateLimiter(BridgeRateLimiter.Configure);
        await using var app = builder.Build();
        app.UseRateLimiter();
        var ownTunnelActive = false;
        TunnelEndpoints.UseCloudflareAdminGate(app, () => settings, _ => Task.FromResult("/admin-secret"), isOwnTunnelActive: () => ownTunnelActive);
        app.MapGet("/", () => Results.Redirect("/home.html"));
        app.MapGet("/home.html", (HttpContext ctx) => Results.Text("home:" + ctx.Request.Query["season"], "text/html"));
        app.MapGet("/admin-secret/{**rest}", () => Results.Text("admin-reached", "text/plain"));
        TunnelEndpoints.MapRealmEntryRoutes(app, () => settings, launcherOpts, startingLauncher: null);
        TunnelEndpoints.Map(app, launcherOpts, tunnel, () => settings, this._saveDir!);

        await app.StartAsync().ConfigureAwait(false);
        try
        {
            var baseUrl = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
            using var client = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false }) { BaseAddress = new Uri(baseUrl) };

            // 0) Host's own Cloudflare + domain is NOT locked out while HNMO's own cloudflared tunnel is OFF
            using (var externalCfReq = new HttpRequestMessage(HttpMethod.Get, "/admin-secret/dashboard"))
            {
                externalCfReq.Headers.Add("CF-Connecting-IP", "198.51.100.77");
                externalCfReq.Headers.Host = "mu.example.com";
                using var externalCfResp = await client.SendAsync(externalCfReq).ConfigureAwait(false);
                Assert.That(externalCfResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            }

            ownTunnelActive = true;

            // 1) All 4 realm web paths work over tunnel traffic
            foreach (var (path, expectedLoc) in new[]
            {
                ("/", "/home.html"),
                ("/s9/", "/home.html?season=s9"),
                ("/arena/", "/home.html?season=arena"),
                ("/classic/", "/home.html?season=classic"),
            })
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, path);
                req.Headers.Add("CF-Connecting-IP", "198.51.100.77");
                req.Headers.Host = "mu.example.com";
                using var resp = await client.SendAsync(req).ConfigureAwait(false);
                var body = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                Assert.That(resp.StatusCode, Is.EqualTo(HttpStatusCode.Redirect), $"{path}: {body}");
                Assert.That(resp.Headers.Location?.ToString(), Is.EqualTo(expectedLoc), path);
            }

            // 2) Disabled realm returns 404
            settings.ClassicEnabled = false;
            using (var classicOffReq = new HttpRequestMessage(HttpMethod.Get, "/classic/"))
            {
                classicOffReq.Headers.Add("CF-Connecting-IP", "198.51.100.77");
                using var classicOffResp = await client.SendAsync(classicOffReq).ConfigureAwait(false);
                Assert.That(classicOffResp.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            }

            settings.ClassicEnabled = true;

            // 3) AdminPanel (all 4 realm suffixes) & /api/control/* blocked with 403 over Cloudflare tunnel when opt-in is false
            foreach (var blockedPath in new[]
            {
                "/admin-secret/",
                "/admin-secret/s9/",
                "/admin-secret/arena/",
                "/admin-secret/classic/",
                "/api/control/domain-tunnel/status",
            })
            {
                using var cfReq = new HttpRequestMessage(HttpMethod.Get, blockedPath);
                cfReq.Headers.Add("Cf-Ray", "99999-SYD");
                using var cfResp = await client.SendAsync(cfReq).ConfigureAwait(false);
                Assert.That(cfResp.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden), blockedPath);
            }

            // Matching PublicDomainUrl host without CF-* headers is also detected as tunnel traffic & blocked
            using (var hostMatchReq = new HttpRequestMessage(HttpMethod.Get, "/admin-secret/"))
            {
                hostMatchReq.Headers.Host = "mu.example.com";
                using var hostMatchResp = await client.SendAsync(hostMatchReq).ConfigureAwait(false);
                Assert.That(hostMatchResp.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            }

            // 4) Direct localhost host request is allowed
            using (var localReq = new HttpRequestMessage(HttpMethod.Get, "/api/control/domain-tunnel/status"))
            {
                localReq.Headers.Add(HostSetupSecret.HeaderName, hostSecret);
                using var localResp = await client.SendAsync(localReq).ConfigureAwait(false);
                Assert.That(localResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            }

            // 5) Opt-in allows AdminPanel through gateway
            settings.CloudflaredExposeAdminOptIn = true;
            using (var optInReq = new HttpRequestMessage(HttpMethod.Get, "/admin-secret/dashboard"))
            {
                optInReq.Headers.Add("CF-Connecting-IP", "198.51.100.77");
                using var optInResp = await client.SendAsync(optInReq).ConfigureAwait(false);
                Assert.That(optInResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
                Assert.That(await optInResp.Content.ReadAsStringAsync().ConfigureAwait(false), Is.EqualTo("admin-reached"));
            }
        }
        finally
        {
            await app.StopAsync().ConfigureAwait(false);
        }
    }

    [Test]
    public void ClientDownloadPage_SeparatesHttpsWebUrlFromRawTcpGameAddress()
    {
        var (webUrl, gameHost) = ClientDownloadPage.ResolveSplitEndpoint(
            requestHost: "mu.example.com",
            publicDomainUrl: "https://mu.example.com",
            gameAddress: "203.0.113.50");

        Assert.That(webUrl, Is.EqualTo("https://mu.example.com"));
        Assert.That(gameHost, Is.EqualTo("203.0.113.50"));

        var profileJson = ClientDownloadPage.BuildServerProfileJson(
            "HNMO",
            gameHost,
            44406,
            season: "s9",
            seasons: [new ClientDownloadSeason("s9", "Season 9", 44506)],
            webUrl: webUrl);
        using var doc = JsonDocument.Parse(profileJson);
        Assert.That(doc.RootElement.GetProperty("host").GetString(), Is.EqualTo("203.0.113.50"));
        Assert.That(doc.RootElement.GetProperty("port").GetInt32(), Is.EqualTo(44506));
        Assert.That(doc.RootElement.GetProperty("webUrl").GetString(), Is.EqualTo("https://mu.example.com"));

        var html = ClientDownloadPage.RenderHtml(
            "HNMO",
            gameHost,
            44406,
            "https://download.hnmo.au/releases/1.0.9/HNMO-client.zip",
            season: "s9",
            seasons: [new ClientDownloadSeason("s9", "Season 9", 44506)],
            logoUrl: null,
            theme: null,
            downloadStatus: null,
            webUrl: webUrl);
        Assert.That(html, Does.Contain("https://mu.example.com"));
        Assert.That(html, Does.Contain("203.0.113.50:44506"));
        Assert.That(html, Does.Contain("id=\"splitEndpoints\""));
    }

    [Test]
    public async Task LoopbackCloudflaredForwardsRealVisitorIpForWebRelayAndRegistration_WhileDirectSpoofingIsIgnoredAsync()
    {
        // 1) Simulated loopback cloudflared peer (127.0.0.1) using Program.cs's exact ForwardedHeadersOptions
        var prevKnownProxies = Environment.GetEnvironmentVariable("HNMO_KNOWN_PROXIES");
        var prevTrustCf = Environment.GetEnvironmentVariable("HNMO_TRUST_CLOUDFLARE");
        Environment.SetEnvironmentVariable("HNMO_KNOWN_PROXIES", null);
        Environment.SetEnvironmentVariable("HNMO_TRUST_CLOUDFLARE", null);
        try
        {
            var portalKeyFile = Path.Combine(this._tempRoot!, "portal.key");
            File.WriteAllText(portalKeyFile, "test-portal-api-key");
            var portalOpts = new PortalOptions
            {
                ApiBaseUrl = "http://127.0.0.1:18095",
                ApiKeyFile = portalKeyFile,
                RegistrationsPerHourPerAddress = 5,
            };
            var visitorLimits = new VisitorLimits(new VisitorLimitOptions { ConnectionsPerAddress = 6, NewConnectionsPerMinute = 30 }, () => true);
            using var upstreamHttp = new HttpClient(new StubHttpHandler(req =>
            {
                if (req.RequestUri!.AbsolutePath.EndsWith("/api/accounts", StringComparison.Ordinal))
                {
                    return new HttpResponseMessage(HttpStatusCode.Created)
                    {
                        Content = new StringContent("""{"id":"acct-1"}""", Encoding.UTF8, "application/json"),
                    };
                }

                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("{}", Encoding.UTF8, "application/json"),
                };
            }));

            await using var loopbackApp = await StartPipelineAppAsync(
                simulateRemoteIp: null,
                portalOpts,
                upstreamHttp,
                visitorLimits).ConfigureAwait(false);
            try
            {
                var baseUri = new Uri(loopbackApp.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First());
                using var client = new HttpClient { BaseAddress = baseUri };

                // Web request IP behind loopback cloudflared
                using (var ipReq = new HttpRequestMessage(HttpMethod.Get, "/test-ip"))
                {
                    ipReq.Headers.Add("X-Forwarded-For", "198.51.100.10");
                    ipReq.Headers.Add("CF-Connecting-IP", "198.51.100.10");
                    var observedIp = await (await client.SendAsync(ipReq).ConfigureAwait(false)).Content.ReadAsStringAsync().ConfigureAwait(false);
                    Assert.That(observedIp, Is.EqualTo("198.51.100.10"));
                }

                // Multi-hop spoofed X-Forwarded-For uses rightmost untrusted hop (ForwardLimit = 1)
                using (var multiHopReq = new HttpRequestMessage(HttpMethod.Get, "/test-ip"))
                {
                    multiHopReq.Headers.Add("X-Forwarded-For", "192.0.2.88, 198.51.100.10");
                    multiHopReq.Headers.Add("CF-Connecting-IP", "198.51.100.10");
                    var observedIp = await (await client.SendAsync(multiHopReq).ConfigureAwait(false)).Content.ReadAsStringAsync().ConfigureAwait(false);
                    Assert.That(observedIp, Is.EqualTo("198.51.100.10"));
                }

                // /relay VisitorLimits (ConnectionsPerAddress = 6): 6 open from 198.51.100.10 ok, 7th rejected 429, while 198.51.100.20 succeeds
                var heldSockets = new List<ClientWebSocket>();
                try
                {
                    var wsBase = new UriBuilder(baseUri) { Scheme = "ws", Path = "/test-relay" }.Uri;
                    for (var i = 0; i < 6; i++)
                    {
                        var ws = new ClientWebSocket();
                        ws.Options.SetRequestHeader("X-Forwarded-For", "198.51.100.10");
                        ws.Options.SetRequestHeader("CF-Connecting-IP", "198.51.100.10");
                        await ws.ConnectAsync(wsBase, CancellationToken.None).ConfigureAwait(false);
                        heldSockets.Add(ws);
                    }

                    using var ws7 = new ClientWebSocket();
                    ws7.Options.SetRequestHeader("X-Forwarded-For", "198.51.100.10");
                    ws7.Options.SetRequestHeader("CF-Connecting-IP", "198.51.100.10");
                    var ex7 = Assert.ThrowsAsync<WebSocketException>(async () => await ws7.ConnectAsync(wsBase, CancellationToken.None).ConfigureAwait(false));
                    Assert.That(ex7!.Message, Does.Contain("429"));

                    using var wsOther = new ClientWebSocket();
                    wsOther.Options.SetRequestHeader("X-Forwarded-For", "198.51.100.20");
                    wsOther.Options.SetRequestHeader("CF-Connecting-IP", "198.51.100.20");
                    await wsOther.ConnectAsync(wsBase, CancellationToken.None).ConfigureAwait(false);
                    Assert.That(wsOther.State, Is.EqualTo(WebSocketState.Open));
                    await wsOther.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "done", CancellationToken.None).ConfigureAwait(false);
                }
                finally
                {
                    foreach (var ws in heldSockets)
                    {
                        ws.Dispose();
                    }
                }

                // Registration Portal limit (RegistrationsPerHourPerAddress = 5): 5 ok, 6th returns 429, while 198.51.100.20 succeeds
                for (var i = 0; i < 5; i++)
                {
                    using var regReq = CreateRegisterRequest($"usr10{i}", "198.51.100.10");
                    using var regResp = await client.SendAsync(regReq).ConfigureAwait(false);
                    Assert.That(regResp.StatusCode, Is.EqualTo(HttpStatusCode.OK), $"reg #{i + 1}");
                }

                using (var reg6Req = CreateRegisterRequest("usr105", "198.51.100.10"))
                using (var reg6Resp = await client.SendAsync(reg6Req).ConfigureAwait(false))
                {
                    Assert.That(reg6Resp.StatusCode, Is.EqualTo(HttpStatusCode.TooManyRequests));
                }

                using (var regOtherReq = CreateRegisterRequest("usr201", "198.51.100.20"))
                using (var regOtherResp = await client.SendAsync(regOtherReq).ConfigureAwait(false))
                {
                    Assert.That(regOtherResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
                }
            }
            finally
            {
                await loopbackApp.StopAsync().ConfigureAwait(false);
            }

            // 2) Direct non-loopback visitor (203.0.113.50) sending fake X-Forwarded-For & CF-Connecting-IP cannot spoof IP or bypass limits
            var directPortalOpts = new PortalOptions
            {
                ApiBaseUrl = "http://127.0.0.1:18095",
                ApiKeyFile = portalKeyFile,
                RegistrationsPerHourPerAddress = 5,
            };
            var directVisitorLimits = new VisitorLimits(new VisitorLimitOptions { ConnectionsPerAddress = 6, NewConnectionsPerMinute = 30 }, () => true);

            await using var directApp = await StartPipelineAppAsync(
                simulateRemoteIp: IPAddress.Parse("203.0.113.50"),
                directPortalOpts,
                upstreamHttp,
                directVisitorLimits).ConfigureAwait(false);
            try
            {
                var baseUri = new Uri(directApp.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First());
                using var client = new HttpClient { BaseAddress = baseUri };

                // Fake headers ignored -> RemoteIpAddress remains 203.0.113.50
                using (var spoofReq = new HttpRequestMessage(HttpMethod.Get, "/test-ip"))
                {
                    spoofReq.Headers.Add("X-Forwarded-For", "198.51.100.99");
                    spoofReq.Headers.Add("CF-Connecting-IP", "198.51.100.99");
                    var observedIp = await (await client.SendAsync(spoofReq).ConfigureAwait(false)).Content.ReadAsStringAsync().ConfigureAwait(false);
                    Assert.That(observedIp, Is.EqualTo("203.0.113.50"));
                }

                // Rotating fake X-Forwarded-For / CF-Connecting-IP cannot bypass Registration limit for 203.0.113.50
                for (var i = 0; i < 5; i++)
                {
                    using var regReq = CreateRegisterRequest($"dir{i}a", $"198.51.100.{100 + i}");
                    using var regResp = await client.SendAsync(regReq).ConfigureAwait(false);
                    Assert.That(regResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
                }

                using (var reg6Spoof = CreateRegisterRequest("dir5a", "198.51.100.250"))
                using (var reg6Resp = await client.SendAsync(reg6Spoof).ConfigureAwait(false))
                {
                    Assert.That(reg6Resp.StatusCode, Is.EqualTo(HttpStatusCode.TooManyRequests));
                }

                // Rotating fake X-Forwarded-For / CF-Connecting-IP cannot bypass /relay VisitorLimits for 203.0.113.50
                var heldDirectSockets = new List<ClientWebSocket>();
                try
                {
                    var wsBase = new UriBuilder(baseUri) { Scheme = "ws", Path = "/test-relay" }.Uri;
                    for (var i = 0; i < 6; i++)
                    {
                        var ws = new ClientWebSocket();
                        ws.Options.SetRequestHeader("X-Forwarded-For", $"198.51.100.{120 + i}");
                        ws.Options.SetRequestHeader("CF-Connecting-IP", $"198.51.100.{120 + i}");
                        await ws.ConnectAsync(wsBase, CancellationToken.None).ConfigureAwait(false);
                        heldDirectSockets.Add(ws);
                    }

                    using var ws7Spoof = new ClientWebSocket();
                    ws7Spoof.Options.SetRequestHeader("X-Forwarded-For", "127.0.0.1");
                    ws7Spoof.Options.SetRequestHeader("CF-Connecting-IP", "127.0.0.1");
                    var ex7 = Assert.ThrowsAsync<WebSocketException>(async () => await ws7Spoof.ConnectAsync(wsBase, CancellationToken.None).ConfigureAwait(false));
                    Assert.That(ex7!.Message, Does.Contain("429"));
                }
                finally
                {
                    foreach (var ws in heldDirectSockets)
                    {
                        ws.Dispose();
                    }
                }
            }
            finally
            {
                await directApp.StopAsync().ConfigureAwait(false);
            }
        }
        finally
        {
            Environment.SetEnvironmentVariable("HNMO_KNOWN_PROXIES", prevKnownProxies);
            Environment.SetEnvironmentVariable("HNMO_TRUST_CLOUDFLARE", prevTrustCf);
        }
    }

    [Test]
    public async Task CloudflareR2Service_And_SignedHubReachability560ebcf_WorkCleanlyAsync()
    {
        var r2Input = "r2-test-" + Guid.NewGuid().ToString("N");
        Assert.That(CloudflareR2SecretStore.SaveSecret(this._saveDir!, r2Input), Is.True);
        Assert.That(CloudflareR2SecretStore.HasSecret(this._saveDir!), Is.True);

        // Verify StripSecretExtensionKeys removes any accidental R2 secret from hnmo-settings.json
        var settingsPath = Path.Combine(this._saveDir!, "hnmo-settings.json");
        await File.WriteAllTextAsync(
            settingsPath,
            $$"""
              {
                "WebPort": 8080,
                "R2Enabled": true,
                "R2AccountId": "acct1234",
                "R2BucketName": "hnmo-assets",
                "R2AccessKeyId": "akid1234",
                "R2PublicBaseUrl": "https://assets.example.com",
                "r2SecretAccessKey": "{{r2Input}}"
              }
              """).ConfigureAwait(false);
        var loaded = HostSettingsStore.LoadOrMigrate(settingsPath, null, null);
        HostSettingsStore.Save(settingsPath, loaded);
        Assert.That(await File.ReadAllTextAsync(settingsPath).ConfigureAwait(false), Does.Not.Contain(r2Input));

        // PutObject + CORS + Public URL probe + bulk asset upload
        var dataDir = Path.Combine(this._tempRoot!, "data");
        Directory.CreateDirectory(Path.Combine(dataDir, "Models"));
        await File.WriteAllBytesAsync(Path.Combine(dataDir, "Models", "hero.bmd"), [1, 2, 3, 4]).ConfigureAwait(false);
        await File.WriteAllTextAsync(Path.Combine(dataDir, "seasons.json"), "{}").ConfigureAwait(false);

        var uploadedKeys = new List<string>();
        var testRes = await CloudflareR2Service.TestConnectionAndCorsAsync(
            loaded,
            this._saveDir!,
            CancellationToken.None,
            () => new StubHttpHandler(req =>
            {
                Assert.That(req.RequestUri!.ToString(), Does.Not.Contain(r2Input));
                if (req.Method == HttpMethod.Put && req.RequestUri.Query.Contains("cors", StringComparison.Ordinal))
                {
                    var xml = req.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
                    Assert.That(xml, Does.Contain("<AllowedMethod>GET</AllowedMethod>"));
                    return new HttpResponseMessage(HttpStatusCode.OK);
                }

                if (req.Method == HttpMethod.Put)
                {
                    Assert.That(req.Headers.Authorization?.Scheme, Is.EqualTo("AWS4-HMAC-SHA256"));
                    return new HttpResponseMessage(HttpStatusCode.OK);
                }

                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{}") };
            })).ConfigureAwait(false);
        Assert.That(testRes.Ok, Is.True);
        Assert.That(testRes.CorsConfigured, Is.True);

        var uploadRes = await CloudflareR2Service.UploadBulkAssetsAsync(
            loaded,
            this._saveDir!,
            dataDir,
            CancellationToken.None,
            () => new StubHttpHandler(req =>
            {
                if (req.Method == HttpMethod.Head)
                {
                    return new HttpResponseMessage(HttpStatusCode.NotFound);
                }

                if (req.Method == HttpMethod.Put)
                {
                    uploadedKeys.Add(req.RequestUri!.AbsolutePath);
                    return new HttpResponseMessage(HttpStatusCode.OK);
                }

                return new HttpResponseMessage(HttpStatusCode.OK);
            })).ConfigureAwait(false);
        Assert.That(uploadRes.Ok, Is.True);
        Assert.That(uploadRes.UploadedCount, Is.EqualTo(1));
        Assert.That(uploadedKeys.Any(k => k.EndsWith("/data/Models/hero.bmd", StringComparison.Ordinal)), Is.True);
        Assert.That(uploadedKeys.Any(k => k.EndsWith("/_hnmo/r2-manifest.json", StringComparison.Ordinal)), Is.True);
        Assert.That(uploadedKeys.Any(k => k.Contains("seasons.json", StringComparison.Ordinal)), Is.False);

        // Signed Hub /api/reachability (560ebcf contract) + GameAddress=public + error statuses + offline
        var oldHub = Environment.GetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName);
        Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, "https://hub.example.test");
        try
        {
            await File.WriteAllTextAsync(
                Path.Combine(this._saveDir!, HubFolderLimits.StateFileName),
                """{"HostAccountLink":{"Payload":"cGF5bG9hZA==","Signature":"c2lnbmF0dXJl","KeyId":"0123456789abcdef"}}""").ConfigureAwait(false);

            var reachSettings = new HostSettings
            {
                WebPort = 8080,
                ConnectServerPort = 44406,
                SeasonSixEnabled = true,
                SeasonNineEnabled = true,
                PublicDomainUrl = "https://play.example.com",
                GameAddress = "public",
            };
            var launcherOpts = new LauncherOptions { WebPort = 8080 };
            string? capturedHubBody = null;
            var okReport = await TunnelEndpoints.CheckInternetFromHubAsync(
                launcherOpts,
                reachSettings,
                this._saveDir!,
                CancellationToken.None,
                () => new StubHttpHandler(req =>
                {
                    Assert.That(req.RequestUri!.AbsolutePath, Is.EqualTo("/api/reachability"));
                    capturedHubBody = req.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent("""{"ok":true,"checkedAt":"2026-12-20T12:30:00Z","machine":"0123456789abcdef","requesterIp":"198.51.100.77","domain":"https://play.example.com","domainMode":"cloudflare","summary":{"total":2,"passed":2,"failed":0},"items":[{"key":"httpsRoot","kind":"https","status":"pass","ok":true,"titleEn":"HTTPS Website","titleVi":"Website HTTPS","detailEn":"200 OK","detailVi":"200 OK"},{"key":"s6_connect","kind":"tcp","realm":"s6","role":"connect","port":44406,"status":"pass","ok":true,"titleEn":"S6 Connect","titleVi":"Kết nối S6","detailEn":"Open","detailVi":"Mở"}]}""", Encoding.UTF8, "application/json"),
                    };
                })).ConfigureAwait(false);

            Assert.That(okReport.AllPassed, Is.True);
            Assert.That(okReport.HubReachable, Is.True);
            Assert.That(okReport.ObservedIp, Is.EqualTo("198.51.100.77"));
            Assert.That(capturedHubBody, Does.Contain("\"probePorts\":true"));
            Assert.That(capturedHubBody, Does.Contain("\"seasons\":[\"s6\",\"s9\"]"));
            Assert.That(capturedHubBody, Does.Contain("\"chatPort\":45980"));
            Assert.That(capturedHubBody, Does.Not.Contain("\"targetIp\""));
            Assert.That(capturedHubBody, Does.Not.Contain("\"adminPort\""));
            Assert.That(capturedHubBody, Does.Not.Contain("\"databasePort\""));

            foreach (var code in new[] { HttpStatusCode.BadRequest, HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden, HttpStatusCode.RequestEntityTooLarge, HttpStatusCode.TooManyRequests, HttpStatusCode.ServiceUnavailable })
            {
                var errReport = await TunnelEndpoints.CheckInternetFromHubAsync(
                    launcherOpts,
                    reachSettings,
                    this._saveDir!,
                    CancellationToken.None,
                    () => new StubHttpHandler(_ => new HttpResponseMessage(code)
                    {
                        Content = new StringContent("""{"error":"err"}""", Encoding.UTF8, "application/json"),
                    })).ConfigureAwait(false);
                Assert.That(errReport.AllPassed, Is.False);
                Assert.That(errReport.HubReachable, Is.True, $"HTTP {(int)code} answered by Hub should mark HubReachable=true.");
                Assert.That(errReport.SummaryVi, Is.Not.Empty);
            }

            foreach (var errCode in new[] { "invalid-port", "invalid-domain", "arbitrary-ports-forbidden", "caller-ip-forbidden", "invalid-requester-ip" })
            {
                var badReqReport = await TunnelEndpoints.CheckInternetFromHubAsync(
                    launcherOpts,
                    reachSettings,
                    this._saveDir!,
                    CancellationToken.None,
                    () => new StubHttpHandler(_ => new HttpResponseMessage(HttpStatusCode.BadRequest)
                    {
                        Content = new StringContent($$"""{"error":"{{errCode}}"}""", Encoding.UTF8, "application/json"),
                    })).ConfigureAwait(false);
                Assert.That(badReqReport.AllPassed, Is.False);
                Assert.That(badReqReport.HubReachable, Is.True);
                Assert.That(badReqReport.SummaryEn, Does.Contain(errCode));
                Assert.That(badReqReport.SummaryVi, Does.Contain(errCode));
            }

            var tooLargeReport = await TunnelEndpoints.CheckInternetFromHubAsync(
                launcherOpts,
                reachSettings,
                this._saveDir!,
                CancellationToken.None,
                () => new StubHttpHandler(_ => new HttpResponseMessage(HttpStatusCode.RequestEntityTooLarge)
                {
                    Content = new StringContent(string.Empty),
                })).ConfigureAwait(false);
            Assert.That(tooLargeReport.HubReachable, Is.True);
            Assert.That(tooLargeReport.SummaryEn, Does.Contain("413"));
            Assert.That(tooLargeReport.SummaryVi, Does.Contain("413"));

            var notLinkedReport = await TunnelEndpoints.CheckInternetFromHubAsync(
                launcherOpts,
                reachSettings,
                this._saveDir!,
                CancellationToken.None,
                () => new StubHttpHandler(_ => new HttpResponseMessage(HttpStatusCode.Unauthorized)
                {
                    Content = new StringContent("""{"error":"not-linked"}""", Encoding.UTF8, "application/json"),
                })).ConfigureAwait(false);
            Assert.That(notLinkedReport.HubReachable, Is.True);
            Assert.That(notLinkedReport.SummaryEn, Does.Contain("not-linked"));
            Assert.That(notLinkedReport.SummaryVi, Does.Contain("not-linked"));

            var offlineReport = await TunnelEndpoints.CheckInternetFromHubAsync(
                launcherOpts,
                reachSettings,
                this._saveDir!,
                CancellationToken.None,
                () => new StubHttpHandler(_ => throw new HttpRequestException("Offline"))).ConfigureAwait(false);
            Assert.That(offlineReport.HubReachable, Is.False);
            Assert.That(offlineReport.SummaryEn, Does.Contain("offline"));

            // Invalid PublicDomainUrl override returns 400 instead of falling back to settings.PublicDomainUrl
            var hostSecret = "host-secret-" + Guid.NewGuid().ToString("N");
            var endpointOpts = new LauncherOptions { WebPort = 8080, HostSetupToken = hostSecret };
            using var endpointTunnel = new CloudflaredTunnelService(
                this._tempRoot!,
                NullLogger.Instance,
                isAutoTunnelAllowed: () => true,
                saveDir: this._saveDir!,
                settingsProvider: () => reachSettings);
            var builder = WebApplication.CreateBuilder();
            builder.Logging.ClearProviders();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.AddRateLimiter(BridgeRateLimiter.Configure);
            await using var app = builder.Build();
            app.UseRateLimiter();
            TunnelEndpoints.Map(
                app,
                endpointOpts,
                endpointTunnel,
                () => reachSettings,
                this._saveDir!,
                hubHttpHandlerFactory: () => new StubHttpHandler(_ => throw new InvalidOperationException("Hub must not be called for invalid override.")));
            await app.StartAsync().ConfigureAwait(false);
            try
            {
                var baseUrl = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
                using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };
                http.DefaultRequestHeaders.Add(HostSetupSecret.HeaderName, hostSecret);
                foreach (var badDomain in new[] { "http://plain.example.com", "https://play.example.com:8443", "https://203.0.113.10", "not a url" })
                {
                    using var resp = await http.PostAsync(
                        "/api/control/domain-tunnel/check-internet",
                        new StringContent(JsonSerializer.Serialize(new { publicDomainUrl = badDomain }), Encoding.UTF8, "application/json")).ConfigureAwait(false);
                    var body = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                    Assert.That(resp.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest), $"{badDomain}: {body}");
                    Assert.That(body, Does.Contain("HTTPS").And.Contain("port").And.Contain("IP"));
                }
            }
            finally
            {
                await app.StopAsync().ConfigureAwait(false);
            }
        }
        finally
        {
            Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, oldHub);
        }
    }

    private static HttpRequestMessage CreateRegisterRequest(string loginName, string forwardedIp)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, "/portal/register");
        req.Headers.Add("X-Forwarded-For", forwardedIp);
        req.Headers.Add("CF-Connecting-IP", forwardedIp);
        req.Content = new StringContent(
            JsonSerializer.Serialize(new { loginName, password = "Password123!" }),
            Encoding.UTF8,
            "application/json");
        return req;
    }

    private async Task<WebApplication> StartPipelineAppAsync(
        IPAddress? simulateRemoteIp,
        PortalOptions portalOpts,
        HttpClient upstreamHttp,
        VisitorLimits visitorLimits)
    {
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddRateLimiter(BridgeRateLimiter.Configure);
        var app = builder.Build();
        if (simulateRemoteIp is not null)
        {
            app.Use(async (ctx, next) =>
            {
                ctx.Connection.RemoteIpAddress = simulateRemoteIp;
                await next(ctx).ConfigureAwait(false);
            });
        }

        app.UseForwardedHeaders(TunnelEndpoints.BuildForwardedHeadersOptions(app.Configuration));
        app.UseWebSockets();
        app.UseRateLimiter();
        app.MapGet("/test-ip", (HttpContext ctx) => Results.Text(ctx.Connection.RemoteIpAddress?.ToString() ?? "none", "text/plain")).RequireRateLimiting("website-read");
        app.Map("/test-relay", async ctx =>
        {
            if (!ctx.WebSockets.IsWebSocketRequest)
            {
                ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
                return;
            }

            using var place = visitorLimits.TryOpen(ctx.Connection.RemoteIpAddress);
            if (place is null)
            {
                ctx.Response.StatusCode = StatusCodes.Status429TooManyRequests;
                return;
            }

            using var socket = await ctx.WebSockets.AcceptWebSocketAsync().ConfigureAwait(false);
            var buf = new byte[64];
            try
            {
                while (socket.State == WebSocketState.Open && !ctx.RequestAborted.IsCancellationRequested)
                {
                    var res = await socket.ReceiveAsync(buf, ctx.RequestAborted).ConfigureAwait(false);
                    if (res.MessageType == WebSocketMessageType.Close)
                    {
                        break;
                    }
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (WebSocketException)
            {
            }
        }).RequireRateLimiting("relay-upgrade");

        Portal.Map(app, new Portal(portalOpts, this._tempRoot!, upstreamHttp, NullLogger<Portal>.Instance), authPolicy: "auth-strict");
        await app.StartAsync().ConfigureAwait(false);
        return app;
    }

    private static string CompileStubExe(string rootDir, string fileName, string sourceCode)
    {
        var srcPath = Path.Combine(rootDir, Path.GetFileNameWithoutExtension(fileName) + "-" + Guid.NewGuid().ToString("N")[..6] + ".cs");
        var exePath = Path.Combine(rootDir, fileName);
        File.WriteAllText(srcPath, sourceCode);
        var csc = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            "Microsoft.NET",
            "Framework64",
            "v4.0.30319",
            "csc.exe");
        if (!OperatingSystem.IsWindows() || !File.Exists(csc))
        {
            Assert.Ignore("Windows csc.exe is required for stub exe test.");
        }

        var psi = new ProcessStartInfo(csc)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        psi.ArgumentList.Add("/nologo");
        psi.ArgumentList.Add($"/out:{exePath}");
        psi.ArgumentList.Add(srcPath);
        using var p = Process.Start(psi)!;
        var stdout = p.StandardOutput.ReadToEnd();
        var stderr = p.StandardError.ReadToEnd();
        p.WaitForExit(30_000);
        Assert.That(p.ExitCode, Is.EqualTo(0), $"csc failed: {stdout}\n{stderr}");
        return exePath;
    }

    private sealed class RecordingLogger : ILogger
    {
        public List<string> Messages { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            lock (this.Messages)
            {
                this.Messages.Add(formatter(state, exception));
            }
        }
    }

    private sealed class StubHttpHandler(Func<HttpRequestMessage, HttpResponseMessage> handler) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(handler(request));
    }
}
