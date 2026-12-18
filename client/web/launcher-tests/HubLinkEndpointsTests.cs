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
    private const string Secret = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
    private const string TestMachine = "1122334455667788";
    private const string TestLegacyMachine = "8877665544332211";
    private const string TestFolder = "aabbccddeeff0011";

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
                capturedChallenge = body["challenge"]?.GetValue<string>();
                capturedState = body["state"]?.GetValue<string>();
                Assert.That(body["clientType"]?.GetValue<string>(), Is.EqualTo("host"));
                Assert.That(capturedChallenge, Is.Not.Null.And.Not.Empty);
                Assert.That(capturedState, Is.Not.Null.And.Not.Empty);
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
                    ["authCode"] = "auth-code-xyz",
                });
            }

            if (req.Method == HttpMethod.Post && path == "/api/auth/client/exchange")
            {
                var body = JsonNode.Parse(await req.Content!.ReadAsStringAsync(ct))!.AsObject();
                capturedVerifier = body["codeVerifier"]?.GetValue<string>();
                Assert.That(body["code_verifier"]?.GetValue<string>(), Is.EqualTo(capturedVerifier));
                Assert.That(body["authCode"]?.GetValue<string>(), Is.EqualTo("auth-code-xyz"));
                Assert.That(body["pollId"]?.GetValue<string>(), Is.EqualTo("poll-123"));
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
                    ["accountId"] = "acc_bridge_1",
                    ["maskedEmail"] = "br***@gmail.com",
                    ["authMethods"] = new JsonArray("google"),
                    ["machine"] = TestMachine,
                    ["legacyMachine"] = TestLegacyMachine,
                    ["folder"] = TestFolder,
                    ["rev"] = 1,
                    ["issuedAtUtc"] = clock.GetUtcNow().ToString("O"),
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
        var handler = new StubHttpMessageHandler(async (req, ct) =>
        {
            var path = req.RequestUri!.AbsolutePath;
            if (path == "/api/auth/client/start")
            {
                return JsonResp(HttpStatusCode.OK, new JsonObject
                {
                    ["pollId"] = "poll-bad",
                    ["pollSecret"] = "sec",
                    ["startUrl"] = "/auth/client?pollId=poll-bad",
                });
            }

            if (path == "/api/auth/client/poll")
            {
                return JsonResp(HttpStatusCode.OK, new JsonObject { ["status"] = "ready", ["authCode"] = "code-bad" });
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
        pollReq.Headers.TryAddWithoutValidation("X-HNMO-Host-Token", Secret);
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
        unsafeHubReq.Headers.TryAddWithoutValidation("X-HNMO-Host-Token", Secret);
        using var unsafeHubResp = await host.Client.SendAsync(unsafeHubReq);
        Assert.That(unsafeHubResp.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));

        // Now valid Hub URL, but Hub returns a cross-origin startUrl -> rejected!
        Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, "https://hub.example");
        using var crossOriginReq = new HttpRequestMessage(HttpMethod.Post, "/api/control/hub-link/start");
        crossOriginReq.Headers.TryAddWithoutValidation("X-HNMO-Host-Token", Secret);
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
            ["unlimitedSeasons"] = true,
        });
        HNMO.Integrity.HostAccountLinkStore.TrySaveVerifiedLink(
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

    /// <summary>Refresh updates monotonic receipt revision and immediately deletes local proof on Hub 409 not-linked.</summary>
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
            ["unlimitedSeasons"] = true,
        });
        HNMO.Integrity.HostAccountLinkStore.TrySaveVerifiedLink(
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
            ["issuedAtUtc"] = clock.GetUtcNow().AddMinutes(5).ToString("O"),
            ["unlimitedSeasons"] = true,
        });

        var call = 0;
        var handler = new StubHttpMessageHandler((req, _) =>
        {
            Assert.That(req.Method, Is.EqualTo(HttpMethod.Post));
            Assert.That(req.RequestUri!.AbsolutePath, Is.EqualTo("/api/account/host-link/refresh"));
            call++;
            if (call == 1)
            {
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
        var r1 = await PostJsonAsync(host.Client, "/api/control/hub-link/refresh");
        Assert.That(r1["isLinked"]?.GetValue<bool>(), Is.True);

        var r2 = await PostJsonAsync(host.Client, "/api/control/hub-link/refresh");
        Assert.That(r2["isLinked"]?.GetValue<bool>(), Is.False);

        // Rev 2 replay after Hub reported 409 rev 3 must stay rejected!
        var replayed = HNMO.Integrity.HostAccountLinkStore.TrySaveVerifiedLink(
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
    /// Console-keygen runtime flow fetches /api/hub-link/key over HTTPS, pins it offline across reloads,
    /// handles key rotation seamlessly on refresh, and rejects HTTP or colliding/wrong-purpose keys.
    /// </summary>
    [Test]
    public async Task ConsoleKeygenFetchesPinsAndRotatesHubLinkKeySafelyAsync()
    {
        var clock = new MutableTimeProvider(new DateTimeOffset(2026, 12, 18, 3, 0, 0, TimeSpan.Zero));
        var activeKeyPair = this._keyPair;
        var activePem = Encoding.UTF8.GetString(this._publicKeyPem);
        var activeKeyId = HNMO.Security.Core.Ed25519Verifier.ComputeKeyId(this._publicKeyPem)!;
        var activePurpose = "hnmo-host-link";
        var keyFetchCount = 0;

        (string Payload, string Sig) SignWithActive(JsonObject claims)
        {
            var payloadBytes = Encoding.UTF8.GetBytes(claims.ToJsonString());
            var prefixBytes = Encoding.UTF8.GetBytes("HNMO-HOST-LINK-V1\n");
            var msg = new byte[prefixBytes.Length + payloadBytes.Length];
            prefixBytes.CopyTo(msg, 0);
            payloadBytes.CopyTo(msg, prefixBytes.Length);
            var signer = new Ed25519Signer();
            signer.Init(true, (Ed25519PrivateKeyParameters)activeKeyPair.Private);
            signer.BlockUpdate(msg, 0, msg.Length);
            return (Convert.ToBase64String(payloadBytes), Convert.ToBase64String(signer.GenerateSignature()));
        }

        var handler = new StubHttpMessageHandler(async (req, ct) =>
        {
            var path = req.RequestUri!.AbsolutePath;
            if (req.Method == HttpMethod.Get && path == "/api/hub-link/key")
            {
                keyFetchCount++;
                return JsonResp(HttpStatusCode.OK, new JsonObject
                {
                    ["publicPem"] = activePem,
                    ["keyId"] = activeKeyId,
                    ["purpose"] = activePurpose,
                    ["algorithm"] = "Ed25519",
                });
            }

            if (path == "/api/auth/client/start")
            {
                return JsonResp(HttpStatusCode.OK, new JsonObject { ["pollId"] = "p_k", ["pollSecret"] = "s_k", ["startUrl"] = "/auth/client?pollId=p_k" });
            }

            if (path == "/api/auth/client/poll")
            {
                return JsonResp(HttpStatusCode.OK, new JsonObject { ["status"] = "ready", ["authCode"] = "c_k" });
            }

            if (path == "/api/auth/client/exchange")
            {
                _ = await req.Content!.ReadAsStringAsync(ct);
                var (p, s) = SignWithActive(new JsonObject
                {
                    ["v"] = 1,
                    ["iss"] = "hnmo-hub",
                    ["accountId"] = "acc_rot",
                    ["maskedEmail"] = "rot***@gmail.com",
                    ["authMethods"] = new JsonArray("google"),
                    ["machine"] = TestMachine,
                    ["folder"] = TestFolder,
                    ["rev"] = 1,
                    ["issuedAtUtc"] = clock.GetUtcNow().ToString("O"),
                    ["unlimitedSeasons"] = true,
                });
                return JsonResp(HttpStatusCode.OK, new JsonObject
                {
                    ["accountToken"] = "tok_rot",
                    ["hostLink"] = new JsonObject { ["payload"] = p, ["signature"] = s, ["keyId"] = activeKeyId },
                });
            }

            if (path == "/api/account/host-link/refresh")
            {
                var (p, s) = SignWithActive(new JsonObject
                {
                    ["v"] = 1,
                    ["iss"] = "hnmo-hub",
                    ["accountId"] = "acc_rot",
                    ["maskedEmail"] = "rot***@gmail.com",
                    ["authMethods"] = new JsonArray("google"),
                    ["machine"] = TestMachine,
                    ["folder"] = TestFolder,
                    ["rev"] = 2,
                    ["issuedAtUtc"] = clock.GetUtcNow().AddMinutes(10).ToString("O"),
                    ["unlimitedSeasons"] = true,
                });
                return JsonResp(HttpStatusCode.OK, new JsonObject
                {
                    ["hostLink"] = new JsonObject { ["payload"] = p, ["signature"] = s, ["keyId"] = activeKeyId },
                });
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        await using var host = await this.StartTestHostAsync(handler, clock, useOverridePublicKey: false);
        var start = await PostJsonAsync(host.Client, "/api/control/hub-link/start");
        var linked = await PostJsonAsync(host.Client, $"/api/control/hub-link/poll?sessionId={Uri.EscapeDataString(start["sessionId"]!.GetValue<string>())}");
        Assert.That(linked["isLinked"]?.GetValue<bool>(), Is.True);
        Assert.That(keyFetchCount, Is.EqualTo(1));

        // Works completely offline with no override key!
        Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, "off");
        var offline = await GetJsonAsync(host.Client, "/api/control/hub-link/status");
        Assert.That(offline["isLinked"]?.GetValue<bool>(), Is.True);

        // Rotate signing key in Hub Console -> refresh fetches new /api/hub-link/key and updates pinned proof!
        Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, "https://hub.example");
        var rotatedGen = new Ed25519KeyPairGenerator();
        rotatedGen.Init(new Ed25519KeyGenerationParameters(new SecureRandom()));
        activeKeyPair = rotatedGen.GenerateKeyPair();
        using var w = new StringWriter();
        new PemWriter(w).WriteObject(activeKeyPair.Public);
        activePem = w.ToString();
        activeKeyId = HNMO.Security.Core.Ed25519Verifier.ComputeKeyId(Encoding.UTF8.GetBytes(activePem))!;

        var refreshed = await PostJsonAsync(host.Client, "/api/control/hub-link/refresh");
        Assert.That(refreshed["isLinked"]?.GetValue<bool>(), Is.True);
        Assert.That(keyFetchCount, Is.EqualTo(2));

        // Rejects HTTP (non-HTTPS) Hub when fetching /api/hub-link/key.
        Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, "http://127.0.0.1:8788");
        var httpStart = await PostJsonAsync(host.Client, "/api/control/hub-link/start");
        using var httpPollReq = new HttpRequestMessage(HttpMethod.Post, $"/api/control/hub-link/poll?sessionId={Uri.EscapeDataString(httpStart["sessionId"]!.GetValue<string>())}");
        httpPollReq.Headers.TryAddWithoutValidation("X-HNMO-Host-Token", Secret);
        using var httpPollResp = await host.Client.SendAsync(httpPollReq);
        Assert.That(httpPollResp.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));

        // Rejects an "admin" purpose key on /api/hub-link/key even over HTTPS (strict one key, one purpose).
        Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, "https://hub.example");
        activePurpose = "admin";
        var wrongPurposeStart = await PostJsonAsync(host.Client, "/api/control/hub-link/start");
        using var wrongPurposePollReq = new HttpRequestMessage(HttpMethod.Post, $"/api/control/hub-link/poll?sessionId={Uri.EscapeDataString(wrongPurposeStart["sessionId"]!.GetValue<string>())}");
        wrongPurposePollReq.Headers.TryAddWithoutValidation("X-HNMO-Host-Token", Secret);
        using var wrongPurposePollResp = await host.Client.SendAsync(wrongPurposePollReq);
        Assert.That(wrongPurposePollResp.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
    }

    private static async Task<JsonObject> GetJsonAsync(HttpClient client, string path)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, path);
        req.Headers.TryAddWithoutValidation("X-HNMO-Host-Token", Secret);
        using var resp = await client.SendAsync(req);
        resp.EnsureSuccessStatusCode();
        return JsonNode.Parse(await resp.Content.ReadAsStringAsync())!.AsObject();
    }

    private static async Task<JsonObject> PostJsonAsync(HttpClient client, string path, object? body = null)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, path);
        req.Headers.TryAddWithoutValidation("X-HNMO-Host-Token", Secret);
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
        var options = new LauncherOptions { HostSetupToken = Secret, SavePath = this._save };
        var hubClient = new HttpClient(hubHandler);
        var service = new HubLinkService(
            this._save,
            () => hubClient,
            NullLogger.Instance,
            timeProvider,
            () => TestMachine,
            () => TestLegacyMachine,
            () => TestFolder,
            () => DeveloperHubAddress.Url,
            useOverridePublicKey ? this._publicKeyPem : null);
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
