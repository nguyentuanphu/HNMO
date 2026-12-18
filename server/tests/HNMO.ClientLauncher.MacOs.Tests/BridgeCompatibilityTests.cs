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
              "description": "Balanced MU Online realms across S6.3, S9, Arena, and Classic 0.97d",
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
            Assert.That(server.Tagline, Is.EqualTo("Balanced MU Online realms across S6.3, S9, Arena, and Classic 0.97d"));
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
        var plan = await ClientHostUpdater.FetchAndPlanAsync(_tempDir, manifestUrl, http);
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
        Assert.That(requestedPaths, Does.Contain("/api/client-update/public-key.pem"));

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
        var genPlan = await ClientHostUpdater.FetchAndPlanAsync(genRoot, "https://live.hnmo.example/api/client-update/generations/g42/manifest.json", genHttp);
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
            await ClientHostUpdater.FetchAndPlanAsync(_tempDir, manifestUrl, tamperedHttp));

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
            await ClientHostUpdater.FetchAndPlanAsync(_tempDir, manifestUrl, wrongKeyHttp));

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
            await ClientHostUpdater.FetchAndPlanAsync(_tempDir, manifestUrl, mismatchedKeyIdHttp, requireSignature: true));

        // Missing detached signature with requireSignature: true must throw InvalidOperationException.
        using var missingSigHttp = new HttpClient(new StubHttpHandler(req => req.RequestUri!.AbsolutePath switch
        {
            "/api/client-update/manifest.json" => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(manifestBytes) },
            _ => new HttpResponseMessage(HttpStatusCode.NotFound),
        }));
        Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await ClientHostUpdater.FetchAndPlanAsync(_tempDir, manifestUrl, missingSigHttp, requireSignature: true));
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
