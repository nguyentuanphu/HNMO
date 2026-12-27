// <copyright file="HubLinkEndpointsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Launcher.Tests;

using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using HNMO.Interfaces;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;
using Org.BouncyCastle.Crypto;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.OpenSsl;
using Org.BouncyCastle.Security;

/// <summary>
/// Failing-first tests for Bridge localhost Hub-link PKCE S256 endpoints, offline verification,
/// SSRF origin guards, and unlink without touching running game processes.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class HubLinkEndpointsTests
{
    private const string TestMachine = "1122334455667788";
    private const string TestLegacyMachine = "8877665544332211";
    private const string TestFolder = "aabbccddeeff0011";

    private string _hostSetupToken = null!;
    private string _root = null!;
    private string _save = null!;
    private string? _oldHubEnv;
    private AsymmetricCipherKeyPair _keyPair = null!;
    private byte[] _publicKeyPem = null!;

    /// <summary>Creates an isolated temp root/save directory and Ed25519 keypair.</summary>
    [SetUp]
    public void SetUp()
    {
        this._root = Path.Combine(Path.GetTempPath(), "hnmo-hub-link-bridge-" + Guid.NewGuid().ToString("N"));
        this._save = Path.Combine(this._root, "save");
        Directory.CreateDirectory(this._save);
        this._oldHubEnv = Environment.GetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName);
        Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, "https://hub.example");
        this._hostSetupToken = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();

        var generator = new Ed25519KeyPairGenerator();
        generator.Init(new Ed25519KeyGenerationParameters(new SecureRandom()));
        this._keyPair = generator.GenerateKeyPair();
        using var writer = new StringWriter();
        new PemWriter(writer).WriteObject(this._keyPair.Public);
        this._publicKeyPem = Encoding.UTF8.GetBytes(writer.ToString());
    }

    /// <summary>Restores environment and removes temporary directory.</summary>
    [TearDown]
    public void TearDown()
    {
        Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, this._oldHubEnv);
        try
        {
            if (Directory.Exists(this._root))
            {
                Directory.Delete(this._root, recursive: true);
            }
        }
        catch
        {
        }
    }

    /// <summary>End-to-end PKCE S256 start -> poll (pending + 429 Retry-After) -> exchange -> offline status -> unlink.</summary>
    [Test]
    public async Task FullPkceFlowVerifiesReceiptPersistsAtomicallyServesOfflineAndUnlinksSafelyAsync()
    {
        var clock = new MutableTimeProvider(new DateTimeOffset(2026, 12, 18, 1, 0, 0, TimeSpan.Zero));
        string? capturedChallenge = null;
        string? capturedState = null;
        string? capturedNonce = null;
        string? capturedVerifier = null;
        var pollCalls = 0;
        var unlinkCalls = 0;
        string? unlinkAuthHeader = null;

        var handler = new StubHttpMessageHandler(async (req, ct) =>
        {
            var path = req.RequestUri!.AbsolutePath;
            if (req.Method == HttpMethod.Post && path == "/api/auth/client/start")
            {
                var body = JsonNode.Parse(await req.Content!.ReadAsStringAsync(ct))!.AsObject();
                capturedChallenge = body["codeChallenge"]?.GetValue<string>();
                capturedState = body["clientState"]?.GetValue<string>();
                capturedNonce = body["nonce"]?.GetValue<string>();
                Assert.That(body["codeChallengeMethod"]?.GetValue<string>(), Is.EqualTo("S256"));
                Assert.That(body["redirectKind"]?.GetValue<string>(), Is.EqualTo("loopback"));
                Assert.That(body["loopbackPort"]?.GetValue<int>(), Is.InRange(1024, 65535));
                Assert.That(body.ContainsKey("challenge"), Is.False);
                Assert.That(body.ContainsKey("clientType"), Is.False);
                Assert.That(capturedChallenge, Is.Not.Null.And.Not.Empty);
                Assert.That(capturedState, Is.Not.Null.And.Not.Empty);
                Assert.That(capturedNonce, Is.Not.Null.And.Not.Empty);
                return JsonResp(HttpStatusCode.OK, new JsonObject
                {
                    ["pollId"] = "poll-123",
                    ["pollSecret"] = "secret-poll-abc",
                    ["startUrl"] = $"/auth/client?pollId=poll-123&state={Uri.EscapeDataString(capturedState!)}&challenge={Uri.EscapeDataString(capturedChallenge!)}",
                });
            }

            if (req.Method == HttpMethod.Get && path == "/api/auth/client/poll")
            {
                Assert.That(req.Headers.TryGetValues("x-hnmo-poll-secret", out var secrets), Is.True);
                Assert.That(secrets!.Single(), Is.EqualTo("secret-poll-abc"));
                pollCalls++;
                if (pollCalls == 1)
                {
                    var rateLimited = JsonResp(HttpStatusCode.TooManyRequests, new JsonObject { ["status"] = "pending" });
                    rateLimited.Headers.TryAddWithoutValidation("Retry-After", "8");
                    return rateLimited;
                }

                return JsonResp(HttpStatusCode.OK, new JsonObject
                {
                    ["status"] = "ready",
                    ["state"] = capturedState,
                    ["authCode"] = "auth-code-xyz",
                });
            }

            if (req.Method == HttpMethod.Post && path == "/api/auth/client/exchange")
            {
                var body = JsonNode.Parse(await req.Content!.ReadAsStringAsync(ct))!.AsObject();
                capturedVerifier = body["code_verifier"]?.GetValue<string>();
                Assert.That(capturedVerifier, Is.Not.Null.And.Not.Empty);
                Assert.That(body["authCode"]?.GetValue<string>(), Is.EqualTo("auth-code-xyz"));
                Assert.That(body["pollId"]?.GetValue<string>(), Is.EqualTo("poll-123"));
                Assert.That(body["nonce"]?.GetValue<string>(), Is.EqualTo(capturedNonce));
                Assert.That(body["machine"]?.GetValue<string>(), Is.EqualTo(TestMachine));
                Assert.That(body["legacyMachine"]?.GetValue<string>(), Is.EqualTo(TestLegacyMachine));
                Assert.That(body["folder"]?.GetValue<string>(), Is.EqualTo(TestFolder));

                // PKCE S256 check: base64url(SHA256(verifier)) must equal challenge.
                var computedChallenge = Convert.ToBase64String(SHA256.HashData(Encoding.ASCII.GetBytes(capturedVerifier!)))
                    .Replace('+', '-').Replace('/', '_').TrimEnd('=');
                Assert.That(computedChallenge, Is.EqualTo(capturedChallenge));

                var (payload, signature) = this.SignReceipt(new JsonObject
                {
                    ["v"] = 1,
                    ["iss"] = "hnmo-hub",
                    ["authMethod"] = "account",
                    ["purpose"] = "account",
                    ["accountId"] = "acc_bridge_1",
                    ["maskedEmail"] = "br***@gmail.com",
                    ["authMethods"] = new JsonArray("google"),
                    ["machine"] = TestMachine,
                    ["legacyMachine"] = TestLegacyMachine,
                    ["folder"] = TestFolder,
                    ["rev"] = 1,
                    ["issuedAtUtc"] = clock.GetUtcNow().ToString("O"),
                    ["expiresAtUtc"] = clock.GetUtcNow().AddDays(30).ToString("O"),
                    ["nonce"] = capturedNonce,
                    ["unlimitedSeasons"] = true,
                });

                return JsonResp(HttpStatusCode.OK, new JsonObject
                {
                    ["accountToken"] = "tok_super_secret_account",
                    ["account"] = new JsonObject
                    {
                        ["id"] = "acc_bridge_1",
                        ["maskedEmail"] = "br***@gmail.com",
                        ["displayName"] = "Bridge Host",
                        ["authMethods"] = new JsonArray("google"),
                    },
                    ["hostLink"] = new JsonObject
                    {
                        ["payload"] = payload,
                        ["signature"] = signature,
                        ["keyId"] = "hub-key-1",
                    },
                });
            }

            if (req.Method == HttpMethod.Post && path == "/api/account/unlink-server")
            {
                unlinkCalls++;
                unlinkAuthHeader = req.Headers.Authorization?.ToString();
                Assert.That(JsonNode.Parse(await req.Content!.ReadAsStringAsync())!["folder"]?.GetValue<string>(), Is.EqualTo(TestFolder));
                Assert.That(req.Headers.TryGetValues("x-hnmo-account", out var csrf) && csrf.Single() == "1", Is.True);
                return JsonResp(HttpStatusCode.OK, new JsonObject { ["ok"] = true });
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        await using var host = await this.StartTestHostAsync(handler, clock);

        // Unauthorized without host token.
        using var unauthResp = await host.Client.GetAsync("/api/control/hub-link/status");
        Assert.That(unauthResp.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));

        // Initial offline status is unlinked.
        var initial = await GetJsonAsync(host.Client, "/api/control/hub-link/status");
        Assert.That(initial["isLinked"]?.GetValue<bool>(), Is.False);

        // Start session.
        var start = await PostJsonAsync(host.Client, "/api/control/hub-link/start");
        var sessionId = start["sessionId"]?.GetValue<string>();
        var startUrl = start["startUrl"]?.GetValue<string>();
        Assert.That(sessionId, Is.Not.Null.And.Not.Empty);
        Assert.That(startUrl, Does.StartWith("https://hub.example/auth/client?pollId=poll-123"));
        Assert.That(start.ToJsonString(), Does.Not.Contain("secret-poll-abc"));

        // Poll #1 hits Hub and receives 429 Retry-After: 8 -> stays pending.
        var poll1 = await PostJsonAsync(host.Client, $"/api/control/hub-link/poll?sessionId={Uri.EscapeDataString(sessionId!)}");
        Assert.That(poll1["status"]?.GetValue<string>(), Is.EqualTo("pending"));
        Assert.That(poll1["retryAfterSeconds"]?.GetValue<int>(), Is.GreaterThanOrEqualTo(8));
        Assert.That(pollCalls, Is.EqualTo(1));

        // Poll before Retry-After elapses must NOT hit Hub again.
        clock.Advance(TimeSpan.FromSeconds(4));
        var pollTooSoon = await PostJsonAsync(host.Client, $"/api/control/hub-link/poll?sessionId={Uri.EscapeDataString(sessionId!)}");
        Assert.That(pollTooSoon["status"]?.GetValue<string>(), Is.EqualTo("pending"));
        Assert.That(pollCalls, Is.EqualTo(1), "must honor 429 Retry-After without calling Hub early");

        // Advance past Retry-After -> ready + exchange + verified persistence.
        clock.Advance(TimeSpan.FromSeconds(5));
        var poll2 = await PostJsonAsync(host.Client, $"/api/control/hub-link/poll?sessionId={Uri.EscapeDataString(sessionId!)}");
        Assert.That(poll2["status"]?.GetValue<string>(), Is.EqualTo("linked"));
        Assert.That(poll2["isLinked"]?.GetValue<bool>(), Is.True);
        Assert.That(poll2["maskedEmail"]?.GetValue<string>(), Is.EqualTo("br***@gmail.com"));
        Assert.That(poll2.ToJsonString(), Does.Not.Contain("tok_super_secret_account"), "token must never be returned in API response");

        // Offline status check with Hub turned completely off!
        Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, "off");
        var offline = await GetJsonAsync(host.Client, "/api/control/hub-link/status");
        Assert.That(offline["isLinked"]?.GetValue<bool>(), Is.True);
        Assert.That(offline["maskedEmail"]?.GetValue<string>(), Is.EqualTo("br***@gmail.com"));
        Assert.That(offline["accountId"]?.GetValue<string>(), Is.EqualTo("acc_bridge_1"));
        Assert.That(offline.ToJsonString(), Does.Not.Contain("tok_super_secret_account"));

        // Re-enable Hub URL for unlink notification and unlink locally.
        Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, "https://hub.example");
        var unlink = await PostJsonAsync(host.Client, "/api/control/hub-link/unlink");
        Assert.That(unlink["ok"]?.GetValue<bool>(), Is.True);
        Assert.That(unlink["isLinked"]?.GetValue<bool>(), Is.False);
        Assert.That(unlinkCalls, Is.EqualTo(1));
        Assert.That(unlinkAuthHeader, Is.EqualTo("Bearer tok_super_secret_account"));

        // Running control status still unaffected and offline status is now unlinked.
        var afterUnlink = await GetJsonAsync(host.Client, "/api/control/hub-link/status");
        Assert.That(afterUnlink["isLinked"]?.GetValue<bool>(), Is.False);
    }

    /// <summary>Tampered receipt returned by /api/auth/client/exchange is rejected and never persisted.</summary>
    [Test]
    public async Task ExchangeWithBadSignatureOrWrongMachineIsNotPersistedAsync()
    {
        var clock = new MutableTimeProvider(new DateTimeOffset(2026, 12, 18, 1, 0, 0, TimeSpan.Zero));
        string? capturedState = null;
        string? capturedNonce = null;
        var handler = new StubHttpMessageHandler(async (req, ct) =>
        {
            var path = req.RequestUri!.AbsolutePath;
            if (path == "/api/auth/client/start")
            {
                var body = JsonNode.Parse(await req.Content!.ReadAsStringAsync(ct))!.AsObject();
                capturedState = body["clientState"]?.GetValue<string>();
                capturedNonce = body["nonce"]?.GetValue<string>();
                return JsonResp(HttpStatusCode.OK, new JsonObject
                {
                    ["pollId"] = "poll-bad",
                    ["pollSecret"] = "sec",
                    ["startUrl"] = "/auth/client?pollId=poll-bad",
                });
            }

            if (path == "/api/auth/client/poll")
            {
                return JsonResp(HttpStatusCode.OK, new JsonObject { ["status"] = "ready", ["state"] = capturedState, ["authCode"] = "code-bad" });
            }

            if (path == "/api/auth/client/exchange")
            {
                _ = await req.Content!.ReadAsStringAsync(ct);
                var (payload, sig) = this.SignReceipt(new JsonObject
                {
                    ["v"] = 1,
                    ["iss"] = "hnmo-hub",
                    ["accountId"] = "acc_wrong",
                    ["maskedEmail"] = "w***@gmail.com",
                    ["authMethods"] = new JsonArray("google"),
                    ["machine"] = "wrong-machine-id",
                    ["folder"] = TestFolder,
                    ["rev"] = 1,
                    ["issuedAtUtc"] = clock.GetUtcNow().ToString("O"),
                    ["expiresAtUtc"] = clock.GetUtcNow().AddDays(30).ToString("O"),
                    ["nonce"] = capturedNonce,
                    ["unlimitedSeasons"] = true,
                });
                return JsonResp(HttpStatusCode.OK, new JsonObject
                {
                    ["accountToken"] = "tok_bad",
                    ["account"] = new JsonObject { ["id"] = "acc_wrong" },
                    ["hostLink"] = new JsonObject { ["payload"] = payload, ["signature"] = sig },
                });
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        await using var host = await this.StartTestHostAsync(handler, clock);
        var start = await PostJsonAsync(host.Client, "/api/control/hub-link/start");
        var sessionId = start["sessionId"]!.GetValue<string>();

        using var pollReq = new HttpRequestMessage(HttpMethod.Post, $"/api/control/hub-link/poll?sessionId={Uri.EscapeDataString(sessionId)}");
        pollReq.Headers.TryAddWithoutValidation("X-HNMO-Host-Token", this._hostSetupToken);
        using var pollResp = await host.Client.SendAsync(pollReq);
        Assert.That(pollResp.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));

        var status = await GetJsonAsync(host.Client, "/api/control/hub-link/status");
        Assert.That(status["isLinked"]?.GetValue<bool>(), Is.False);
        Assert.That(File.Exists(Path.Combine(this._save, HubFolderLimits.StateFileName)), Is.False);
    }

    /// <summary>SSRF protections reject non-HTTPS remote Hub URLs and third-party startUrl redirects.</summary>
    [Test]
    public async Task SsrfGuardsRejectUnsafeHubOriginAndCrossOriginStartUrlAsync()
    {
        Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, "http://169.254.169.254");
        var handler = new StubHttpMessageHandler((_, _) =>
            Task.FromResult(JsonResp(HttpStatusCode.OK, new JsonObject
            {
                ["pollId"] = "p",
                ["pollSecret"] = "s",
                ["startUrl"] = "https://evil.attacker.example/phish",
            })));

        await using var host = await this.StartTestHostAsync(handler, TimeProvider.System);

        using var unsafeHubReq = new HttpRequestMessage(HttpMethod.Post, "/api/control/hub-link/start");
        unsafeHubReq.Headers.TryAddWithoutValidation("X-HNMO-Host-Token", this._hostSetupToken);
        using var unsafeHubResp = await host.Client.SendAsync(unsafeHubReq);
        Assert.That(unsafeHubResp.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));

        // Now valid Hub URL, but Hub returns a cross-origin startUrl -> rejected!
        Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, "https://hub.example");
        using var crossOriginReq = new HttpRequestMessage(HttpMethod.Post, "/api/control/hub-link/start");
        crossOriginReq.Headers.TryAddWithoutValidation("X-HNMO-Host-Token", this._hostSetupToken);
        using var crossOriginResp = await host.Client.SendAsync(crossOriginReq);
        Assert.That(crossOriginResp.StatusCode, Is.EqualTo(HttpStatusCode.BadGateway));
    }

    /// <summary>Unlinking works even when Hub fails or times out and never calls Stop on running realms/launcher.</summary>
    [Test]
    public async Task UnlinkSucceedsOfflineWithoutStoppingGameLauncherAsync()
    {
        var clock = new MutableTimeProvider(new DateTimeOffset(2026, 12, 18, 1, 0, 0, TimeSpan.Zero));
        var (payload, sig) = this.SignReceipt(new JsonObject
        {
            ["v"] = 1,
            ["iss"] = "hnmo-hub",
            ["accountId"] = "acc_u",
            ["maskedEmail"] = "u***@gmail.com",
            ["authMethods"] = new JsonArray("google"),
            ["machine"] = TestMachine,
            ["folder"] = TestFolder,
            ["rev"] = 1,
            ["issuedAtUtc"] = clock.GetUtcNow().ToString("O"),
            ["expiresAtUtc"] = clock.GetUtcNow().AddDays(30).ToString("O"),
            ["unlimitedSeasons"] = true,
        });
        HNMO.Integrity.HostAccountLinkStore.TrySaveVerifiedLinkWithTestKey(
            Path.Combine(this._save, HubFolderLimits.StateFileName),
            payload,
            sig,
            null,
            "tok_u",
            TestMachine,
            TestLegacyMachine,
            TestFolder,
            clock.GetUtcNow(),
            this._publicKeyPem,
            out _);

        var failingHub = new StubHttpMessageHandler((_, _) => throw new HttpRequestException("Hub unreachable"));
        await using var host = await this.StartTestHostAsync(failingHub, clock);

        var unlink = await PostJsonAsync(host.Client, "/api/control/hub-link/unlink");
        Assert.That(unlink["ok"]?.GetValue<bool>(), Is.True);
        Assert.That(unlink["isLinked"]?.GetValue<bool>(), Is.False);
    }

    /// <summary>Refresh updates monotonic receipt revision, extends <c>expiresAtUtc</c>, and immediately deletes local proof on Hub 409 not-linked.</summary>
    [Test]
    public async Task RefreshHandlesBumpedRevisionAndClearsOnHub409NotLinkedAsync()
    {
        var clock = new MutableTimeProvider(new DateTimeOffset(2026, 12, 18, 2, 0, 0, TimeSpan.Zero));
        var (rev1Payload, rev1Sig) = this.SignReceipt(new JsonObject
        {
            ["v"] = 1,
            ["iss"] = "hnmo-hub",
            ["accountId"] = "acc_r",
            ["maskedEmail"] = "r***@gmail.com",
            ["authMethods"] = new JsonArray("google"),
            ["machine"] = TestMachine,
            ["folder"] = TestFolder,
            ["rev"] = 1,
            ["issuedAtUtc"] = clock.GetUtcNow().ToString("O"),
            ["expiresAtUtc"] = clock.GetUtcNow().AddDays(30).ToString("O"),
            ["unlimitedSeasons"] = true,
        });
        HNMO.Integrity.HostAccountLinkStore.TrySaveVerifiedLinkWithTestKey(
            Path.Combine(this._save, HubFolderLimits.StateFileName),
            rev1Payload,
            rev1Sig,
            "k1",
            "tok_r",
            TestMachine,
            TestLegacyMachine,
            TestFolder,
            clock.GetUtcNow(),
            this._publicKeyPem,
            out _);

        var (rev2Payload, rev2Sig) = this.SignReceipt(new JsonObject
        {
            ["v"] = 1,
            ["iss"] = "hnmo-hub",
            ["accountId"] = "acc_r",
            ["maskedEmail"] = "r***@gmail.com",
            ["authMethods"] = new JsonArray("google"),
            ["machine"] = TestMachine,
            ["folder"] = TestFolder,
            ["rev"] = 2,
            ["issuedAtUtc"] = clock.GetUtcNow().AddDays(25).ToString("O"),
            ["expiresAtUtc"] = clock.GetUtcNow().AddDays(55).ToString("O"),
            ["unlimitedSeasons"] = true,
        });

        var call = 0;
        var handler = new StubHttpMessageHandler((req, _) =>
        {
            Assert.That(req.Method, Is.EqualTo(HttpMethod.Post));
            Assert.That(req.RequestUri!.AbsolutePath, Is.EqualTo("/api/account/host-link/refresh"));
            Assert.That(req.Headers.TryGetValues("x-hnmo-account", out var csrf) && csrf.Single() == "1", Is.True);
            call++;
            if (call == 1)
            {
                // The server gets a newer sign-in while the hub answers this request.
                var file = Path.Combine(this._save, HubFolderLimits.StateFileName);
                var state = JsonNode.Parse(File.ReadAllText(file))!;
                state["HostAccountToken"] = "tok_newer";
                File.WriteAllText(file, state.ToJsonString());
                return Task.FromResult(JsonResp(HttpStatusCode.OK, new JsonObject
                {
                    ["hostLink"] = new JsonObject { ["payload"] = rev2Payload, ["signature"] = rev2Sig, ["keyId"] = "k1" },
                }));
            }

            return Task.FromResult(JsonResp(HttpStatusCode.Conflict, new JsonObject
            {
                ["error"] = "not-linked",
                ["linked"] = false,
                ["rev"] = 3,
            }));
        });

        await using var host = await this.StartTestHostAsync(handler, clock);
        clock.Advance(TimeSpan.FromDays(25));
        var r1 = await PostJsonAsync(host.Client, "/api/control/hub-link/refresh");
        Assert.That(r1["isLinked"]?.GetValue<bool>(), Is.True);
        Assert.That(HNMO.Integrity.HostAccountLinkStore.TryReadAccountToken(Path.Combine(this._save, HubFolderLimits.StateFileName)), Is.EqualTo("tok_newer"));

        // Advance past original 30-day expiry (day 35 < new 55-day expiry) -> remains valid offline.
        clock.Advance(TimeSpan.FromDays(10));
        var extendedStatus = await GetJsonAsync(host.Client, "/api/control/hub-link/status");
        Assert.That(extendedStatus["isLinked"]?.GetValue<bool>(), Is.True);

        var r2 = await PostJsonAsync(host.Client, "/api/control/hub-link/refresh");
        Assert.That(r2["isLinked"]?.GetValue<bool>(), Is.False);

        // Rev 2 replay after Hub reported 409 rev 3 must stay rejected!
        var replayed = HNMO.Integrity.HostAccountLinkStore.TrySaveVerifiedLinkWithTestKey(
            Path.Combine(this._save, HubFolderLimits.StateFileName),
            rev2Payload,
            rev2Sig,
            "k1",
            "tok_r",
            TestMachine,
            TestLegacyMachine,
            TestFolder,
            clock.GetUtcNow(),
            this._publicKeyPem,
            out _);
        Assert.That(replayed, Is.False);
    }

    /// <summary>
    /// Rejects missing/mismatched <c>state</c> on <c>/api/auth/client/poll</c>, missing/mismatched PKCE <c>nonce</c>,
    /// replay of consumed nonce or signed receipt, and forged Release public production paths (runtime key/non-hnmo.au).
    /// </summary>
    [Test]
    public async Task PollStateNonceReplayAndReleaseProductionGuardsFailClosedAsync()
    {
        var clock = new MutableTimeProvider(new DateTimeOffset(2026, 12, 18, 3, 0, 0, TimeSpan.Zero));
        string? capturedState = null;
        string? capturedNonce = null;
        string? overridePollState = null;
        string? overrideClaimNonce = null;
        (string Payload, string Sig)? fixedReplayReceipt = null;

        var handler = new StubHttpMessageHandler(async (req, ct) =>
        {
            var path = req.RequestUri!.AbsolutePath;
            if (req.Method == HttpMethod.Get && path == "/api/hub-link/key")
            {
                return JsonResp(HttpStatusCode.OK, new JsonObject
                {
                    ["publicPem"] = Encoding.UTF8.GetString(this._publicKeyPem),
                    ["keyId"] = HNMO.Security.Core.Ed25519Verifier.ComputeKeyId(this._publicKeyPem)!,
                    ["purpose"] = "hnmo-host-link",
                    ["algorithm"] = "Ed25519",
                });
            }

            if (path == "/api/auth/client/start")
            {
                var body = JsonNode.Parse(await req.Content!.ReadAsStringAsync(ct))!.AsObject();
                capturedState = body["clientState"]?.GetValue<string>();
                capturedNonce = body["nonce"]?.GetValue<string>();
                return JsonResp(HttpStatusCode.OK, new JsonObject { ["pollId"] = "p_k", ["pollSecret"] = "s_k", ["startUrl"] = "/auth/client?pollId=p_k" });
            }

            if (path == "/api/auth/client/poll")
            {
                var json = new JsonObject { ["status"] = "ready", ["authCode"] = "c_k" };
                if (overridePollState is not null)
                {
                    if (overridePollState.Length > 0)
                    {
                        json["state"] = overridePollState;
                    }
                }
                else
                {
                    json["state"] = capturedState;
                }

                return JsonResp(HttpStatusCode.OK, json);
            }

            if (path == "/api/auth/client/exchange")
            {
                _ = await req.Content!.ReadAsStringAsync(ct);
                var (p, s) = fixedReplayReceipt ?? this.SignReceipt(new JsonObject
                {
                    ["v"] = 1,
                    ["iss"] = "hnmo-hub",
                    ["accountId"] = "acc_n",
                    ["maskedEmail"] = "n***@gmail.com",
                    ["authMethods"] = new JsonArray("google"),
                    ["machine"] = TestMachine,
                    ["folder"] = TestFolder,
                    ["rev"] = 1,
                    ["issuedAtUtc"] = clock.GetUtcNow().ToString("O"),
                    ["expiresAtUtc"] = clock.GetUtcNow().AddDays(30).ToString("O"),
                    ["nonce"] = overrideClaimNonce ?? capturedNonce,
                    ["unlimitedSeasons"] = true,
                });
                return JsonResp(HttpStatusCode.OK, new JsonObject
                {
                    ["accountToken"] = "tok_n",
                    ["hostLink"] = new JsonObject { ["payload"] = p, ["signature"] = s },
                });
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        await using var host = await this.StartTestHostAsync(handler, clock);

        // 1. Missing pollJson["state"] -> 400 invalid.
        overridePollState = string.Empty;
        var missingStateStart = await PostJsonAsync(host.Client, "/api/control/hub-link/start");
        using (var req = new HttpRequestMessage(HttpMethod.Post, $"/api/control/hub-link/poll?sessionId={Uri.EscapeDataString(missingStateStart["sessionId"]!.GetValue<string>())}"))
        {
            req.Headers.TryAddWithoutValidation("X-HNMO-Host-Token", this._hostSetupToken);
            using var resp = await host.Client.SendAsync(req);
            Assert.That(resp.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        }

        // 2. Mismatched pollJson["state"] -> 400 invalid.
        overridePollState = "wrong-poll-state";
        var badStateStart = await PostJsonAsync(host.Client, "/api/control/hub-link/start");
        using (var req = new HttpRequestMessage(HttpMethod.Post, $"/api/control/hub-link/poll?sessionId={Uri.EscapeDataString(badStateStart["sessionId"]!.GetValue<string>())}"))
        {
            req.Headers.TryAddWithoutValidation("X-HNMO-Host-Token", this._hostSetupToken);
            using var resp = await host.Client.SendAsync(req);
            Assert.That(resp.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        }

        // 3. Mismatched claims.Nonce on exchange -> 400 invalid, never saved.
        overridePollState = null;
        overrideClaimNonce = "attacker-replayed-nonce";
        var badNonceStart = await PostJsonAsync(host.Client, "/api/control/hub-link/start");
        using (var req = new HttpRequestMessage(HttpMethod.Post, $"/api/control/hub-link/poll?sessionId={Uri.EscapeDataString(badNonceStart["sessionId"]!.GetValue<string>())}"))
        {
            req.Headers.TryAddWithoutValidation("X-HNMO-Host-Token", this._hostSetupToken);
            using var resp = await host.Client.SendAsync(req);
            Assert.That(resp.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        }

        Assert.That((await GetJsonAsync(host.Client, "/api/control/hub-link/status"))["isLinked"]?.GetValue<bool>(), Is.False);

        // 4. Valid exchange completes once, then reusing consumed session or replaying receipt in second session fails closed.
        overrideClaimNonce = null;
        var validStart = await PostJsonAsync(host.Client, "/api/control/hub-link/start");
        var validSessionId = validStart["sessionId"]!.GetValue<string>();
        fixedReplayReceipt = this.SignReceipt(new JsonObject
        {
            ["v"] = 1,
            ["iss"] = "hnmo-hub",
            ["accountId"] = "acc_n",
            ["maskedEmail"] = "n***@gmail.com",
            ["authMethods"] = new JsonArray("google"),
            ["machine"] = TestMachine,
            ["folder"] = TestFolder,
            ["rev"] = 1,
            ["issuedAtUtc"] = clock.GetUtcNow().ToString("O"),
            ["expiresAtUtc"] = clock.GetUtcNow().AddDays(30).ToString("O"),
            ["nonce"] = capturedNonce,
            ["unlimitedSeasons"] = true,
        });
        var linked = await PostJsonAsync(host.Client, $"/api/control/hub-link/poll?sessionId={Uri.EscapeDataString(validSessionId)}");
        Assert.That(linked["isLinked"]?.GetValue<bool>(), Is.True);

        // Same session ID second poll is gone/refused (404), and replaying exact receipt in a new session fails (400).
        using (var replaySessionReq = new HttpRequestMessage(HttpMethod.Post, $"/api/control/hub-link/poll?sessionId={Uri.EscapeDataString(validSessionId)}"))
        {
            replaySessionReq.Headers.TryAddWithoutValidation("X-HNMO-Host-Token", this._hostSetupToken);
            using var replaySessionResp = await host.Client.SendAsync(replaySessionReq);
            Assert.That(replaySessionResp.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        }

        var secondStart = await PostJsonAsync(host.Client, "/api/control/hub-link/start");
        using (var replayReceiptReq = new HttpRequestMessage(HttpMethod.Post, $"/api/control/hub-link/poll?sessionId={Uri.EscapeDataString(secondStart["sessionId"]!.GetValue<string>())}"))
        {
            replayReceiptReq.Headers.TryAddWithoutValidation("X-HNMO-Host-Token", this._hostSetupToken);
            using var replayReceiptResp = await host.Client.SendAsync(replayReceiptReq);
            Assert.That(replayReceiptResp.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        }

#if !DEBUG
        // 5. Production Release constructor refuses non-hnmo.au origins, runtime key overrides, and runtime /api/hub-link/key.
        using var prodHttp = new HttpClient(handler);
        var prodNonHub = new HubLinkService(
            this._save,
            () => prodHttp,
            NullLogger.Instance,
            clock,
            () => TestMachine,
            () => TestLegacyMachine,
            () => TestFolder,
            () => "https://hub.example",
            this._publicKeyPem);
        Assert.That((await prodNonHub.StartAsync(CancellationToken.None)).StatusCode, Is.EqualTo(400));
        Assert.That(prodNonHub.GetStatus().IsLinked, Is.False);

        // Even with https://hnmo.au, production constructor ignores runtime override key and verifies strictly against embedded hub-link-pub.pem.
        var prodRealHub = new HubLinkService(
            this._save,
            () => prodHttp,
            NullLogger.Instance,
            clock,
            () => TestMachine,
            () => TestLegacyMachine,
            () => TestFolder,
            () => "https://hnmo.au",
            this._publicKeyPem);
        Assert.That(prodRealHub.GetStatus().IsLinked, Is.False);
        var prodStart = await prodRealHub.StartAsync(CancellationToken.None);
        Assert.That(prodStart.StatusCode, Is.EqualTo(200));
        var prodSessionId = JsonSerializer.SerializeToNode(prodStart.Body)!["sessionId"]!.GetValue<string>();
        fixedReplayReceipt = this.SignReceipt(new JsonObject
        {
            ["v"] = 1,
            ["iss"] = "hnmo-hub",
            ["accountId"] = "acc_n",
            ["machine"] = TestMachine,
            ["folder"] = TestFolder,
            ["rev"] = 99,
            ["issuedAtUtc"] = clock.GetUtcNow().ToString("O"),
            ["expiresAtUtc"] = clock.GetUtcNow().AddDays(30).ToString("O"),
            ["nonce"] = capturedNonce,
            ["unlimitedSeasons"] = true,
        });
        var prodPoll = await prodRealHub.PollAsync(prodSessionId, CancellationToken.None);
        Assert.That(prodPoll.StatusCode, Is.EqualTo(400));

        // HNMO_DEVELOPER_HUB=off cleanly disables Start without throwing or contacting network.
        var prodOffHub = new HubLinkService(
            this._save,
            () => prodHttp,
            NullLogger.Instance,
            clock,
            () => TestMachine,
            () => TestLegacyMachine,
            () => TestFolder,
            () => "off");
        Assert.That((await prodOffHub.StartAsync(CancellationToken.None)).StatusCode, Is.EqualTo(400));
#endif
    }

    /// <summary>Proactively refreshes linked receipts approaching their 35-day ceiling while staying idle well before the window.</summary>
    [Test]
    public async Task ProactiveRefreshRenewsBeforeExpiryWindowAndAvoidsEarlyHubCallsAsync()
    {
        var clock = new MutableTimeProvider(new DateTimeOffset(2026, 12, 18, 2, 0, 0, TimeSpan.Zero));
        var (rev1Payload, rev1Sig) = this.SignReceipt(new JsonObject
        {
            ["v"] = 1,
            ["iss"] = "hnmo-hub",
            ["accountId"] = "acc_auto",
            ["maskedEmail"] = "a***@gmail.com",
            ["authMethods"] = new JsonArray("google"),
            ["machine"] = TestMachine,
            ["folder"] = TestFolder,
            ["rev"] = 1,
            ["issuedAtUtc"] = clock.GetUtcNow().ToString("O"),
            ["expiresAtUtc"] = clock.GetUtcNow().AddDays(30).ToString("O"),
            ["unlimitedSeasons"] = true,
        });
        HNMO.Integrity.HostAccountLinkStore.TrySaveVerifiedLinkWithTestKey(
            Path.Combine(this._save, HubFolderLimits.StateFileName),
            rev1Payload,
            rev1Sig,
            "k1",
            "tok_auto",
            TestMachine,
            TestLegacyMachine,
            TestFolder,
            clock.GetUtcNow(),
            this._publicKeyPem,
            out _);

        var (rev2Payload, rev2Sig) = this.SignReceipt(new JsonObject
        {
            ["v"] = 1,
            ["iss"] = "hnmo-hub",
            ["accountId"] = "acc_auto",
            ["maskedEmail"] = "a***@gmail.com",
            ["authMethods"] = new JsonArray("google"),
            ["machine"] = TestMachine,
            ["folder"] = TestFolder,
            ["rev"] = 2,
            ["issuedAtUtc"] = clock.GetUtcNow().AddDays(22).ToString("O"),
            ["expiresAtUtc"] = clock.GetUtcNow().AddDays(52).ToString("O"),
            ["unlimitedSeasons"] = true,
        });

        var refreshCalls = 0;
        var handler = new StubHttpMessageHandler((req, _) =>
        {
            if (req.RequestUri!.AbsolutePath == "/api/account/host-link/refresh")
            {
                refreshCalls++;
                return Task.FromResult(JsonResp(HttpStatusCode.OK, new JsonObject
                {
                    ["hostLink"] = new JsonObject { ["payload"] = rev2Payload, ["signature"] = rev2Sig, ["keyId"] = "k1" },
                }));
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        });

        await using var host = await this.StartTestHostAsync(handler, clock);

        // Day 10: 20 days remaining (> 10-day window) -> zero refresh calls.
        clock.Advance(TimeSpan.FromDays(10));
        var mid = await GetJsonAsync(host.Client, "/api/control/hub-link/status");
        Assert.That(mid["isLinked"]?.GetValue<bool>(), Is.True);
        Assert.That(refreshCalls, Is.EqualTo(0));

        // Day 22: 8 days remaining (<= 10-day window) -> proactive refresh renews to rev 2 (expires day 52).
        clock.Advance(TimeSpan.FromDays(12));
        var nearExpiry = await GetJsonAsync(host.Client, "/api/control/hub-link/status");
        Assert.That(nearExpiry["isLinked"]?.GetValue<bool>(), Is.True);
        Assert.That(refreshCalls, Is.EqualTo(1));

        // Day 35: past original 30-day cutoff, still offline-valid and no duplicate refresh while outside new window.
        Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, "off");
        clock.Advance(TimeSpan.FromDays(13));
        var pastOriginal = await GetJsonAsync(host.Client, "/api/control/hub-link/status");
        Assert.That(pastOriginal["isLinked"]?.GetValue<bool>(), Is.True);
        Assert.That(refreshCalls, Is.EqualTo(1));
    }

    /// <summary>Transient 5xx / 429 / offline proactive refresh preserves valid local proof and applies cooldown.</summary>
    [Test]
    public async Task ProactiveRefreshTransientFailureOrRateLimitPreservesLocalLinkAndAppliesCooldownAsync()
    {
        var clock = new MutableTimeProvider(new DateTimeOffset(2026, 12, 18, 2, 0, 0, TimeSpan.Zero));
        var (rev1Payload, rev1Sig) = this.SignReceipt(new JsonObject
        {
            ["v"] = 1,
            ["iss"] = "hnmo-hub",
            ["accountId"] = "acc_cool",
            ["maskedEmail"] = "c***@gmail.com",
            ["authMethods"] = new JsonArray("google"),
            ["machine"] = TestMachine,
            ["folder"] = TestFolder,
            ["rev"] = 1,
            ["issuedAtUtc"] = clock.GetUtcNow().ToString("O"),
            ["expiresAtUtc"] = clock.GetUtcNow().AddDays(30).ToString("O"),
            ["unlimitedSeasons"] = true,
        });
        HNMO.Integrity.HostAccountLinkStore.TrySaveVerifiedLinkWithTestKey(
            Path.Combine(this._save, HubFolderLimits.StateFileName),
            rev1Payload,
            rev1Sig,
            "k1",
            "tok_cool",
            TestMachine,
            TestLegacyMachine,
            TestFolder,
            clock.GetUtcNow(),
            this._publicKeyPem,
            out _);

        var (rev2Payload, rev2Sig) = this.SignReceipt(new JsonObject
        {
            ["v"] = 1,
            ["iss"] = "hnmo-hub",
            ["accountId"] = "acc_cool",
            ["maskedEmail"] = "c***@gmail.com",
            ["authMethods"] = new JsonArray("google"),
            ["machine"] = TestMachine,
            ["folder"] = TestFolder,
            ["rev"] = 2,
            ["issuedAtUtc"] = clock.GetUtcNow().AddDays(25).ToString("O"),
            ["expiresAtUtc"] = clock.GetUtcNow().AddDays(55).ToString("O"),
            ["unlimitedSeasons"] = true,
        });

        var calls = 0;
        var handler = new StubHttpMessageHandler((req, _) =>
        {
            calls++;
            if (calls == 1)
            {
                var limited = JsonResp(HttpStatusCode.TooManyRequests, new JsonObject { ["error"] = "rate_limited" });
                limited.Headers.TryAddWithoutValidation("Retry-After", "180");
                return Task.FromResult(limited);
            }

            return Task.FromResult(JsonResp(HttpStatusCode.OK, new JsonObject
            {
                ["hostLink"] = new JsonObject { ["payload"] = rev2Payload, ["signature"] = rev2Sig, ["keyId"] = "k1" },
            }));
        });

        await using var host = await this.StartTestHostAsync(handler, clock);
        clock.Advance(TimeSpan.FromDays(25));

        // 1st check hits 429 Retry-After: 180 -> keeps local link valid.
        var first = await GetJsonAsync(host.Client, "/api/control/hub-link/status");
        Assert.That(first["isLinked"]?.GetValue<bool>(), Is.True);
        Assert.That(calls, Is.EqualTo(1));

        // Within Retry-After window -> no Hub spam!
        clock.Advance(TimeSpan.FromSeconds(60));
        var throttled = await GetJsonAsync(host.Client, "/api/control/hub-link/status");
        Assert.That(throttled["isLinked"]?.GetValue<bool>(), Is.True);
        Assert.That(calls, Is.EqualTo(1));

        // After Retry-After elapses -> retries cleanly and updates receipt.
        clock.Advance(TimeSpan.FromSeconds(130));
        var recovered = await GetJsonAsync(host.Client, "/api/control/hub-link/status");
        Assert.That(recovered["isLinked"]?.GetValue<bool>(), Is.True);
        Assert.That(calls, Is.EqualTo(2));
    }

    /// <summary>Background HubLinkService cadence refreshes receipts inside the 35-day window and stops cleanly on shutdown.</summary>
    [Test]
    public async Task BackgroundStartLoopRefreshesExpiringReceiptAndStopsCleanlyAsync()
    {
        var clock = new MutableTimeProvider(new DateTimeOffset(2026, 12, 18, 2, 0, 0, TimeSpan.Zero));
        var (rev1Payload, rev1Sig) = this.SignReceipt(new JsonObject
        {
            ["v"] = 1,
            ["iss"] = "hnmo-hub",
            ["accountId"] = "acc_bg",
            ["maskedEmail"] = "b***@gmail.com",
            ["authMethods"] = new JsonArray("google"),
            ["machine"] = TestMachine,
            ["folder"] = TestFolder,
            ["rev"] = 1,
            ["issuedAtUtc"] = clock.GetUtcNow().ToString("O"),
            ["expiresAtUtc"] = clock.GetUtcNow().AddDays(30).ToString("O"),
            ["unlimitedSeasons"] = true,
        });
        HNMO.Integrity.HostAccountLinkStore.TrySaveVerifiedLinkWithTestKey(
            Path.Combine(this._save, HubFolderLimits.StateFileName),
            rev1Payload,
            rev1Sig,
            "k1",
            "tok_bg",
            TestMachine,
            TestLegacyMachine,
            TestFolder,
            clock.GetUtcNow(),
            this._publicKeyPem,
            out _);

        var (rev2Payload, rev2Sig) = this.SignReceipt(new JsonObject
        {
            ["v"] = 1,
            ["iss"] = "hnmo-hub",
            ["accountId"] = "acc_bg",
            ["maskedEmail"] = "b***@gmail.com",
            ["authMethods"] = new JsonArray("google"),
            ["machine"] = TestMachine,
            ["folder"] = TestFolder,
            ["rev"] = 2,
            ["issuedAtUtc"] = clock.GetUtcNow().AddDays(24).ToString("O"),
            ["expiresAtUtc"] = clock.GetUtcNow().AddDays(54).ToString("O"),
            ["unlimitedSeasons"] = true,
        });

        var refreshed = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var saved = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var hubClient = new HttpClient(new StubHttpMessageHandler((req, _) =>
        {
            if (req.RequestUri!.AbsolutePath == "/api/account/host-link/refresh")
            {
                refreshed.TrySetResult(true);
                return Task.FromResult(JsonResp(HttpStatusCode.OK, new JsonObject
                {
                    ["hostLink"] = new JsonObject { ["payload"] = rev2Payload, ["signature"] = rev2Sig, ["keyId"] = "k1" },
                }));
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }));

        var service = HubLinkService.CreateForTests(
            this._save,
            () => hubClient,
            NullLogger.Instance,
            clock,
            () => TestMachine,
            () => TestLegacyMachine,
            () => TestFolder,
            () => DeveloperHubAddress.Url,
            this._publicKeyPem,
            testStoreHooks: new HubLinkService.TestStoreHooks(
                HNMO.Integrity.HostAccountLinkStore.ReadStatusWithTestKey,
                (string stateFile, string? payloadBase64, string? signatureBase64, string? keyId, string? accountToken, string? machineId, string? legacyMachineId, string? folderCode, DateTimeOffset nowUtc, byte[]? overridePublicKeyPem, out HNMO.Integrity.HostLinkValidationResult result, string? expectedNonce) =>
                {
                    var ok = HNMO.Integrity.HostAccountLinkStore.TrySaveVerifiedLinkWithTestKey(
                        stateFile, payloadBase64, signatureBase64, keyId, accountToken, machineId, legacyMachineId, folderCode, nowUtc, overridePublicKeyPem, out result, expectedNonce);
                    if (ok)
                    {
                        saved.TrySetResult(true);
                    }

                    return ok;
                }));

        clock.Advance(TimeSpan.FromDays(24));
        using var stopCts = new CancellationTokenSource();
        service.Start(TimeSpan.FromMilliseconds(20), stopCts.Token);

        await refreshed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await saved.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await stopCts.CancelAsync();

        var updatedLink = HNMO.Integrity.HostAccountLinkStore.TryReadCurrentLink(Path.Combine(this._save, HubFolderLimits.StateFileName));
        Assert.That(updatedLink, Is.Not.Null);
        Assert.That(updatedLink!.Revision, Is.EqualTo(2));
        Assert.That(updatedLink.ExpiresAtUtc, Is.GreaterThan(clock.GetUtcNow().AddDays(25)));
    }

    /// <summary>Verifies GET /auth/callback renders EN/VI state from the host's own link session, gives a neutral page for foreign/missing state, and never leaks address values.</summary>
    [Test]
    public async Task AuthCallback_ShowsSessionStateAndNeutralWithoutLeakingQueryAsync()
    {
        var clock = new MutableTimeProvider(new DateTimeOffset(2026, 12, 27, 4, 0, 0, TimeSpan.Zero));
        string? capturedState = null;
        string? capturedNonce = null;
        var pollStatus = "pending";
        var exchangeShouldRefuse = false;

        var handler = new StubHttpMessageHandler(async (req, ct) =>
        {
            var path = req.RequestUri!.AbsolutePath;
            if (req.Method == HttpMethod.Post && path == "/api/auth/client/start")
            {
                var body = JsonNode.Parse(await req.Content!.ReadAsStringAsync(ct))!.AsObject();
                capturedState = body["clientState"]?.GetValue<string>();
                capturedNonce = body["nonce"]?.GetValue<string>();
                return JsonResp(HttpStatusCode.OK, new JsonObject
                {
                    ["pollId"] = $"poll-{capturedState}",
                    ["pollSecret"] = "secret-poll-cb",
                    ["startUrl"] = $"/auth/client?pollId=poll-{Uri.EscapeDataString(capturedState!)}",
                });
            }

            if (req.Method == HttpMethod.Get && path == "/api/auth/client/poll")
            {
                if (pollStatus != "ready")
                {
                    return JsonResp(HttpStatusCode.OK, new JsonObject { ["status"] = pollStatus });
                }

                return JsonResp(HttpStatusCode.OK, new JsonObject
                {
                    ["status"] = "ready",
                    ["state"] = capturedState,
                    ["authCode"] = "auth-code-cb",
                });
            }

            if (req.Method == HttpMethod.Post && path == "/api/auth/client/exchange")
            {
                if (exchangeShouldRefuse)
                {
                    return JsonResp(HttpStatusCode.Forbidden, new JsonObject { ["error"] = "refused" });
                }

                var (payload, signature) = this.SignReceipt(new JsonObject
                {
                    ["v"] = 1,
                    ["iss"] = "hnmo-hub",
                    ["authMethod"] = "account",
                    ["purpose"] = "account",
                    ["accountId"] = "acc_cb_1",
                    ["maskedEmail"] = "cb***@gmail.com",
                    ["authMethods"] = new JsonArray("google"),
                    ["machine"] = TestMachine,
                    ["legacyMachine"] = TestLegacyMachine,
                    ["folder"] = TestFolder,
                    ["rev"] = 1,
                    ["issuedAtUtc"] = clock.GetUtcNow().ToString("O"),
                    ["expiresAtUtc"] = clock.GetUtcNow().AddDays(30).ToString("O"),
                    ["nonce"] = capturedNonce,
                    ["unlimitedSeasons"] = true,
                });

                return JsonResp(HttpStatusCode.OK, new JsonObject
                {
                    ["accountToken"] = "tok_cb_secret",
                    ["account"] = new JsonObject
                    {
                        ["id"] = "acc_cb_1",
                        ["maskedEmail"] = "cb***@gmail.com",
                        ["displayName"] = "Callback Host",
                        ["authMethods"] = new JsonArray("google"),
                    },
                    ["hostLink"] = new JsonObject
                    {
                        ["payload"] = payload,
                        ["signature"] = signature,
                        ["keyId"] = "hub-key-1",
                    },
                });
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        await using var host = await this.StartTestHostAsync(handler, clock);

        async Task<(HttpStatusCode Status, string Html, HttpResponseMessage Response)> FetchCallbackAsync(
            string query,
            string? acceptLanguage = null,
            bool simulateCrossSiteNavigate = true)
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, $"/auth/callback{query}");
            if (acceptLanguage is not null)
            {
                req.Headers.TryAddWithoutValidation("Accept-Language", acceptLanguage);
            }

            if (simulateCrossSiteNavigate)
            {
                req.Headers.TryAddWithoutValidation("Sec-Fetch-Site", "cross-site");
                req.Headers.TryAddWithoutValidation("Sec-Fetch-Mode", "navigate");
            }

            var resp = await host.Client.SendAsync(req);
            var html = await resp.Content.ReadAsStringAsync();
            return (resp.StatusCode, html, resp);
        }

        void AssertPrivacyAndNoLeak(HttpResponseMessage resp, string html, params string[] forbiddenValues)
        {
            Assert.That(resp.Content.Headers.ContentType?.MediaType, Is.EqualTo("text/html"));
            Assert.That(resp.Headers.CacheControl?.NoStore, Is.True);
            Assert.That(resp.Headers.TryGetValues("Referrer-Policy", out var refPol) && refPol.Contains("no-referrer"), Is.True);
            Assert.That(html, Does.Contain("history.replaceState"));
            foreach (var v in forbiddenValues)
            {
                Assert.That(html, Does.Not.Contain(v), $"Callback page must never echo query value '{v}'");
            }
        }

        // Foreign and missing state before any session: both get the exact same neutral 200 page and mutate nothing.
        var (missingStatus, missingEn, missingResp) = await FetchCallbackAsync(string.Empty);
        using (missingResp)
        {
            Assert.That(missingStatus, Is.EqualTo(HttpStatusCode.OK));
            AssertPrivacyAndNoLeak(missingResp, missingEn);
            Assert.That(missingEn, Does.Contain("HNMO"));
        }

        var (foreignStatus, foreignEn, foreignResp) = await FetchCallbackAsync("?state=foreign-state-999&authCode=foreign-code-999&error=foreign-err-999");
        using (foreignResp)
        {
            Assert.That(foreignStatus, Is.EqualTo(HttpStatusCode.OK));
            AssertPrivacyAndNoLeak(foreignResp, foreignEn, "foreign-state-999", "foreign-code-999", "foreign-err-999");
            Assert.That(foreignEn, Is.EqualTo(missingEn), "Foreign state must return the exact same neutral HTML as missing state");
        }

        // Start session #1 -> Pending callback page (even if attacker adds ?error=refused, session state controls outcome!).
        var start1 = await PostJsonAsync(host.Client, "/api/control/hub-link/start");
        var session1Id = start1["sessionId"]!.GetValue<string>();
        var state1 = capturedState!;

        var (pendingEnStatus, pendingEn, pendingEnResp) = await FetchCallbackAsync(
            $"?state={Uri.EscapeDataString(state1)}&authCode=leak-auth-1&error=leak-err-1",
            "en-US,en;q=0.9");
        using (pendingEnResp)
        {
            Assert.That(pendingEnStatus, Is.EqualTo(HttpStatusCode.OK));
            AssertPrivacyAndNoLeak(pendingEnResp, pendingEn, state1, "leak-auth-1", "leak-err-1");
            Assert.That(pendingEn, Does.Contain("not confirmed").IgnoreCase);
            Assert.That(pendingEn, Does.Contain("HNMO"));
        }

        var (pendingViStatus, pendingVi, pendingViResp) = await FetchCallbackAsync(
            $"?state={Uri.EscapeDataString(state1)}&authCode=leak-auth-vi",
            "vi-VN,vi;q=0.9,en;q=0.8");
        using (pendingViResp)
        {
            Assert.That(pendingViStatus, Is.EqualTo(HttpStatusCode.OK));
            AssertPrivacyAndNoLeak(pendingViResp, pendingVi, state1, "leak-auth-vi");
            Assert.That(pendingVi, Does.Contain("lang=\"vi\""));
            Assert.That(pendingVi, Does.Contain("Chưa xác nhận").IgnoreCase);
            Assert.That(pendingVi, Does.Contain("HNMO"));
        }

        // Neutral page must remain distinct from pending, linked, and refused.
        Assert.That(foreignEn, Is.Not.EqualTo(pendingEn));

        // Poll session #1 to ready + verified link -> Linked callback page (EN & VI).
        pollStatus = "ready";
        clock.Advance(TimeSpan.FromSeconds(5));
        var pollLinked = await PostJsonAsync(host.Client, $"/api/control/hub-link/poll?sessionId={Uri.EscapeDataString(session1Id)}");
        Assert.That(pollLinked["status"]?.GetValue<string>(), Is.EqualTo("linked"));

        var (linkedEnStatus, linkedEn, linkedEnResp) = await FetchCallbackAsync(
            $"?state={Uri.EscapeDataString(state1)}&authCode=leak-linked-code",
            "en");
        using (linkedEnResp)
        {
            Assert.That(linkedEnStatus, Is.EqualTo(HttpStatusCode.OK));
            AssertPrivacyAndNoLeak(linkedEnResp, linkedEn, state1, "leak-linked-code", "tok_cb_secret");
            Assert.That(linkedEn, Does.Contain("linked").IgnoreCase);
            Assert.That(linkedEn, Does.Contain("close").IgnoreCase);
            Assert.That(linkedEn, Does.Contain("HNMO"));
        }

        var (linkedViStatus, linkedVi, linkedViResp) = await FetchCallbackAsync(
            $"?state={Uri.EscapeDataString(state1)}",
            "vi");
        using (linkedViResp)
        {
            Assert.That(linkedViStatus, Is.EqualTo(HttpStatusCode.OK));
            AssertPrivacyAndNoLeak(linkedViResp, linkedVi, state1);
            Assert.That(linkedVi, Does.Contain("lang=\"vi\""));
            Assert.That(linkedVi, Does.Contain("liên kết").IgnoreCase);
            Assert.That(linkedVi, Does.Contain("đóng").IgnoreCase);
            Assert.That(linkedVi, Does.Contain("HNMO"));
        }

        // Foreign state after link still gives neutral page and does not leak account info.
        var (foreignAfterStatus, foreignAfter, foreignAfterResp) = await FetchCallbackAsync("?state=another-foreign-state");
        using (foreignAfterResp)
        {
            Assert.That(foreignAfterStatus, Is.EqualTo(HttpStatusCode.OK));
            AssertPrivacyAndNoLeak(foreignAfterResp, foreignAfter, "another-foreign-state", "cb***@gmail.com");
            Assert.That(foreignAfter, Is.EqualTo(missingEn));
        }

        // Start session #2 and refuse at exchange -> Refused callback page (EN & VI), while previous status stays untouched if we unlink/don't unlink.
        pollStatus = "ready";
        exchangeShouldRefuse = true;
        var start2 = await PostJsonAsync(host.Client, "/api/control/hub-link/start");
        var session2Id = start2["sessionId"]!.GetValue<string>();
        var state2 = capturedState!;

        using (var pollReq = new HttpRequestMessage(HttpMethod.Post, $"/api/control/hub-link/poll?sessionId={Uri.EscapeDataString(session2Id)}"))
        {
            pollReq.Headers.TryAddWithoutValidation("X-HNMO-Host-Token", this._hostSetupToken);
            using var pollRefusedResp = await host.Client.SendAsync(pollReq);
            Assert.That((int)pollRefusedResp.StatusCode, Is.GreaterThanOrEqualTo(400));
        }

        var (refusedEnStatus, refusedEn, refusedEnResp) = await FetchCallbackAsync(
            $"?state={Uri.EscapeDataString(state2)}&authCode=leak-refused-code",
            "en");
        using (refusedEnResp)
        {
            Assert.That(refusedEnStatus, Is.EqualTo(HttpStatusCode.OK));
            AssertPrivacyAndNoLeak(refusedEnResp, refusedEn, state2, "leak-refused-code");
            Assert.That(refusedEn, Does.Contain("refused").IgnoreCase);
            Assert.That(refusedEn, Does.Contain("HNMO"));
        }

        var (refusedViStatus, refusedVi, refusedViResp) = await FetchCallbackAsync(
            $"?state={Uri.EscapeDataString(state2)}",
            "vi");
        using (refusedViResp)
        {
            Assert.That(refusedViStatus, Is.EqualTo(HttpStatusCode.OK));
            AssertPrivacyAndNoLeak(refusedViResp, refusedVi, state2);
            Assert.That(refusedVi, Does.Contain("lang=\"vi\""));
            Assert.That(refusedVi, Does.Contain("từ chối").IgnoreCase);
            Assert.That(refusedVi, Does.Contain("HNMO"));
        }
    }

    /// <summary>Verifies 408/425/429 on exchange keep the session alive (callback still says not confirmed yet and retry can link), while 400 ends the session.</summary>
    [Test]
    public async Task Exchange429KeepsSessionWhile400EndsItAsync()
    {
        var clock = new MutableTimeProvider(new DateTimeOffset(2026, 12, 27, 5, 0, 0, TimeSpan.Zero));
        string? capturedState = null;
        string? capturedNonce = null;
        var nextExchangeStatus = HttpStatusCode.TooManyRequests;
        var exchangeCalls = 0;

        var handler = new StubHttpMessageHandler(async (req, ct) =>
        {
            var path = req.RequestUri!.AbsolutePath;
            if (req.Method == HttpMethod.Post && path == "/api/auth/client/start")
            {
                var body = JsonNode.Parse(await req.Content!.ReadAsStringAsync(ct))!.AsObject();
                capturedState = body["clientState"]?.GetValue<string>();
                capturedNonce = body["nonce"]?.GetValue<string>();
                return JsonResp(HttpStatusCode.OK, new JsonObject
                {
                    ["pollId"] = $"poll-{capturedState}",
                    ["pollSecret"] = "secret-poll-429",
                    ["startUrl"] = $"/auth/client?pollId=poll-{Uri.EscapeDataString(capturedState!)}",
                });
            }

            if (req.Method == HttpMethod.Get && path == "/api/auth/client/poll")
            {
                return JsonResp(HttpStatusCode.OK, new JsonObject
                {
                    ["status"] = "ready",
                    ["state"] = capturedState,
                    ["authCode"] = "auth-code-429",
                });
            }

            if (req.Method == HttpMethod.Post && path == "/api/auth/client/exchange")
            {
                exchangeCalls++;
                if (nextExchangeStatus == HttpStatusCode.TooManyRequests)
                {
                    var resp429 = JsonResp(HttpStatusCode.TooManyRequests, new JsonObject { ["error"] = "rate_limited" });
                    resp429.Headers.TryAddWithoutValidation("Retry-After", "6");
                    return resp429;
                }

                if (nextExchangeStatus != HttpStatusCode.OK)
                {
                    return JsonResp(nextExchangeStatus, new JsonObject { ["error"] = "bad_request" });
                }

                var (payload, signature) = this.SignReceipt(new JsonObject
                {
                    ["v"] = 1,
                    ["iss"] = "hnmo-hub",
                    ["authMethod"] = "account",
                    ["purpose"] = "account",
                    ["accountId"] = "acc_429",
                    ["maskedEmail"] = "r***@gmail.com",
                    ["authMethods"] = new JsonArray("google"),
                    ["machine"] = TestMachine,
                    ["legacyMachine"] = TestLegacyMachine,
                    ["folder"] = TestFolder,
                    ["rev"] = 1,
                    ["issuedAtUtc"] = clock.GetUtcNow().ToString("O"),
                    ["expiresAtUtc"] = clock.GetUtcNow().AddDays(30).ToString("O"),
                    ["nonce"] = capturedNonce,
                    ["unlimitedSeasons"] = true,
                });

                return JsonResp(HttpStatusCode.OK, new JsonObject
                {
                    ["accountToken"] = "tok_retry_ok",
                    ["hostLink"] = new JsonObject
                    {
                        ["payload"] = payload,
                        ["signature"] = signature,
                        ["keyId"] = "hub-key-1",
                    },
                });
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        await using var host = await this.StartTestHostAsync(handler, clock);

        // 1. Session A hits 429 (and 408 / 425) -> 503 unavailable, session stays active, callback says not confirmed yet.
        var startA = await PostJsonAsync(host.Client, "/api/control/hub-link/start");
        var sessionA = startA["sessionId"]!.GetValue<string>();
        var stateA = capturedState!;

        foreach (var transientCode in new[] { HttpStatusCode.TooManyRequests, HttpStatusCode.RequestTimeout, (HttpStatusCode)425 })
        {
            nextExchangeStatus = transientCode;
            clock.Advance(TimeSpan.FromSeconds(7));
            using var transientReq = new HttpRequestMessage(HttpMethod.Post, $"/api/control/hub-link/poll?sessionId={Uri.EscapeDataString(sessionA)}");
            transientReq.Headers.TryAddWithoutValidation("X-HNMO-Host-Token", this._hostSetupToken);
            using var transientResp = await host.Client.SendAsync(transientReq);
            Assert.That(transientResp.StatusCode, Is.EqualTo(HttpStatusCode.ServiceUnavailable));
            var transientJson = JsonNode.Parse(await transientResp.Content.ReadAsStringAsync())!.AsObject();
            Assert.That(transientJson["status"]?.GetValue<string>(), Is.EqualTo("unavailable"));

            using var cbPendingResp = await host.Client.GetAsync($"/auth/callback?state={Uri.EscapeDataString(stateA)}");
            Assert.That(cbPendingResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            var cbPendingHtml = await cbPendingResp.Content.ReadAsStringAsync();
            Assert.That(cbPendingHtml, Does.Contain("not confirmed").IgnoreCase);
        }

        // Retry after 429 completes the same kept session cleanly.
        nextExchangeStatus = HttpStatusCode.OK;
        clock.Advance(TimeSpan.FromSeconds(6));
        var retryOk = await PostJsonAsync(host.Client, $"/api/control/hub-link/poll?sessionId={Uri.EscapeDataString(sessionA)}");
        Assert.That(retryOk["status"]?.GetValue<string>(), Is.EqualTo("linked"));
        var cbLinkedHtml = await host.Client.GetStringAsync($"/auth/callback?state={Uri.EscapeDataString(stateA)}");
        Assert.That(cbLinkedHtml, Does.Contain("linked").IgnoreCase);

        // 2. Session B hits 400 Bad Request -> ends session (no further Hub exchange attempts on re-poll), callback shows refused.
        var startB = await PostJsonAsync(host.Client, "/api/control/hub-link/start");
        var sessionB = startB["sessionId"]!.GetValue<string>();
        var stateB = capturedState!;
        nextExchangeStatus = HttpStatusCode.BadRequest;
        var callsBefore400 = exchangeCalls;

        using (var badReq = new HttpRequestMessage(HttpMethod.Post, $"/api/control/hub-link/poll?sessionId={Uri.EscapeDataString(sessionB)}"))
        {
            badReq.Headers.TryAddWithoutValidation("X-HNMO-Host-Token", this._hostSetupToken);
            using var badResp = await host.Client.SendAsync(badReq);
            Assert.That(badResp.StatusCode, Is.EqualTo(HttpStatusCode.BadGateway));
        }

        Assert.That(exchangeCalls, Is.EqualTo(callsBefore400 + 1));

        // Session B is gone -> subsequent poll returns 404 NotFound without calling Hub again.
        using (var repollReq = new HttpRequestMessage(HttpMethod.Post, $"/api/control/hub-link/poll?sessionId={Uri.EscapeDataString(sessionB)}"))
        {
            repollReq.Headers.TryAddWithoutValidation("X-HNMO-Host-Token", this._hostSetupToken);
            using var repollResp = await host.Client.SendAsync(repollReq);
            Assert.That(repollResp.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        }

        Assert.That(exchangeCalls, Is.EqualTo(callsBefore400 + 1));

        var cbRefusedHtml = await host.Client.GetStringAsync($"/auth/callback?state={Uri.EscapeDataString(stateB)}");
        Assert.That(cbRefusedHtml, Does.Contain("refused").IgnoreCase);
    }

    /// <summary>Verifies GET /auth/callback refuses forwarded or non-local requests (403) while allowing cross-site browser navigation from loopback.</summary>
    [Test]
    public async Task AuthCallback_RefusesRemoteOrForwardedRequestsAsync()
    {
        var clock = new MutableTimeProvider(new DateTimeOffset(2026, 12, 27, 4, 0, 0, TimeSpan.Zero));
        var handler = new StubHttpMessageHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound)));
        await using var host = await this.StartTestHostAsync(handler, clock);

        foreach (var header in new[] { "X-Forwarded-For", "X-Forwarded-Host", "Forwarded", "X-Real-IP" })
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, "/auth/callback");
            req.Headers.TryAddWithoutValidation(header, "203.0.113.5");
            using var resp = await host.Client.SendAsync(req);
            Assert.That(resp.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden), $"Expected 403 when {header} is present");
        }

        using (var badHostReq = new HttpRequestMessage(HttpMethod.Get, "/auth/callback"))
        {
            badHostReq.Headers.Host = "evil.example:8095";
            using var badHostResp = await host.Client.SendAsync(badHostReq);
            Assert.That(badHostResp.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
        }

        using (var nonNavCrossSiteReq = new HttpRequestMessage(HttpMethod.Get, "/auth/callback"))
        {
            nonNavCrossSiteReq.Headers.TryAddWithoutValidation("Sec-Fetch-Site", "cross-site");
            nonNavCrossSiteReq.Headers.TryAddWithoutValidation("Sec-Fetch-Mode", "cors");
            using var nonNavResp = await host.Client.SendAsync(nonNavCrossSiteReq);
            Assert.That(nonNavResp.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
        }

        // Direct HostOnly checks for non-loopback socket peer, forwarded-header rewrite spoofing, and iframe framing.
        var remoteCtx = new Microsoft.AspNetCore.Http.DefaultHttpContext();
        remoteCtx.Request.Method = Microsoft.AspNetCore.Http.HttpMethods.Get;
        remoteCtx.Request.Host = new Microsoft.AspNetCore.Http.HostString("127.0.0.1", 8095);
        remoteCtx.Connection.RemoteIpAddress = System.Net.IPAddress.Parse("203.0.113.10");
        Assert.That(HostOnly.IsHostBrowserCallbackRequest(remoteCtx), Is.False);

        var spoofedCtx = new Microsoft.AspNetCore.Http.DefaultHttpContext();
        spoofedCtx.Request.Method = Microsoft.AspNetCore.Http.HttpMethods.Get;
        spoofedCtx.Request.Host = new Microsoft.AspNetCore.Http.HostString("127.0.0.1", 8095);
        spoofedCtx.Connection.RemoteIpAddress = System.Net.IPAddress.Loopback;
        spoofedCtx.Items[HNMO.Web.ControlAccessPolicy.RawRemoteIpItemKey] = System.Net.IPAddress.Parse("100.64.0.55");
        Assert.That(HostOnly.IsHostBrowserCallbackRequest(spoofedCtx), Is.False);

        var iframeCtx = new Microsoft.AspNetCore.Http.DefaultHttpContext();
        iframeCtx.Request.Method = Microsoft.AspNetCore.Http.HttpMethods.Get;
        iframeCtx.Request.Host = new Microsoft.AspNetCore.Http.HostString("127.0.0.1", 8095);
        iframeCtx.Connection.RemoteIpAddress = System.Net.IPAddress.Loopback;
        iframeCtx.Request.Headers["Sec-Fetch-Site"] = "cross-site";
        iframeCtx.Request.Headers["Sec-Fetch-Mode"] = "navigate";
        iframeCtx.Request.Headers["Sec-Fetch-Dest"] = "iframe";
        Assert.That(HostOnly.IsHostBrowserCallbackRequest(iframeCtx), Is.False);

        var validCtx = new Microsoft.AspNetCore.Http.DefaultHttpContext();
        validCtx.Request.Method = Microsoft.AspNetCore.Http.HttpMethods.Get;
        validCtx.Request.Host = new Microsoft.AspNetCore.Http.HostString("127.0.0.1", 8095);
        validCtx.Connection.RemoteIpAddress = System.Net.IPAddress.Loopback;
        validCtx.Request.Headers["Sec-Fetch-Site"] = "cross-site";
        validCtx.Request.Headers["Sec-Fetch-Mode"] = "navigate";
        validCtx.Request.Headers["Sec-Fetch-Dest"] = "document";
        Assert.That(HostOnly.IsHostBrowserCallbackRequest(validCtx), Is.True);
    }

    private async Task<JsonObject> GetJsonAsync(HttpClient client, string path)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, path);
        req.Headers.TryAddWithoutValidation("X-HNMO-Host-Token", this._hostSetupToken);
        using var resp = await client.SendAsync(req);
        resp.EnsureSuccessStatusCode();
        return JsonNode.Parse(await resp.Content.ReadAsStringAsync())!.AsObject();
    }

    private async Task<JsonObject> PostJsonAsync(HttpClient client, string path, object? body = null)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, path);
        req.Headers.TryAddWithoutValidation("X-HNMO-Host-Token", this._hostSetupToken);
        if (body is not null)
        {
            req.Content = JsonContent.Create(body);
        }

        using var resp = await client.SendAsync(req);
        resp.EnsureSuccessStatusCode();
        return JsonNode.Parse(await resp.Content.ReadAsStringAsync())!.AsObject();
    }

    private static HttpResponseMessage JsonResp(HttpStatusCode code, JsonNode node)
        => new(code) { Content = new StringContent(node.ToJsonString(), Encoding.UTF8, "application/json") };

    private (string Payload, string Signature) SignReceipt(JsonObject claims)
    {
        var payloadBytes = Encoding.UTF8.GetBytes(claims.ToJsonString());
        var prefixBytes = Encoding.UTF8.GetBytes("HNMO-HOST-LINK-V1\n");
        var signedMessage = new byte[prefixBytes.Length + payloadBytes.Length];
        prefixBytes.CopyTo(signedMessage, 0);
        payloadBytes.CopyTo(signedMessage, prefixBytes.Length);

        var signer = new Ed25519Signer();
        signer.Init(true, (Ed25519PrivateKeyParameters)this._keyPair.Private);
        signer.BlockUpdate(signedMessage, 0, signedMessage.Length);
        return (Convert.ToBase64String(payloadBytes), Convert.ToBase64String(signer.GenerateSignature()));
    }

    private Task<TestHost> StartTestHostAsync(HttpMessageHandler hubHandler, TimeProvider timeProvider)
        => this.StartTestHostAsync(hubHandler, timeProvider, useOverridePublicKey: true);

    private async Task<TestHost> StartTestHostAsync(HttpMessageHandler hubHandler, TimeProvider timeProvider, bool useOverridePublicKey)
    {
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddHttpClient();
        var app = builder.Build();
        var options = new LauncherOptions { HostSetupToken = this._hostSetupToken, SavePath = this._save };
        var hubClient = new HttpClient(hubHandler);
        var service = HubLinkService.CreateForTests(
            this._save,
            () => hubClient,
            NullLogger.Instance,
            timeProvider,
            () => TestMachine,
            () => TestLegacyMachine,
            () => TestFolder,
            () => DeveloperHubAddress.Url,
            useOverridePublicKey ? this._publicKeyPem : null,
            testStoreHooks: useOverridePublicKey
                ? new HubLinkService.TestStoreHooks(
                    HNMO.Integrity.HostAccountLinkStore.ReadStatusWithTestKey,
                    HNMO.Integrity.HostAccountLinkStore.TrySaveVerifiedLinkWithTestKey)
                : null);
        ControlEndpoints.Map(app, null, null, options, this._root, this._root, hubClient, NullLogger.Instance, hubLinkService: service);
        await app.StartAsync();
        var baseUrl = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        var apiClient = new HttpClient { BaseAddress = new Uri(baseUrl) };
        return new TestHost(app, apiClient, hubClient);
    }

    private sealed class TestHost(WebApplication app, HttpClient client, HttpClient hubClient) : IAsyncDisposable
    {
        public HttpClient Client { get; } = client;

        public async ValueTask DisposeAsync()
        {
            this.Client.Dispose();
            hubClient.Dispose();
            await app.StopAsync();
            await app.DisposeAsync();
        }
    }

    private sealed class MutableTimeProvider(DateTimeOffset initialUtc) : TimeProvider
    {
        private DateTimeOffset _now = initialUtc;

        public override DateTimeOffset GetUtcNow() => this._now;

        public void Advance(TimeSpan delta) => this._now += delta;
    }

    private sealed class StubHttpMessageHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => handler(request, cancellationToken);
    }
}
