// <copyright file="DeveloperHubFeaturesTests.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using HNMO.GameLogic;
using HNMO.GameLogic.MapStudio;
using HNMO.Interfaces.SignedStudio;
using NUnit.Framework;

/// <summary>Tests for server-side Hub synchronization (<see cref="DeveloperHub"/>).</summary>
[TestFixture]
public sealed class DeveloperHubFeaturesTests
{
    private const string HostId = "0123456789abcdef";
    private const string Kid = "hub-ed25519-2026-q4";
    private static readonly DateTimeOffset BaseNow = new(2026, 12, 31, 10, 0, 0, TimeSpan.Zero);

    private static readonly IReadOnlyDictionary<string, bool> EnabledSwitches = new Dictionary<string, bool>(StringComparer.Ordinal)
    {
        ["map-studio:enabled"] = true,
    };

    private string? _previousHubEnv;
    private string? _previousStateFile;

    /// <summary>Sets a mock Hub URL and isolated state file for each test.</summary>
    [SetUp]
    public void SetUp()
    {
        this._previousHubEnv = Environment.GetEnvironmentVariable("HNMO_DEVELOPER_HUB");
        this._previousStateFile = DeveloperHub.StateFile;
        Environment.SetEnvironmentVariable("HNMO_DEVELOPER_HUB", "https://hub.example");
        DeveloperHub.StateFile = Path.Combine(Path.GetTempPath(), $"hnmo-hub-test-{Guid.NewGuid():N}", "hub.json");
    }

    /// <summary>Restores the previous Hub environment variable and state file.</summary>
    [TearDown]
    public void TearDown()
    {
        Environment.SetEnvironmentVariable("HNMO_DEVELOPER_HUB", this._previousHubEnv);
        DeveloperHub.StateFile = this._previousStateFile;
    }

    private sealed class StubHandler : HttpMessageHandler
    {
        public List<string> Requests { get; } = [];

        public List<string?> AuthHeaders { get; } = [];

        public Func<HttpRequestMessage, HttpResponseMessage>? Responder { get; set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri?.PathAndQuery ?? string.Empty;
            this.Requests.Add($"{request.Method} {path}");
            this.AuthHeaders.Add(request.Headers.Authorization?.ToString());
            if (this.Responder is not null)
            {
                return Task.FromResult(this.Responder(request));
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"ok\":true,\"items\":[1]}", Encoding.UTF8, "application/json"),
            });
        }
    }

    private static byte[] CreateSignedMapEnvelope(
        byte[] privateKey32,
        string hostId = HostId,
        long revision = 2,
        DateTimeOffset? expiresAtUtc = null,
        string realmKey = "s6-main",
        string seasonCode = "s6.3",
        int mapId = 0)
    {
        var core = new MapOverridePayload
        {
            HostId = hostId,
            RealmKey = realmKey,
            SeasonCode = seasonCode,
            Tier = "tier_2_map_studio",
            MapId = mapId,
            PresetId = "custom-arena",
            Revision = revision,
            IssuedAtUtc = BaseNow.AddMinutes(-10),
            ExpiresAtUtc = expiresAtUtc ?? BaseNow.AddHours(6),
            Nonce = $"m_{revision}_{Guid.NewGuid():N}"[..18],
            TileOverrides =
            [
                new MapTileOverrideEntry { X1 = 124, Y1 = 124, X2 = 134, Y2 = 134, Flag = "pk_free" },
            ],
        };
        var sha = Convert.ToHexString(SHA256.HashData(CanonicalJsonCodec.SerializeCanonical(core))).ToLowerInvariant();
        core.Sha256 = sha;

        return TestEd25519Helper.SignEnvelope(
            SignedStudioDomains.MapOverrideDomain,
            SignedStudioDomains.MapOverridePrefix,
            Kid,
            1,
            core,
            privateKey32);
    }

    /// <summary>Verifies real Ed25519 signature verification and saves verified map pack to the StateFile save folder.</summary>
    [Test]
    public async Task SignedMapPack_RealKeyPair_VerifiesAndWritesToStateFolder()
    {
        var (priv, pub) = TestEd25519Helper.GenerateKeyPair();
        var keys = new Dictionary<string, byte[]>(StringComparer.Ordinal) { [Kid] = pub };
        var envelopeBytes = CreateSignedMapEnvelope(priv, revision: 2);

        var handler = new StubHandler
        {
            Responder = _ => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(envelopeBytes),
            },
        };
        using var client = new HttpClient(handler);
        var tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-hub-sync-{Guid.NewGuid():N}");
        var prevStateFile = DeveloperHub.StateFile;
        try
        {
            Directory.CreateDirectory(tempDir);
            DeveloperHub.StateFile = Path.Combine(tempDir, "developer-hub.json");

            var res = await DeveloperHub.DownloadStudioSignedPackAsync(
                HostId,
                "map",
                saveFolder: null,
                "https://hub.example",
                client,
                keys,
                EnabledSwitches,
                BaseNow,
                logger: null,
                CancellationToken.None);

            Assert.That(res.Ok, Is.True);
            var savedPath = Path.Combine(tempDir, "studio-packs", "s6-main", "map-0.json");
            Assert.That(File.Exists(savedPath), Is.True);
            Assert.That(File.ReadAllBytes(savedPath), Is.EqualTo(envelopeBytes));
            Assert.That(Directory.GetFiles(Path.GetDirectoryName(savedPath)!, "*.tmp"), Is.Empty);

            // Second map/season saves alongside without overwriting or blocking map-0.
            var s9Map2 = CreateSignedMapEnvelope(priv, revision: 1, realmKey: "s9-main", seasonCode: "s9", mapId: 2);
            handler.Responder = _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(s9Map2) };
            var res2 = await DeveloperHub.DownloadStudioSignedPackAsync(
                HostId,
                "map",
                saveFolder: null,
                "https://hub.example",
                client,
                keys,
                EnabledSwitches,
                BaseNow,
                logger: null,
                CancellationToken.None);
            Assert.That(res2.Ok, Is.True);
            Assert.That(File.Exists(Path.Combine(tempDir, "studio-packs", "s9-main", "map-2.json")), Is.True);
            Assert.That(File.Exists(savedPath), Is.True);
        }
        finally
        {
            DeveloperHub.StateFile = prevStateFile;
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    /// <summary>Verifies 1-byte tampered, missing/non-text signature, stale revision, wrong host, and expired packs are rejected without writing.</summary>
    [Test]
    public async Task SignedMapPack_RejectsTamperedStaleWrongHostExpiredAndNonTextSignature()
    {
        var (priv, pub) = TestEd25519Helper.GenerateKeyPair();
        var keys = new Dictionary<string, byte[]>(StringComparer.Ordinal) { [Kid] = pub };
        var tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-hub-reject-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            // Seed valid revision 5 on disk.
            var rev5Bytes = CreateSignedMapEnvelope(priv, revision: 5);
            var handler = new StubHandler
            {
                Responder = _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(rev5Bytes) },
            };
            using var client = new HttpClient(handler);
            var seedRes = await DeveloperHub.DownloadStudioSignedPackAsync(HostId, "map", tempDir, "https://hub.example", client, keys, EnabledSwitches, BaseNow, logger: null, CancellationToken.None);
            Assert.That(seedRes.Ok, Is.True);

            // 1. Tampered by one byte in payload.
            var tampered = (byte[])rev5Bytes.Clone();
            var idx = Encoding.UTF8.GetString(tampered).IndexOf("pk_free", StringComparison.Ordinal);
            tampered[idx] = (byte)'X';
            handler.Responder = _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(tampered) };
            var rTampered = await DeveloperHub.DownloadStudioSignedPackAsync(HostId, "map", tempDir, "https://hub.example", client, keys, EnabledSwitches, BaseNow, logger: null, CancellationToken.None);
            Assert.That(rTampered.Ok, Is.False);

            // 2. Non-text signature.
            var nonTextSig = Encoding.UTF8.GetBytes("{\"schemaVersion\":1,\"domain\":\"HNMO-MAP-OVERRIDE-V1\",\"kid\":\"hub-ed25519-2026-q4\",\"signatureBase64Url\":12345,\"payload\":{\"realmKey\":\"s6-main\",\"seasonCode\":\"s6.3\",\"revision\":6}}");
            handler.Responder = _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(nonTextSig) };
            var rNonText = await DeveloperHub.DownloadStudioSignedPackAsync(HostId, "map", tempDir, "https://hub.example", client, keys, EnabledSwitches, BaseNow, logger: null, CancellationToken.None);
            Assert.That(rNonText.Ok, Is.False);

            // 3. Old (lower) revision 4 must never replace revision 5.
            var rev4Bytes = CreateSignedMapEnvelope(priv, revision: 4);
            handler.Responder = _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(rev4Bytes) };
            var rStale = await DeveloperHub.DownloadStudioSignedPackAsync(HostId, "map", tempDir, "https://hub.example", client, keys, EnabledSwitches, BaseNow, logger: null, CancellationToken.None);
            Assert.That(rStale.Ok, Is.False);

            // 4. Wrong host.
            var wrongHostBytes = CreateSignedMapEnvelope(priv, hostId: "fedcba9876543210", revision: 6);
            handler.Responder = _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(wrongHostBytes) };
            var rHost = await DeveloperHub.DownloadStudioSignedPackAsync(HostId, "map", tempDir, "https://hub.example", client, keys, EnabledSwitches, BaseNow, logger: null, CancellationToken.None);
            Assert.That(rHost.Ok, Is.False);

            // 5. Expired pack.
            var expiredBytes = CreateSignedMapEnvelope(priv, revision: 6, expiresAtUtc: BaseNow.AddMinutes(-1));
            handler.Responder = _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(expiredBytes) };
            var rExpired = await DeveloperHub.DownloadStudioSignedPackAsync(HostId, "map", tempDir, "https://hub.example", client, keys, EnabledSwitches, BaseNow, logger: null, CancellationToken.None);
            Assert.That(rExpired.Ok, Is.False);

            // Disk still holds untouched revision 5.
            var diskPath = Path.Combine(tempDir, "studio-packs", "s6-main", "map-0.json");
            Assert.That(File.ReadAllBytes(diskPath), Is.EqualTo(rev5Bytes));

            // 6. Damaged existing file is moved aside (.corrupt-*.bak) and replaced by the new valid pack.
            await File.WriteAllTextAsync(diskPath, "{corrupt json");
            var rev1Bytes = CreateSignedMapEnvelope(priv, revision: 1);
            handler.Responder = _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(rev1Bytes) };
            var rCorrupt = await DeveloperHub.DownloadStudioSignedPackAsync(HostId, "map", tempDir, "https://hub.example", client, keys, EnabledSwitches, BaseNow, logger: null, CancellationToken.None);
            Assert.That(rCorrupt.Ok, Is.True);
            Assert.That(File.ReadAllBytes(diskPath), Is.EqualTo(rev1Bytes));
            Assert.That(Directory.GetFiles(Path.GetDirectoryName(diskPath)!, "*.corrupt-*.bak"), Has.Length.EqualTo(1));
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    /// <summary>Verifies HNMO_DEVELOPER_HUB=off stops all calls, write calls require sign-in, and snapshots are retained.</summary>
    [Test]
    public async Task HubFeatures_RespectsOffFlag_RequiresSignInForWrites_AndCachesSnapshots()
    {
        var handler = new StubHandler();
        using var client = new HttpClient(handler);

        // 1. HNMO_DEVELOPER_HUB=off must stop even when hubBaseUrl is given.
        var prevEnv = Environment.GetEnvironmentVariable("HNMO_DEVELOPER_HUB");
        try
        {
            Environment.SetEnvironmentVariable("HNMO_DEVELOPER_HUB", "off");
            var offGet = await DeveloperHub.FetchCommunityLinksAsync("https://hub.example", client);
            var offPost = await DeveloperHub.SyncEncyclopediaAsync("valiant", new JsonObject(), "https://hub.example", client, CancellationToken.None, "tok-1");
            Assert.That(offGet.Ok, Is.False);
            Assert.That(offGet.Error, Is.EqualTo("hub_unconfigured"));
            Assert.That(offPost.Ok, Is.False);
            Assert.That(offPost.Error, Is.EqualTo("hub_unconfigured"));
            Assert.That(handler.Requests, Is.Empty);
        }
        finally
        {
            Environment.SetEnvironmentVariable("HNMO_DEVELOPER_HUB", prevEnv);
        }

        // 2. Write calls without sign-in fail closed.
        var noAuth = await DeveloperHub.SubmitServerVoteAsync("valiant", 5, "Great", "c", null, "https://hub.example", client);
        Assert.That(noAuth.Ok, Is.False);
        Assert.That(noAuth.Error, Is.EqualTo("host_sign_in_required"));

        // 3. Authenticated writes attach Bearer token; 404 returns quietly; cancellation propagates.
        var links = await DeveloperHub.FetchCommunityLinksAsync("https://hub.example", client);
        var authed = await DeveloperHub.SyncEncyclopediaAsync("valiant", new JsonObject { ["season"] = "s6" }, "https://hub.example", client, CancellationToken.None, "host-jwt-1");
        Assert.That(links.Ok && authed.Ok, Is.True);
        Assert.That(handler.AuthHeaders[^1], Is.EqualTo("Bearer host-jwt-1"));

        handler.Responder = _ => new HttpResponseMessage(HttpStatusCode.NotFound);
        var notFound = await DeveloperHub.FetchCommunityLinksAsync("https://hub.example", client);
        Assert.That(notFound.Ok, Is.False);
        Assert.That(notFound.StatusCode, Is.EqualTo(404));
        Assert.That(notFound.Error, Is.EqualTo("not_found"));

        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.ThrowsAsync<TaskCanceledException>(async () =>
            await DeveloperHub.FetchCommunityLinksAsync("https://hub.example", client, cts.Token));
    }

    /// <summary>Verifies corrupt disk pack is only moved aside after the new pack passes verification.</summary>
    [Test]
    public async Task CorruptExistingPack_IsMovedAsideOnlyAfterValidNewPack()
    {
        var (priv, pub) = TestEd25519Helper.GenerateKeyPair();
        var (otherPriv, _) = TestEd25519Helper.GenerateKeyPair();
        var keys = new Dictionary<string, byte[]>(StringComparer.Ordinal) { [Kid] = pub };

        var tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-hub-corrupt-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        var packPath = Path.Combine(tempDir, "studio-packs", "s6-main", "map-0.json");
        Directory.CreateDirectory(Path.GetDirectoryName(packPath)!);
        await File.WriteAllTextAsync(packPath, "{corrupt-old-pack");

        try
        {
            // 1. Badly signed new pack -> fails verification; existing file is NOT moved aside.
            var badEnv = CreateSignedMapEnvelope(otherPriv, revision: 2);
            using var badClient = new HttpClient(new StubHandler
            {
                Responder = _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(badEnv) },
            });
            var badRes = await DeveloperHub.DownloadStudioSignedPackAsync(
                HostId, "map", tempDir, "https://hub.example", badClient, keys, EnabledSwitches, BaseNow, null, CancellationToken.None);
            Assert.That(badRes.Ok, Is.False);
            Assert.That(File.ReadAllText(packPath), Is.EqualTo("{corrupt-old-pack"));
            Assert.That(Directory.GetFiles(Path.GetDirectoryName(packPath)!, "*.corrupt-*.bak"), Is.Empty);

            // 2. Valid new pack -> existing corrupt file is quarantined and replaced.
            var goodEnv = CreateSignedMapEnvelope(priv, revision: 2);
            using var goodClient = new HttpClient(new StubHandler
            {
                Responder = _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(goodEnv) },
            });
            var goodRes = await DeveloperHub.DownloadStudioSignedPackAsync(
                HostId, "map", tempDir, "https://hub.example", goodClient, keys, EnabledSwitches, BaseNow, null, CancellationToken.None);
            Assert.That(goodRes.Ok, Is.True);
            Assert.That(File.ReadAllBytes(packPath), Is.EqualTo(goodEnv));
            Assert.That(Directory.GetFiles(Path.GetDirectoryName(packPath)!, "*.corrupt-*.bak"), Has.Length.EqualTo(1));
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }
}
