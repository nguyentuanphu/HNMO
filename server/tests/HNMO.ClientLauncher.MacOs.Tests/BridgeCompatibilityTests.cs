// <copyright file="BridgeCompatibilityTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.MacOs.Tests;

using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using HNMO.ClientLauncher.Core;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.OpenSsl;
using Org.BouncyCastle.Security;

[TestFixture]
public sealed class BridgeCompatibilityTests
{
    private string _tempDir = string.Empty;

    [SetUp]
    public void SetUp()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "hnmo-mac-bridge-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    [TearDown]
    public void TearDown()
    {
        try
        {
            if (Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, recursive: true);
            }
        }
        catch (IOException)
        {
        }
    }

    [Test]
    public async Task LauncherInfo_LiveWebsiteControllerSchema_ParsesAllFourSeasonsNewsAndLinksAsync()
    {
        const string liveLauncherInfoJson = """
            {
              "serverId": "0123456789abcdef",
              "name": "Lorencia Origin",
              "description": "Balanced HNMO realms across S6.3, S9, Arena, and Classic 0.97d",
              "news": [
                "Maintenance completed cleanly",
                "Castle Siege Sunday at 20:00"
              ],
              "logoUrl": "/assets/logo.png",
              "status": "online",
              "maintenanceNote": "",
              "playersOnline": 42,
              "version": "1.0.8",
              "connectPort": 44416,
              "seasons": [
                { "id": "s6", "name": "Season 6.3", "port": 44416, "online": true },
                { "id": "s9", "name": "Season 9", "port": 44516, "online": true },
                { "id": "arena", "name": "Arena", "port": 44616, "online": false },
                { "id": "classic", "name": "Classic 0.97d", "port": 44716, "online": true }
              ],
              "webPlayUrl": "/account.html#play"
            }
            """;

        using var http = new HttpClient(new StubHttpHandler(req =>
        {
            if (req.RequestUri!.AbsolutePath == "/api/website/launcher-info")
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(liveLauncherInfoJson, Encoding.UTF8, "application/json"),
                };
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }));

        var server = new SavedServerEntry
        {
            Name = "Initial",
            Host = "127.0.0.1",
            Port = 44406,
            WebsiteUrl = "https://live.hnmo.example",
            SelectedSeason = "arena",
        };

        var refreshed = await ServerCatalog.RefreshLauncherInfoAsync(server, http);
        Assert.That(refreshed, Is.True);
        Assert.Multiple(() =>
        {
            Assert.That(server.ServerId, Is.EqualTo("0123456789abcdef"));
            Assert.That(server.Name, Is.EqualTo("Lorencia Origin"));
            Assert.That(server.Port, Is.EqualTo(44416));
            Assert.That(server.Tagline, Is.EqualTo("Balanced HNMO realms across S6.3, S9, Arena, and Classic 0.97d"));
            Assert.That(server.WebPlayUrl, Is.EqualTo("https://live.hnmo.example/account.html#play"));
            Assert.That(server.LogoUrl, Is.EqualTo("https://live.hnmo.example/assets/logo.png"));
            Assert.That(server.Seasons.Select(s => s.Key).ToArray(), Is.EqualTo(new[] { "s6", "s9", "arena", "classic" }));
            Assert.That(server.Seasons.Select(s => s.Port).ToArray(), Is.EqualTo(new[] { 44416, 44516, 44616, 44716 }));
            Assert.That(server.Seasons.Select(s => s.IsPlayable).ToArray(), Is.EqualTo(new[] { true, true, false, true }));
            Assert.That(server.Seasons[2].Status, Is.EqualTo("offline"));
            Assert.That(server.Notices.Select(n => n.Title).ToArray(), Is.EqualTo(new[] { "Maintenance completed cleanly", "Castle Siege Sunday at 20:00" }));
        });

        Assert.Multiple(() =>
        {
            Assert.That(
                ServerCatalog.BuildPlayInBrowserUrl(server, "arena"),
                Is.EqualTo("https://live.hnmo.example/account.html?season=arena#play"));
            Assert.That(
                ServerCatalog.BuildPlayInBrowserUrl(server, "classic"),
                Is.EqualTo("https://live.hnmo.example/account.html?season=classic#play"));
            Assert.That(
                ServerCatalog.BuildWebSignInUrl(server),
                Is.EqualTo("https://live.hnmo.example/account.html?from=launcher&season=arena"));
        });

        server.WebPlayUrl = "https://live.hnmo.example/custom-play?mode=web#frame";
        Assert.That(
            ServerCatalog.BuildPlayInBrowserUrl(server, "s9"),
            Is.EqualTo("https://live.hnmo.example/custom-play?mode=web&season=s9#frame"));
    }

    [Test]
    public async Task ClientHostUpdater_LiveBridgeDetachedSigAndRelativeFiles_VerifiesAndAppliesUpdateAsync()
    {
        var (priv, pubPem) = CreateEd25519Pair();
        var (otherPriv, otherPub) = CreateEd25519Pair();

        var payload = Encoding.UTF8.GetBytes("LIVE-BRIDGE-HNMO-PAK-V2");
        var payloadSha = Convert.ToHexString(SHA256.HashData(payload));

        var manifestJson = JsonSerializer.Serialize(
            new
            {
                version = "1.0.9",
                minVersion = "1.0.8",
                forceUpdate = true,
                brandName = "Lorencia Origin",
                publishedUtc = "2026-12-18T12:00:00.0000000+00:00",
                files = new[]
                {
                    new
                    {
                        path = "Data/hnmo.pak",
                        sha256 = payloadSha,
                        size = (long)payload.Length,
                    },
                },
                generationId = "20261218T120000Z-abc",
            },
            new JsonSerializerOptions { WriteIndented = true });
        var manifestBytes = new UTF8Encoding(false).GetBytes(manifestJson);
        var validSigBytes = BuildBridgeDetachedSig(manifestBytes, priv, pubPem);

        var requestedPaths = new List<string>();
        using var http = new HttpClient(new StubHttpHandler(req =>
        {
            var path = req.RequestUri!.AbsolutePath;
            requestedPaths.Add(path);
            return path switch
            {
                "/api/client-update/manifest.json" => new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent(manifestBytes),
                },
                "/api/client-update/manifest.json.sig" => new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent(validSigBytes),
                },
                "/api/client-update/public-key.pem" => new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent(pubPem),
                },
                "/api/client-update/files/Data/hnmo.pak" => new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent(payload),
                },
                _ => new HttpResponseMessage(HttpStatusCode.NotFound),
            };
        }));

        var server = new SavedServerEntry
        {
            Name = "Lorencia",
            Host = "127.0.0.1",
            Port = 44406,
            WebsiteUrl = "https://live.hnmo.example",
        };

        var manifestUrl = ClientHostUpdater.BuildManifestUrl(server)!;
        Assert.ThrowsAsync<InvalidOperationException>(async () => await ClientHostUpdater.FetchAndPlanAsync(_tempDir, manifestUrl, http, server: server, pinDirectory: _tempDir), "The key isn't part of the game client.");
        server.ClientUpdatePublicKeyPem = Encoding.UTF8.GetString(pubPem);
        var plan = await ClientHostUpdater.FetchAndPlanAsync(_tempDir, manifestUrl, http, server: server, pinDirectory: _tempDir);
        Assert.Multiple(() =>
        {
            Assert.That(plan.TargetVersion, Is.EqualTo("1.0.9"));
            Assert.That(plan.GenerationId, Is.EqualTo("20261218T120000Z-abc"));
            Assert.That(plan.FilesToUpdate.Count, Is.EqualTo(1));
            Assert.That(plan.FilesToUpdate[0].RelativePath, Is.EqualTo("Data/hnmo.pak"));
            Assert.That(plan.FilesToUpdate[0].Url, Is.EqualTo("https://live.hnmo.example/api/client-update/files/Data/hnmo.pak"));
        });

        var applied = await ClientHostUpdater.ApplyAndResealAsync(_tempDir, plan, http);
        Assert.That(applied, Is.True);
        Assert.That(await File.ReadAllBytesAsync(Path.Combine(_tempDir, "Data", "hnmo.pak")), Is.EqualTo(payload));
        Assert.That(PakRepairAndUpdater.ReadInstalledClientVersion(_tempDir), Is.EqualTo("1.0.9"));
        Assert.That(requestedPaths, Does.Contain("/api/client-update/manifest.json.sig"));
        Assert.That(requestedPaths, Does.Not.Contain("/api/client-update/public-key.pem"));

        // Generation-pinned manifest URL also derives generation-scoped files/ cleanly.
        using var genHttp = new HttpClient(new StubHttpHandler(req => req.RequestUri!.AbsolutePath switch
        {
            "/api/client-update/generations/g42/manifest.json" => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(manifestBytes) },
            "/api/client-update/generations/g42/manifest.json.sig" => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(validSigBytes) },
            "/api/client-update/public-key.pem" => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(pubPem) },
            _ => new HttpResponseMessage(HttpStatusCode.NotFound),
        }));
        var genRoot = Path.Combine(_tempDir, "gen-client");
        Directory.CreateDirectory(genRoot);
        var genPlan = await ClientHostUpdater.FetchAndPlanAsync(
            genRoot,
            "https://live.hnmo.example/api/client-update/generations/g42/manifest.json",
            genHttp,
            server: server,
            pinDirectory: Path.Combine(_tempDir, "gen-pins"));
        Assert.That(genPlan.FilesToUpdate[0].Url, Is.EqualTo("https://live.hnmo.example/api/client-update/generations/g42/files/Data/hnmo.pak"));

        // Tampered manifest body must fail detached signature check.
        var tamperedBytes = Encoding.UTF8.GetBytes(manifestJson.Replace("1.0.9", "1.0.99", StringComparison.Ordinal));
        using var tamperedHttp = new HttpClient(new StubHttpHandler(req => req.RequestUri!.AbsolutePath switch
        {
            "/api/client-update/manifest.json" => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(tamperedBytes) },
            "/api/client-update/manifest.json.sig" => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(validSigBytes) },
            "/api/client-update/public-key.pem" => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(pubPem) },
            _ => new HttpResponseMessage(HttpStatusCode.NotFound),
        }));
        Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await ClientHostUpdater.FetchAndPlanAsync(_tempDir, manifestUrl, tamperedHttp, pinDirectory: _tempDir));

        // Signature from a mismatched private key must be rejected.
        var wrongKeySig = BuildBridgeDetachedSig(manifestBytes, otherPriv, pubPem);
        using var wrongKeyHttp = new HttpClient(new StubHttpHandler(req => req.RequestUri!.AbsolutePath switch
        {
            "/api/client-update/manifest.json" => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(manifestBytes) },
            "/api/client-update/manifest.json.sig" => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(wrongKeySig) },
            "/api/client-update/public-key.pem" => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(pubPem) },
            _ => new HttpResponseMessage(HttpStatusCode.NotFound),
        }));
        Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await ClientHostUpdater.FetchAndPlanAsync(_tempDir, manifestUrl, wrongKeyHttp, pinDirectory: _tempDir));

        // Mismatched keyId paired with other key must be rejected even if otherPriv signs the manifest.
        var mismatchedKeyIdSig = BuildBridgeDetachedSig(manifestBytes, otherPriv, otherPub);
        using var mismatchedKeyIdHttp = new HttpClient(new StubHttpHandler(req => req.RequestUri!.AbsolutePath switch
        {
            "/api/client-update/manifest.json" => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(manifestBytes) },
            "/api/client-update/manifest.json.sig" => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(mismatchedKeyIdSig) },
            "/api/client-update/public-key.pem" => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(pubPem) },
            _ => new HttpResponseMessage(HttpStatusCode.NotFound),
        }));
        Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await ClientHostUpdater.FetchAndPlanAsync(_tempDir, manifestUrl, mismatchedKeyIdHttp, requireSignature: true, pinDirectory: _tempDir));

        // Missing detached signature with requireSignature: true must throw InvalidOperationException.
        using var missingSigHttp = new HttpClient(new StubHttpHandler(req => req.RequestUri!.AbsolutePath switch
        {
            "/api/client-update/manifest.json" => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(manifestBytes) },
            _ => new HttpResponseMessage(HttpStatusCode.NotFound),
        }));
        Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await ClientHostUpdater.FetchAndPlanAsync(_tempDir, manifestUrl, missingSigHttp, requireSignature: true, pinDirectory: _tempDir));
    }

    [Test]
    public async Task RedeemDesktopTicketAsync_SendsBridgePortalPayloadAndParsesGameTicketAsync()
    {
        string? capturedBody = null;
        string? capturedPath = null;

        using var http = new HttpClient(new StubHttpHandler(req =>
        {
            capturedPath = req.RequestUri!.AbsolutePath;
            capturedBody = req.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    """
                    {
                      "ok": true,
                      "loginName": "knight",
                      "serverId": "srv-1",
                      "season": "classic",
                      "gameTicket": "game-ticket-888",
                      "expiresInSeconds": 120
                    }
                    """,
                    Encoding.UTF8,
                    "application/json"),
            };
        }));

        var server = new SavedServerEntry
        {
            ServerId = "srv-1",
            Name = "Lorencia",
            Host = "live.hnmo.example",
            Port = 44406,
            SelectedSeason = "classic",
            WebsiteUrl = "https://live.hnmo.example",
        };

        var redeemed = await ServerCatalog.RedeemDesktopTicketAsync(server, "knight", "web-tok-555", http);
        Assert.That(redeemed, Is.EqualTo(("knight", "game-ticket-888")));
        Assert.That(capturedPath, Is.EqualTo("/portal/desktop-ticket/redeem"));
        Assert.That(capturedBody, Is.Not.Null);

        using var sentDoc = JsonDocument.Parse(capturedBody!);
        var root = sentDoc.RootElement;
        Assert.Multiple(() =>
        {
            Assert.That(root.GetProperty("loginName").GetString(), Is.EqualTo("knight"));
            Assert.That(root.GetProperty("ticket").GetString(), Is.EqualTo("web-tok-555"));
            Assert.That(root.GetProperty("serverId").GetString(), Is.EqualTo("srv-1"));
            Assert.That(root.GetProperty("season").GetString(), Is.EqualTo("classic"));
        });

        // Empty ServerId falls back to "default" in the Bridge payload.
        server.ServerId = string.Empty;
        capturedBody = null;
        var defaultServerIdRedeemed = await ServerCatalog.RedeemDesktopTicketAsync(server, "knight", "web-tok-555", http);
        Assert.That(defaultServerIdRedeemed, Is.EqualTo(("knight", "game-ticket-888")));
        using var defaultDoc = JsonDocument.Parse(capturedBody!);
        Assert.That(defaultDoc.RootElement.GetProperty("serverId").GetString(), Is.EqualTo("default"));

        // When bridge returns 401/rejected, method returns null cleanly.
        using var errHttp = new HttpClient(new StubHttpHandler(_ => new HttpResponseMessage(HttpStatusCode.Unauthorized)
        {
            Content = new StringContent("""{"error":"expired"}""", Encoding.UTF8, "application/json"),
        }));
        var rejected = await ServerCatalog.RedeemDesktopTicketAsync(server, "knight", "bad-tok", errHttp);
        Assert.That(rejected, Is.Null);
    }

    [Test]
    public void FetchAndPlanAsync_OfficialOrigins_NeverFetchRemotePublicKeyAndFailClosed()
    {
        var (roguePriv, roguePubPem) = CreateEd25519Pair();
        var payload = "OFFICIAL-FAKE-PAK"u8.ToArray();
        var payloadSha = Convert.ToHexString(SHA256.HashData(payload)).ToLowerInvariant();

        var manifestJson = JsonSerializer.Serialize(new
        {
            schemaVersion = 1,
            version = "1.0.99",
            generationId = "rogue-gen",
            files = new[]
            {
                new
                {
                    path = "Data/hnmo.pak",
                    sha256 = payloadSha,
                    size = (long)payload.Length,
                },
            },
        });
        var manifestBytes = new UTF8Encoding(false).GetBytes(manifestJson);
        var rogueSig = BuildBridgeDetachedSig(manifestBytes, roguePriv, roguePubPem);

        var officialOrigins = new[]
        {
            "https://hnmo.au",
            "https://download.hnmo.au",
            "https://hnmobug.netlify.app",
            "https://preview--hnmobug.netlify.app",
        };

        // Even with a rogue file in Data/trusted-host-keys/*.pem, official origins ignore dir pins & TOFU.
        var roguePinDir = ClientUpdateKeyPinStore.GetDistributionKeysDirectory(_tempDir);
        Directory.CreateDirectory(roguePinDir);
        File.WriteAllBytes(Path.Combine(roguePinDir, "rogue.pem"), roguePubPem);

        foreach (var origin in officialOrigins)
        {
            var requestedPaths = new System.Collections.Generic.List<string>();
            using var http = new HttpClient(new StubHttpHandler(req =>
            {
                requestedPaths.Add(req.RequestUri!.AbsolutePath);
                return req.RequestUri.AbsolutePath switch
                {
                    "/api/client-update/manifest.json" => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(manifestBytes) },
                    "/api/client-update/manifest.json.sig" => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(rogueSig) },
                    "/api/client-update/public-key.pem" => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(roguePubPem) },
                    _ => new HttpResponseMessage(HttpStatusCode.NotFound),
                };
            }));

            Assert.ThrowsAsync<InvalidOperationException>(
                async () => await ClientHostUpdater.FetchAndPlanAsync(
                    _tempDir,
                    $"{origin}/api/client-update/manifest.json",
                    http,
                    pinDirectory: _tempDir),
                $"Official origin {origin} must fail closed against non-embedded keys.");
            Assert.That(
                requestedPaths,
                Does.Not.Contain("/api/client-update/public-key.pem"),
                $"Official origin {origin} must never fetch remote public-key.pem.");
        }
    }

    [Test]
    public async Task FetchAndPlanAsync_AndPlanUpdateAsync_EnforceHttpsOrLoopbackTransportAsync()
    {
        var (priv, pubPem) = CreateEd25519Pair();
        var payload = "HTTP-TRANSPORT-CHECK"u8.ToArray();
        var payloadSha = Convert.ToHexString(SHA256.HashData(payload)).ToLowerInvariant();
        var manifestJson = JsonSerializer.Serialize(new
        {
            schemaVersion = 1,
            version = "1.0.9",
            generationId = "g-http",
            files = new[]
            {
                new
                {
                    path = "Data/hnmo.pak",
                    sha256 = payloadSha,
                    size = (long)payload.Length,
                },
            },
        });
        var manifestBytes = new UTF8Encoding(false).GetBytes(manifestJson);
        var sigBytes = BuildBridgeDetachedSig(manifestBytes, priv, pubPem);

        var networkAttempted = false;
        using var noCallHttp = new HttpClient(new StubHttpHandler(_ =>
        {
            networkAttempted = true;
            return new HttpResponseMessage(HttpStatusCode.OK);
        }));

        Assert.ThrowsAsync<UntrustedUpdateUrlException>(async () =>
            await ClientHostUpdater.FetchAndPlanAsync(_tempDir, "http://live.hnmo.example/api/client-update/manifest.json", noCallHttp, pinDirectory: _tempDir));
        Assert.ThrowsAsync<UntrustedUpdateUrlException>(async () =>
            await ClientHostUpdater.FetchAndPlanAsync(_tempDir, "http://hnmo.au/api/client-update/manifest.json", noCallHttp, pinDirectory: _tempDir));
        Assert.That(networkAttempted, Is.False);

        // Non-loopback http:// download URL inside manifest must be rejected by PlanUpdateAsync.
        var evilUrlManifest = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new
        {
            schemaVersion = 1,
            version = "1.0.9",
            files = new[]
            {
                new
                {
                    path = "Data/hnmo.pak",
                    sha256 = payloadSha,
                    size = (long)payload.Length,
                    url = "http://cdn.evil.example/Data/hnmo.pak",
                },
            },
        }));
        var evilUrlSig = BuildBridgeDetachedSig(evilUrlManifest, priv, pubPem);
        Assert.ThrowsAsync<UntrustedUpdateUrlException>(async () =>
            await PakRepairAndUpdater.PlanUpdateAsync(
                _tempDir,
                evilUrlManifest,
                requireSignature: true,
                publicKeyPem: pubPem,
                detachedSignatureBytes: evilUrlSig));

        // Loopback http:// remains supported for local dev / self-hosted testing.
        using var loopbackHttp = new HttpClient(new StubHttpHandler(req => req.RequestUri!.AbsolutePath switch
        {
            "/api/client-update/manifest.json" => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(manifestBytes) },
            "/api/client-update/manifest.json.sig" => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(sigBytes) },
            "/api/client-update/public-key.pem" => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(pubPem) },
            _ => new HttpResponseMessage(HttpStatusCode.NotFound),
        }));
        var loopbackPlan = await ClientHostUpdater.FetchAndPlanAsync(_tempDir, "http://127.0.0.1:18080/api/client-update/manifest.json", loopbackHttp, server: new SavedServerEntry { Name = "Local", Host = "127.0.0.1", Port = 44406, ClientUpdatePublicKeyPem = Encoding.UTF8.GetString(pubPem) }, pinDirectory: _tempDir);
        Assert.That(loopbackPlan.FilesToUpdate[0].Url, Is.EqualTo("http://127.0.0.1:18080/api/client-update/files/Data/hnmo.pak"));
    }

    [Test]
    public async Task FetchAndPlanAsync_ThirdPartyHost_TrustsOnlyTheKeyOfTheClientPackageAsync()
    {
        var (privA, pubA) = CreateEd25519Pair();
        var (privB, pubB) = CreateEd25519Pair();
        ClientUpdateKeyPinStore.TryValidatePublicKeyPem(pubA, out _, out var keyIdA);
        ClientUpdateKeyPinStore.TryValidatePublicKeyPem(pubB, out _, out var keyIdB);

        var payload = "TOFU-PINNED-PAK"u8.ToArray();
        var payloadSha = Convert.ToHexString(SHA256.HashData(payload)).ToLowerInvariant();

        byte[] BuildManifest(string version) => new UTF8Encoding(false).GetBytes(JsonSerializer.Serialize(new
        {
            schemaVersion = 1,
            version,
            generationId = "gen-" + version,
            files = new[]
            {
                new
                {
                    path = "Data/hnmo.pak",
                    sha256 = payloadSha,
                    size = (long)payload.Length,
                },
            },
        }));

        const string manifestUrl = "https://guild-tofu.example/api/client-update/manifest.json";
        var expectedPinFile = Path.Combine(_tempDir, "trusted-host-keys.json");
        Assert.That(
            ClientUpdateKeyPinStore.GetPinFilePath(),
            Is.EqualTo(Path.Combine(HostProfileLoader.GetUserDataDirectory(), "trusted-host-keys.json")));
        Assert.That(
            ClientUpdateKeyPinStore.NormalizeOriginKey(new Uri(manifestUrl)),
            Is.EqualTo("https://guild-tofu.example:443"));

        // Invalid signature during first visit MUST verify-before-pin (nothing persisted).
        var manifestV0 = BuildManifest("1.0.8");
        var badSigV0 = BuildBridgeDetachedSig(manifestV0, privB, pubA);
        using var httpBadFirst = new HttpClient(new StubHttpHandler(req => req.RequestUri!.AbsolutePath switch
        {
            "/api/client-update/manifest.json" => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(manifestV0) },
            "/api/client-update/manifest.json.sig" => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(badSigV0) },
            "/api/client-update/public-key.pem" => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(pubA) },
            _ => new HttpResponseMessage(HttpStatusCode.NotFound),
        }));
        Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await ClientHostUpdater.FetchAndPlanAsync(_tempDir, manifestUrl, httpBadFirst, pinDirectory: _tempDir));
        Assert.That(File.Exists(expectedPinFile), Is.False);

        // 1. A right signature with a key which only the server offers is refused, also when an earlier version stored that key.
        // The key of the client package counts and is pinned in trusted-host-keys.json.
        var manifestV1 = BuildManifest("1.0.9");
        var sigV1 = BuildBridgeDetachedSig(manifestV1, privA, pubA);
        using var httpFirst = new HttpClient(new StubHttpHandler(req => req.RequestUri!.AbsolutePath switch
        {
            "/api/client-update/manifest.json" => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(manifestV1) },
            "/api/client-update/manifest.json.sig" => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(sigV1) },
            "/api/client-update/public-key.pem" => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(pubA) },
            _ => new HttpResponseMessage(HttpStatusCode.NotFound),
        }));
        var strangerEx = Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await ClientHostUpdater.FetchAndPlanAsync(_tempDir, manifestUrl, httpFirst, pinDirectory: _tempDir));
        Assert.That(strangerEx!.Message, Does.Contain(keyIdA).And.Contain("client package"));
        Assert.That(File.Exists(expectedPinFile), Is.False);
        ClientUpdateKeyPinStore.SavePinIfAbsent(new Uri(manifestUrl), pubA, source: "tofu", pinDirectory: _tempDir);
        Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await ClientHostUpdater.FetchAndPlanAsync(_tempDir, manifestUrl, httpFirst, pinDirectory: _tempDir));

        var packaged = new SavedServerEntry { Name = "Guild", Host = "guild-tofu.example", Port = 44406, ClientUpdatePublicKeyPem = Encoding.UTF8.GetString(pubA) };
        var firstPlan = await ClientHostUpdater.FetchAndPlanAsync(_tempDir, manifestUrl, httpFirst, server: packaged, pinDirectory: _tempDir);
        Assert.That(firstPlan.TargetVersion, Is.EqualTo("1.0.9"));
        Assert.That(File.Exists(expectedPinFile), Is.True);

        using (var storeDoc = JsonDocument.Parse(await File.ReadAllTextAsync(expectedPinFile)))
        {
            Assert.That(storeDoc.RootElement.GetProperty("schemaVersion").GetInt32(), Is.EqualTo(1));
            var hostEntry = storeDoc.RootElement.GetProperty("hosts").GetProperty("https://guild-tofu.example:443");
            Assert.Multiple(() =>
            {
                Assert.That(hostEntry.GetProperty("keyId").GetString(), Is.EqualTo(keyIdA));
                Assert.That(hostEntry.GetProperty("publicKeyPem").GetString(), Does.Contain("BEGIN PUBLIC KEY"));
                Assert.That(hostEntry.GetProperty("source").GetString(), Is.EqualTo("server-profile"));
                Assert.That(hostEntry.TryGetProperty("firstSeenUtc", out _), Is.True);
                Assert.That(hostEntry.TryGetProperty("lastVerifiedUtc", out _), Is.True);
            });
        }

        // 2. Subsequent update signed by pinned Key A still verifies without touching network public-key.pem.
        var manifestV2 = BuildManifest("1.0.10");
        var sigV2 = BuildBridgeDetachedSig(manifestV2, privA, pubA);
        var touchedNetworkKey = false;
        using var httpSecond = new HttpClient(new StubHttpHandler(req =>
        {
            if (req.RequestUri!.AbsolutePath == "/api/client-update/public-key.pem")
            {
                touchedNetworkKey = true;
            }

            return req.RequestUri.AbsolutePath switch
            {
                "/api/client-update/manifest.json" => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(manifestV2) },
                "/api/client-update/manifest.json.sig" => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(sigV2) },
                _ => new HttpResponseMessage(HttpStatusCode.InternalServerError),
            };
        }));
        var secondPlan = await ClientHostUpdater.FetchAndPlanAsync(_tempDir, manifestUrl, httpSecond, pinDirectory: _tempDir);
        Assert.That(secondPlan.TargetVersion, Is.EqualTo("1.0.10"));
        Assert.That(touchedNetworkKey, Is.False);

        // 3. Silent key rotation to Key B (both .sig and public-key.pem swapped) MUST fail closed with keyIds + path.
        var manifestV3 = BuildManifest("1.0.11");
        var sigV3Rogue = BuildBridgeDetachedSig(manifestV3, privB, pubB);
        using var httpRotated = new HttpClient(new StubHttpHandler(req => req.RequestUri!.AbsolutePath switch
        {
            "/api/client-update/manifest.json" => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(manifestV3) },
            "/api/client-update/manifest.json.sig" => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(sigV3Rogue) },
            "/api/client-update/public-key.pem" => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(pubB) },
            _ => new HttpResponseMessage(HttpStatusCode.NotFound),
        }));
        var mismatchEx = Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await ClientHostUpdater.FetchAndPlanAsync(_tempDir, manifestUrl, httpRotated, pinDirectory: _tempDir));
        Assert.Multiple(() =>
        {
            Assert.That(mismatchEx!.Message, Does.Contain(keyIdA));
            Assert.That(mismatchEx.Message, Does.Contain(keyIdB));
            Assert.That(mismatchEx.Message, Does.Contain("trusted-host-keys.json"));
        });
    }

    [Test]
    public async Task FetchAndPlanAsync_DistributionKeyDirectoryPins_VerifyBeforeNetworkAndFailClosedAsync()
    {
        var (privA, pubA) = CreateEd25519Pair();
        var (privB, pubB) = CreateEd25519Pair();
        ClientUpdateKeyPinStore.TryValidatePublicKeyPem(pubA, out _, out var keyIdA);
        ClientUpdateKeyPinStore.TryValidatePublicKeyPem(pubB, out _, out var keyIdB);

        var payload = "DIST-PIN-PAK"u8.ToArray();
        var payloadSha = Convert.ToHexString(SHA256.HashData(payload)).ToLowerInvariant();
        var manifestBytes = new UTF8Encoding(false).GetBytes(JsonSerializer.Serialize(new
        {
            schemaVersion = 1,
            version = "1.0.9",
            generationId = "g-dist",
            files = new[]
            {
                new
                {
                    path = "Data/hnmo.pak",
                    sha256 = payloadSha,
                    size = (long)payload.Length,
                },
            },
        }));
        var sigA = BuildBridgeDetachedSig(manifestBytes, privA, pubA);
        var sigB = BuildBridgeDetachedSig(manifestBytes, privB, pubB);

        var dirPins = ClientUpdateKeyPinStore.GetDistributionKeysDirectory(_tempDir);
        Directory.CreateDirectory(dirPins);
        await File.WriteAllBytesAsync(Path.Combine(dirPins, "guild.pem"), pubA);

        var touchedNetworkKey = false;
        using var okHttp = new HttpClient(new StubHttpHandler(req =>
        {
            if (req.RequestUri!.AbsolutePath == "/api/client-update/public-key.pem")
            {
                touchedNetworkKey = true;
            }

            return req.RequestUri.AbsolutePath switch
            {
                "/api/client-update/manifest.json" => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(manifestBytes) },
                "/api/client-update/manifest.json.sig" => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(sigA) },
                _ => new HttpResponseMessage(HttpStatusCode.NotFound),
            };
        }));

        var pinDir = Path.Combine(_tempDir, "user-data");
        var plan = await ClientHostUpdater.FetchAndPlanAsync(
            _tempDir,
            "https://dist-host.example/api/client-update/manifest.json",
            okHttp,
            pinDirectory: pinDir);
        Assert.That(plan.TargetVersion, Is.EqualTo("1.0.9"));
        Assert.That(touchedNetworkKey, Is.False);
        Assert.That(File.Exists(ClientUpdateKeyPinStore.GetPinFilePath(pinDir)), Is.False);

        using var badHttp = new HttpClient(new StubHttpHandler(req => req.RequestUri!.AbsolutePath switch
        {
            "/api/client-update/manifest.json" => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(manifestBytes) },
            "/api/client-update/manifest.json.sig" => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(sigB) },
            "/api/client-update/public-key.pem" => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(pubB) },
            _ => new HttpResponseMessage(HttpStatusCode.NotFound),
        }));
        var distMismatchEx = Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await ClientHostUpdater.FetchAndPlanAsync(
                _tempDir,
                "https://dist-host.example/api/client-update/manifest.json",
                badHttp,
                pinDirectory: pinDir));
        Assert.Multiple(() =>
        {
            Assert.That(distMismatchEx!.Message, Does.Contain(keyIdA));
            Assert.That(distMismatchEx.Message, Does.Contain(keyIdB));
            Assert.That(distMismatchEx.Message, Does.Contain("trusted-host-keys"));
        });
    }

    [Test]
    public async Task FetchAndPlanAsync_ConfiguredPinDirectoryLauncherInfoAndHostProfile_EnforceImmutableKeyPinsAsync()
    {
        var (privA, pubA) = CreateEd25519Pair();
        var (privB, pubB) = CreateEd25519Pair();
        var pemA = Encoding.UTF8.GetString(pubA);
        var pemB = Encoding.UTF8.GetString(pubB);

        var payload = "PINNED-SERVER-PAK"u8.ToArray();
        var payloadSha = Convert.ToHexString(SHA256.HashData(payload)).ToLowerInvariant();
        var manifestBytes = new UTF8Encoding(false).GetBytes(JsonSerializer.Serialize(new
        {
            schemaVersion = 1,
            version = "1.0.9",
            generationId = "g-pin",
            files = new[]
            {
                new
                {
                    path = "Data/hnmo.pak",
                    sha256 = payloadSha,
                    size = (long)payload.Length,
                },
            },
        }));
        var sigA = BuildBridgeDetachedSig(manifestBytes, privA, pubA);
        var sigB = BuildBridgeDetachedSig(manifestBytes, privB, pubB);

        var pinDir = Path.Combine(_tempDir, "user-data");
        Directory.CreateDirectory(pinDir);

        // 1. RefreshLauncherInfoAsync never takes a key from the server.
        var infoCallCount = 0;
        using var discoveryHttp = new HttpClient(new StubHttpHandler(req =>
        {
            if (req.RequestUri!.AbsolutePath == "/api/website/launcher-info")
            {
                infoCallCount++;
                var advertisedPem = infoCallCount == 1 ? pemA : pemB;
                var infoJson = JsonSerializer.Serialize(new
                {
                    serverId = "srv-pinned",
                    name = "Pinned Guild",
                    clientUpdatePublicKeyPem = advertisedPem,
                });
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(infoJson, Encoding.UTF8, "application/json"),
                };
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }));

        var server = new SavedServerEntry
        {
            ServerId = "srv-pinned",
            Name = "Pinned Guild",
            Host = "127.0.0.1",
            Port = 44406,
            WebsiteUrl = "https://pinned-host.example",
        };
        Assert.That(await ServerCatalog.RefreshLauncherInfoAsync(server, discoveryHttp), Is.True);
        Assert.That(server.ClientUpdatePublicKeyPem, Is.Null);
        server.ClientUpdatePublicKeyPem = pemA;

        Assert.That(await ServerCatalog.RefreshLauncherInfoAsync(server, discoveryHttp), Is.True);
        Assert.That(server.ClientUpdatePublicKeyPem, Is.EqualTo(pemA));

        // 2. Explicit server.ClientUpdatePublicKeyPem skips remote public-key.pem fetch cleanly.
        var fetchedPublicKeyEndpoint = false;
        using var pinnedUpdateHttp = new HttpClient(new StubHttpHandler(req =>
        {
            if (req.RequestUri!.AbsolutePath == "/api/client-update/public-key.pem")
            {
                fetchedPublicKeyEndpoint = true;
            }

            return req.RequestUri.AbsolutePath switch
            {
                "/api/client-update/manifest.json" => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(manifestBytes) },
                "/api/client-update/manifest.json.sig" => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(sigA) },
                _ => new HttpResponseMessage(HttpStatusCode.NotFound),
            };
        }));

        var manifestUrl = ClientHostUpdater.BuildManifestUrl(server)!;
        var pinnedPlan = await ClientHostUpdater.FetchAndPlanAsync(
            _tempDir,
            manifestUrl,
            pinnedUpdateHttp,
            server: server,
            pinDirectory: pinDir);
        Assert.That(pinnedPlan.TargetVersion, Is.EqualTo("1.0.9"));
        Assert.That(fetchedPublicKeyEndpoint, Is.False);
        Assert.That(File.Exists(ClientUpdateKeyPinStore.GetPinFilePath(pinDir)), Is.True);

        // 3. Signature by rogue Key B fails closed even if public-key.pem serves pubB.
        using var rogueUpdateHttp = new HttpClient(new StubHttpHandler(req => req.RequestUri!.AbsolutePath switch
        {
            "/api/client-update/manifest.json" => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(manifestBytes) },
            "/api/client-update/manifest.json.sig" => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(sigB) },
            "/api/client-update/public-key.pem" => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(pubB) },
            _ => new HttpResponseMessage(HttpStatusCode.NotFound),
        }));
        Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await ClientHostUpdater.FetchAndPlanAsync(_tempDir, manifestUrl, rogueUpdateHttp, server: server, pinDirectory: pinDir));

        // 4. Corrupted pin store file must fail closed (never reset and accept a rogue key).
        var pinFilePath = ClientUpdateKeyPinStore.GetPinFilePath(pinDir);
        await File.WriteAllTextAsync(pinFilePath, "{corrupt-json");
        Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await ClientHostUpdater.FetchAndPlanAsync(_tempDir, manifestUrl, rogueUpdateHttp, server: new SavedServerEntry
            {
                ServerId = "srv-pinned",
                Host = "127.0.0.1",
                Port = 44406,
                WebsiteUrl = "https://pinned-host.example",
            }, pinDirectory: pinDir));

        // 5. hnmo-server.json cleanly carries valid clientUpdatePublicKeyPem and rejects malformed PEM.
        var validProfilePath = Path.Combine(_tempDir, "hnmo-server.json");
        await File.WriteAllTextAsync(validProfilePath, JsonSerializer.Serialize(new
        {
            schemaVersion = 1,
            host = "play.guild.example",
            port = 44406,
            displayName = "Guild Server",
            websiteUrl = "https://guild.example",
            clientUpdatePublicKeyPem = pemA,
        }));
        var loadedProfile = HostProfileLoader.LoadFromFile(validProfilePath);
        Assert.That(loadedProfile.Status, Is.EqualTo(HostProfileStatus.Loaded));
        Assert.That(loadedProfile.Profile!.ClientUpdatePublicKeyPem, Is.Not.Null.And.Contains("BEGIN PUBLIC KEY"));

        await File.WriteAllTextAsync(validProfilePath, JsonSerializer.Serialize(new
        {
            schemaVersion = 1,
            host = "play.guild.example",
            port = 44406,
            displayName = "Guild Server",
            clientUpdatePublicKeyPem = "not-a-valid-pem",
        }));
        var badProfile = HostProfileLoader.LoadFromFile(validProfilePath);
        Assert.That(badProfile.Status, Is.EqualTo(HostProfileStatus.Invalid));
    }

    private static (Ed25519PrivateKeyParameters Private, byte[] PublicPem) CreateEd25519Pair()
    {
        var gen = new Ed25519KeyPairGenerator();
        gen.Init(new Ed25519KeyGenerationParameters(new SecureRandom()));
        var kp = gen.GenerateKeyPair();
        using var sw = new StringWriter();
        new PemWriter(sw).WriteObject(kp.Public);
        return ((Ed25519PrivateKeyParameters)kp.Private, Encoding.UTF8.GetBytes(sw.ToString().Replace("\r\n", "\n")));
    }

    private static byte[] BuildBridgeDetachedSig(byte[] manifestBytes, Ed25519PrivateKeyParameters priv, byte[] pubPem)
    {
        var pemText = Encoding.ASCII.GetString(pubPem);
        var b64Body = string.Concat(pemText.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0 && !l.StartsWith("-----", StringComparison.Ordinal)));
        var keyId = Convert.ToHexString(SHA256.HashData(Convert.FromBase64String(b64Body))).ToLowerInvariant()[..16];

        var signer = new Ed25519Signer();
        signer.Init(true, priv);
        signer.BlockUpdate(manifestBytes, 0, manifestBytes.Length);
        var sig = signer.GenerateSignature();

        var json = JsonSerializer.Serialize(new
        {
            schemaVersion = 1,
            algorithm = "Ed25519",
            keyId,
            signature = Convert.ToBase64String(sig),
        });
        return new UTF8Encoding(false).GetBytes(json);
    }

    private sealed class StubHttpHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(responder(request));
    }
}
