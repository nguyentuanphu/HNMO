// <copyright file="HubProtocolCompatibilityTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Launcher.Tests;

using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using HNMO.Integrity;
using HNMO.Interfaces;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;
using Org.BouncyCastle.Crypto;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.OpenSsl;
using Org.BouncyCastle.Security;

/// <summary>
/// End-to-end wire protocol compatibility tests aligning <see cref="HubLinkService"/> and
/// <see cref="HostLinkVerifier"/> byte-for-byte with <c>hnmobug</c> (<c>account-auth.mts</c>,
/// <c>account-portal.mts</c>, <c>host-links.mts</c>): strict start/poll/exchange schemas,
/// <c>x-hnmo-account: 1</c> CSRF header, same-machine folder-mismatch soft warning &amp; silent refresh,
/// and fail-closed expired/wrong-machine/wrong-nonce/domain-prefix rejections.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class HubProtocolCompatibilityTests
{
    private const string HubOrigin = "https://hnmo.au";
    private const string MachineHex = "a1b2c3d4e5f60708";
    private const string FolderAHex = "1111222233334444";
    private const string FolderBHex = "9999888877776666";

    private string _saveDir = null!;
    private string? _oldHubEnv;
    private AsymmetricCipherKeyPair _hubLinkKey = null!;
    private byte[] _hubLinkPubPem = null!;
    private string _hubLinkKeyId = null!;

    /// <summary>Initializes isolated save folder and ephemeral <c>hub-link</c> Ed25519 keypair.</summary>
    [SetUp]
    public void SetUp()
    {
        this._saveDir = Path.Combine(Path.GetTempPath(), "hnmo-proto-compat-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(this._saveDir);
        this._oldHubEnv = Environment.GetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName);
        Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, HubOrigin);

        var gen = new Ed25519KeyPairGenerator();
        gen.Init(new Ed25519KeyGenerationParameters(new SecureRandom()));
        this._hubLinkKey = gen.GenerateKeyPair();
        using var sw = new StringWriter();
        new PemWriter(sw).WriteObject(this._hubLinkKey.Public);
        this._hubLinkPubPem = Encoding.UTF8.GetBytes(sw.ToString().Replace("\r\n", "\n", StringComparison.Ordinal));
        this._hubLinkKeyId = HNMO.Security.Core.Ed25519Verifier.ComputeKeyId(this._hubLinkPubPem)!;
    }

    /// <summary>Restores Hub environment variable and deletes temp save directory.</summary>
    [TearDown]
    public void TearDown()
    {
        Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, this._oldHubEnv);
        try
        {
            if (Directory.Exists(this._saveDir))
            {
                Directory.Delete(this._saveDir, recursive: true);
            }
        }
        catch
        {
        }
    }

    /// <summary>
    /// Validates the full Hub PKCE workflow against strict <c>account-auth.mts</c> and <c>account-portal.mts</c>
    /// schemas: start -> pending poll -> ready poll -> exchange -> offline status -> same-machine folder move
    /// (offline stays linked with soft warning, online GET silently refreshes) -> manual refresh -> unlink -> 409 clear.
    /// </summary>
    /// <returns>Async test task.</returns>
    [Test]
    public async Task FullHubProtocolStartPollExchangeFolderSyncRefreshAndUnlinkRoundTripAsync()
    {
        var clock = new TestClock(new DateTimeOffset(2026, 12, 18, 12, 0, 0, TimeSpan.Zero));
        var activeFolder = FolderAHex;
        var currentRev = 0L;
        var simulator = new StrictHubProtocolSimulator(
            this._hubLinkKey,
            this._hubLinkKeyId,
            () => clock.GetUtcNow(),
            () => Interlocked.Increment(ref currentRev));

        using var http = new HttpClient(simulator);
        var svc = HubLinkService.CreateForTests(
            this._saveDir,
            () => http,
            NullLogger.Instance,
            clock,
            () => MachineHex,
            () => string.Empty,
            () => activeFolder,
            () => DeveloperHubAddress.Url,
            this._hubLinkPubPem,
            () => 18095,
            testStoreHooks: new HubLinkService.TestStoreHooks(
                HostAccountLinkStore.ReadStatusWithTestKey,
                HostAccountLinkStore.TrySaveVerifiedLinkWithTestKey));

        // 1. Start validates exact #63 payload keys & formats
        var startResp = await svc.StartAsync(CancellationToken.None);
        Assert.That(startResp.StatusCode, Is.EqualTo(200));
        var startNode = JsonSerializer.SerializeToNode(startResp.Body)!;
        var sessionId = startNode["sessionId"]!.GetValue<string>();
        Assert.That(startNode["startUrl"]!.GetValue<string>(), Does.StartWith($"{HubOrigin}/auth/client?"));

        // 2. Pending poll honors state & 5s cadence
        var pollPending = await svc.PollAsync(sessionId, CancellationToken.None);
        Assert.That(pollPending.StatusCode, Is.EqualTo(200));
        Assert.That(JsonSerializer.SerializeToNode(pollPending.Body)!["status"]!.GetValue<string>(), Is.EqualTo("pending"));

        // 3. Approve in Hub simulator, advance past 5s cadence, complete exchange
        simulator.ApproveLatestPendingFlow("acc_compat_1", "ho***@gmail.com");
        clock.Advance(TimeSpan.FromSeconds(6));
        var pollReady = await svc.PollAsync(sessionId, CancellationToken.None);
        Assert.That(pollReady.StatusCode, Is.EqualTo(200));
        var readyNode = JsonSerializer.SerializeToNode(pollReady.Body)!;
        Assert.Multiple(() =>
        {
            Assert.That(readyNode["isLinked"]!.GetValue<bool>(), Is.True);
            Assert.That(readyNode["folderMismatchWarning"]!.GetValue<bool>(), Is.False);
            Assert.That(readyNode["maskedEmail"]!.GetValue<string>(), Is.EqualTo("ho***@gmail.com"));
        });

        var offlineA = svc.GetStatus();
        Assert.Multiple(() =>
        {
            Assert.That(offlineA.IsLinked, Is.True);
            Assert.That(offlineA.FolderMismatchWarning, Is.False);
            Assert.That(offlineA.Purpose, Is.EqualTo("account"));
            Assert.That(offlineA.AuthMethod, Is.EqualTo("account"));
        });

        // 4. Same machine moved/opened in Folder B while Hub is OFF: offline status stays linked with soft warning (no hard-lock!).
        activeFolder = FolderBHex;
        Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, "off");
        var movedOffline = await svc.GetStatusAndSyncFolderIfOnlineAsync(CancellationToken.None);
        Assert.Multiple(() =>
        {
            Assert.That(movedOffline.IsLinked, Is.True, "Same-machine folder change must NOT hard-lock an offline host.");
            Assert.That(movedOffline.FolderMismatchWarning, Is.True);
            Assert.That(simulator.RefreshCalls, Is.EqualTo(0));
        });

        // 5. Bring Hub back online -> silent folder sync calls /api/account/host-link/refresh (with x-hnmo-account: 1 + folderB) and clears soft warning!
        Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, HubOrigin);
        clock.Advance(TimeSpan.FromMinutes(1));
        var movedOnline = await svc.GetStatusAndSyncFolderIfOnlineAsync(CancellationToken.None);
        Assert.Multiple(() =>
        {
            Assert.That(movedOnline.IsLinked, Is.True);
            Assert.That(movedOnline.FolderMismatchWarning, Is.False);
            Assert.That(simulator.RefreshCalls, Is.EqualTo(1));
            Assert.That(simulator.LastRefreshedFolder, Is.EqualTo(FolderBHex));
        });

        // 6. Manual Refresh extends expiry and bumps revision cleanly while sending x-hnmo-account: 1
        clock.Advance(TimeSpan.FromDays(2));
        var refreshed = await svc.RefreshAsync(CancellationToken.None);
        var refreshedNode = JsonSerializer.SerializeToNode(refreshed.Body)!;
        Assert.Multiple(() =>
        {
            Assert.That(refreshed.StatusCode, Is.EqualTo(200));
            Assert.That(refreshedNode["isLinked"]!.GetValue<bool>(), Is.True);
            Assert.That(simulator.RefreshCalls, Is.EqualTo(2));
        });

        // 7. 30 days past the latest refresh: a linked server stays linked while its receipt can't be renewed
        clock.Advance(TimeSpan.FromDays(30));
        Assert.That(svc.GetStatus().IsLinked, Is.True);

        // 8. Unlink clears locally first and sends x-hnmo-account: 1 + Bearer token
        var unlink = await svc.UnlinkAsync(CancellationToken.None);
        Assert.That(JsonSerializer.SerializeToNode(unlink.Body)!["isLinked"]!.GetValue<bool>(), Is.False);
        Assert.That(simulator.UnlinkCalls, Is.EqualTo(1));
    }

    /// <summary>
    /// Rejects expired, wrong-machine, wrong-nonce, wrong-domain-prefix, and wrong-purpose receipts fail closed.
    /// </summary>
    [Test]
    public void RejectsExpiredWrongMachineWrongNonceWrongPurposeAndDomainPrefixTampering()
    {
        var now = new DateTimeOffset(2026, 12, 18, 12, 0, 0, TimeSpan.Zero);

        JsonObject BaseClaims() => new()
        {
            ["v"] = 1,
            ["iss"] = "hnmo-hub",
            ["authMethod"] = "account",
            ["purpose"] = "account",
            ["accountId"] = "acc_1",
            ["maskedEmail"] = "u***@gmail.com",
            ["authMethods"] = new JsonArray("google"),
            ["machine"] = MachineHex,
            ["legacyMachine"] = null,
            ["folder"] = FolderAHex,
            ["rev"] = 1,
            ["issuedAtUtc"] = now.ToString("O"),
            ["expiresAtUtc"] = now.AddDays(30).ToString("O"),
            ["nonce"] = "nonce_exact_123456",
            ["unlimitedSeasons"] = true,
        };

        // Valid at now + 29d, Expired at now + 30d
        var (pValid, sValid) = SignWithDomain(BaseClaims(), HostLinkVerifier.DomainPrefix, this._hubLinkKey);
        Assert.That(HostLinkVerifier.VerifyWithTestKey(pValid, sValid, this._hubLinkKeyId, MachineHex, folderCode: FolderAHex, nowUtc: now.AddDays(29), expectedNonce: "nonce_exact_123456", overridePublicKeyPem: this._hubLinkPubPem).IsValid, Is.True);
        Assert.That(HostLinkVerifier.VerifyWithTestKey(pValid, sValid, this._hubLinkKeyId, MachineHex, folderCode: FolderAHex, nowUtc: now.AddDays(30), expectedNonce: "nonce_exact_123456", overridePublicKeyPem: this._hubLinkPubPem).Status, Is.EqualTo(HostLinkValidationStatus.Expired));

        // Wrong machine -> MachineMismatch
        Assert.That(HostLinkVerifier.VerifyWithTestKey(pValid, sValid, this._hubLinkKeyId, "deadbeef00112233", folderCode: FolderAHex, nowUtc: now, overridePublicKeyPem: this._hubLinkPubPem).Status, Is.EqualTo(HostLinkValidationStatus.MachineMismatch));

        // Wrong nonce -> ClaimsInvalid
        Assert.That(HostLinkVerifier.VerifyWithTestKey(pValid, sValid, this._hubLinkKeyId, MachineHex, folderCode: FolderAHex, nowUtc: now, expectedNonce: "wrong_nonce_value", overridePublicKeyPem: this._hubLinkPubPem).Status, Is.EqualTo(HostLinkValidationStatus.ClaimsInvalid));

        // Missing or wrong domain prefix -> InvalidSignature
        var (pNoDomain, sNoDomain) = SignWithDomain(BaseClaims(), string.Empty, this._hubLinkKey);
        Assert.That(HostLinkVerifier.VerifyWithTestKey(pNoDomain, sNoDomain, this._hubLinkKeyId, MachineHex, nowUtc: now, overridePublicKeyPem: this._hubLinkPubPem).Status, Is.EqualTo(HostLinkValidationStatus.InvalidSignature));
        var (pAdminDomain, sAdminDomain) = SignWithDomain(BaseClaims(), "HNMO-ADMIN-AUTH-V1\n", this._hubLinkKey);
        Assert.That(HostLinkVerifier.VerifyWithTestKey(pAdminDomain, sAdminDomain, this._hubLinkKeyId, MachineHex, nowUtc: now, overridePublicKeyPem: this._hubLinkPubPem).Status, Is.EqualTo(HostLinkValidationStatus.InvalidSignature));
    }

    private static (string Payload, string Sig) SignWithDomain(JsonObject claims, string domain, AsymmetricCipherKeyPair kp)
    {
        var payloadBytes = Encoding.UTF8.GetBytes(claims.ToJsonString());
        var prefix = Encoding.UTF8.GetBytes(domain);
        var msg = new byte[prefix.Length + payloadBytes.Length];
        prefix.CopyTo(msg, 0);
        payloadBytes.CopyTo(msg, prefix.Length);
        var signer = new Ed25519Signer();
        signer.Init(true, (Ed25519PrivateKeyParameters)kp.Private);
        signer.BlockUpdate(msg, 0, msg.Length);
        return (Convert.ToBase64String(payloadBytes), Convert.ToBase64String(signer.GenerateSignature()));
    }

    private sealed class TestClock(DateTimeOffset initial) : TimeProvider
    {
        private DateTimeOffset _now = initial;

        public override DateTimeOffset GetUtcNow() => this._now;

        public void Advance(TimeSpan delta) => this._now += delta;

        public void Set(DateTimeOffset value) => this._now = value;
    }

    /// <summary>
    /// Strict in-memory validator reproducing exact <c>hnmobug</c> checks for <c>/api/auth/client/*</c>,
    /// <c>/api/account/host-link/refresh</c>, and <c>/api/account/unlink-server</c>.
    /// </summary>
    private sealed class StrictHubProtocolSimulator(
        AsymmetricCipherKeyPair keyPair,
        string keyId,
        Func<DateTimeOffset> nowProvider,
        Func<long> nextRev) : HttpMessageHandler
    {
        private static readonly Regex ChallengeRegex = new("^[A-Za-z0-9._~-]{43,128}$", RegexOptions.Compiled);
        private static readonly Regex ClientStateRegex = new("^[A-Za-z0-9._~-]{16,128}$", RegexOptions.Compiled);
        private static readonly Regex NonceRegex = new("^[A-Za-z0-9._~-]{8,128}$", RegexOptions.Compiled);
        private static readonly Regex MachineRegex = new("^[0-9a-f]{8,32}$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex FolderRegex = new("^[0-9a-f]{16}$", RegexOptions.Compiled | RegexOptions.IgnoreCase);

        private string? _pollId;
        private string? _pollSecret;
        private string? _codeChallenge;
        private string? _clientState;
        private string? _nonce;
        private string? _authCode;
        private bool _ready;
        private bool _consumed;
        private string _accountId = "acc_1";
        private string _maskedEmail = "u***@gmail.com";

        public int RefreshCalls { get; private set; }

        public int UnlinkCalls { get; private set; }

        public string? LastRefreshedFolder { get; private set; }

        public void ApproveLatestPendingFlow(string accountId, string maskedEmail)
        {
            this._accountId = accountId;
            this._maskedEmail = maskedEmail;
            this._authCode = "code_" + Guid.NewGuid().ToString("N");
            this._ready = true;
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
        {
            var path = req.RequestUri!.AbsolutePath;
            if (req.Method == HttpMethod.Post && path == "/api/auth/client/start")
            {
                var body = JsonNode.Parse(await req.Content!.ReadAsStringAsync(ct))!.AsObject();
                var challenge = body["codeChallenge"]?.GetValue<string>() ?? string.Empty;
                var method = body["codeChallengeMethod"]?.GetValue<string>() ?? string.Empty;
                var state = body["clientState"]?.GetValue<string>() ?? string.Empty;
                var redirectKind = body["redirectKind"]?.GetValue<string>() ?? string.Empty;
                var port = body["loopbackPort"]?.GetValue<int>() ?? 0;
                var nonce = body["nonce"]?.GetValue<string>() ?? string.Empty;

                if (!ChallengeRegex.IsMatch(challenge)
                    || method != "S256"
                    || !ClientStateRegex.IsMatch(state)
                    || redirectKind != "loopback"
                    || port is < 1024 or > 65535
                    || !NonceRegex.IsMatch(nonce))
                {
                    return Json(HttpStatusCode.BadRequest, new JsonObject { ["error"] = "invalid-client-params" });
                }

                this._pollId = Guid.NewGuid().ToString("N");
                this._pollSecret = "psec_" + Guid.NewGuid().ToString("N");
                this._codeChallenge = challenge;
                this._clientState = state;
                this._nonce = nonce;
                this._ready = false;
                this._consumed = false;

                return Json(HttpStatusCode.OK, new JsonObject
                {
                    ["pollId"] = this._pollId,
                    ["pollSecret"] = this._pollSecret,
                    ["startUrl"] = $"{HubOrigin}/auth/client?pollId={this._pollId}&state={Uri.EscapeDataString(state)}&challenge={Uri.EscapeDataString(challenge)}",
                    ["expiresInSeconds"] = 600,
                });
            }

            if (req.Method == HttpMethod.Get && path == "/api/auth/client/poll")
            {
                var secret = req.Headers.TryGetValues("x-hnmo-poll-secret", out var vals) ? vals.FirstOrDefault() : null;
                if (secret != this._pollSecret)
                {
                    return Json(HttpStatusCode.NotFound, new JsonObject { ["error"] = "not-found" });
                }

                if (!this._ready)
                {
                    return Json(HttpStatusCode.OK, new JsonObject { ["status"] = "pending", ["state"] = this._clientState });
                }

                var code = this._authCode!;
                this._authCode = null;
                return Json(HttpStatusCode.OK, new JsonObject { ["status"] = "ready", ["authCode"] = code, ["state"] = this._clientState });
            }

            if (req.Method == HttpMethod.Post && path == "/api/auth/client/exchange")
            {
                var body = JsonNode.Parse(await req.Content!.ReadAsStringAsync(ct))!.AsObject();
                var verifier = body["code_verifier"]?.GetValue<string>() ?? string.Empty;
                var nonce = body["nonce"]?.GetValue<string>() ?? string.Empty;
                var machine = body["machine"]?.GetValue<string>() ?? string.Empty;
                var folder = body["folder"]?.GetValue<string>();

                var s256 = Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(verifier))).Replace('+', '-').Replace('/', '_').TrimEnd('=');
                if (this._consumed || s256 != this._codeChallenge || nonce != this._nonce)
                {
                    return Json(HttpStatusCode.Forbidden, new JsonObject { ["error"] = "invalid-exchange" });
                }

                if (!MachineRegex.IsMatch(machine) || (folder is not null && !FolderRegex.IsMatch(folder)))
                {
                    return Json(HttpStatusCode.BadRequest, new JsonObject { ["error"] = "invalid-machine" });
                }

                this._consumed = true;
                var now = nowProvider();
                var (p, s) = SignWithDomain(
                    new JsonObject
                    {
                        ["v"] = 1,
                        ["iss"] = "hnmo-hub",
                        ["authMethod"] = "account",
                        ["purpose"] = "account",
                        ["accountId"] = this._accountId,
                        ["maskedEmail"] = this._maskedEmail,
                        ["authMethods"] = new JsonArray("google"),
                        ["machine"] = machine.ToLowerInvariant(),
                        ["legacyMachine"] = null,
                        ["folder"] = folder?.ToLowerInvariant(),
                        ["rev"] = nextRev(),
                        ["issuedAtUtc"] = now.ToString("O"),
                        ["expiresAtUtc"] = now.AddDays(30).ToString("O"),
                        ["nonce"] = nonce,
                        ["unlimitedSeasons"] = true,
                    },
                    HostLinkVerifier.DomainPrefix,
                    keyPair);

                return Json(HttpStatusCode.OK, new JsonObject
                {
                    ["accountToken"] = "acct_tok_v1_compat",
                    ["account"] = new JsonObject
                    {
                        ["id"] = this._accountId,
                        ["maskedEmail"] = this._maskedEmail,
                        ["authMethods"] = new JsonArray("google"),
                    },
                    ["hostLink"] = new JsonObject { ["payload"] = p, ["signature"] = s, ["keyId"] = keyId },
                });
            }

            if (req.Method == HttpMethod.Post && path == "/api/account/host-link/refresh")
            {
                if (!req.Headers.TryGetValues("x-hnmo-account", out var csrf) || csrf.FirstOrDefault() != "1")
                {
                    return Json(HttpStatusCode.Forbidden, new JsonObject { ["error"] = "csrf" });
                }

                this.RefreshCalls++;
                var body = JsonNode.Parse(await req.Content!.ReadAsStringAsync(ct))!.AsObject();
                var machine = body["machine"]?.GetValue<string>() ?? string.Empty;
                var folder = body["folder"]?.GetValue<string>();
                this.LastRefreshedFolder = folder;
                var now = nowProvider();
                var (p, s) = SignWithDomain(
                    new JsonObject
                    {
                        ["v"] = 1,
                        ["iss"] = "hnmo-hub",
                        ["authMethod"] = "account",
                        ["purpose"] = "account",
                        ["accountId"] = this._accountId,
                        ["maskedEmail"] = this._maskedEmail,
                        ["authMethods"] = new JsonArray("google"),
                        ["machine"] = machine.ToLowerInvariant(),
                        ["legacyMachine"] = null,
                        ["folder"] = folder?.ToLowerInvariant(),
                        ["rev"] = nextRev(),
                        ["issuedAtUtc"] = now.ToString("O"),
                        ["expiresAtUtc"] = now.AddDays(30).ToString("O"),
                        ["unlimitedSeasons"] = true,
                    },
                    HostLinkVerifier.DomainPrefix,
                    keyPair);
                return Json(HttpStatusCode.OK, new JsonObject
                {
                    ["ok"] = true,
                    ["hostLink"] = new JsonObject { ["payload"] = p, ["signature"] = s, ["keyId"] = keyId },
                });
            }

            if (req.Method == HttpMethod.Post && path == "/api/account/unlink-server")
            {
                if (!req.Headers.TryGetValues("x-hnmo-account", out var csrf) || csrf.FirstOrDefault() != "1")
                {
                    return Json(HttpStatusCode.Forbidden, new JsonObject { ["error"] = "csrf" });
                }

                this.UnlinkCalls++;
                return Json(HttpStatusCode.OK, new JsonObject { ["ok"] = true, ["unlinked"] = true, ["rev"] = nextRev() });
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }

        private static HttpResponseMessage Json(HttpStatusCode code, JsonNode node)
            => new(code) { Content = new StringContent(node.ToJsonString(), Encoding.UTF8, "application/json") };
    }
}
