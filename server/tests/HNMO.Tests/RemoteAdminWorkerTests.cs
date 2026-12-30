// <copyright file="RemoteAdminWorkerTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using HNMO.Interfaces;
using HNMO.Startup;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using NUnit.Framework;
using Org.BouncyCastle.Crypto;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.OpenSsl;
using Org.BouncyCastle.Security;

/// <summary>
/// Unit and integration tests for <see cref="RemoteAdminWorker"/> (<c>RHA-AE-01</c>).
/// </summary>
[TestFixture]
public class RemoteAdminWorkerTests
{
    private AsymmetricCipherKeyPair _keyPair = null!;
    private byte[] _publicKeyPem = null!;
    private StubTimeProvider _timeProvider = null!;

    /// <summary>Generates a fresh Ed25519 keypair and clock for each test.</summary>
    [SetUp]
    public void SetUp()
    {
        var generator = new Ed25519KeyPairGenerator();
        generator.Init(new Ed25519KeyGenerationParameters(new SecureRandom()));
        this._keyPair = generator.GenerateKeyPair();
        using var writer = new StringWriter();
        new PemWriter(writer).WriteObject(this._keyPair.Public);
        this._publicKeyPem = Encoding.UTF8.GetBytes(writer.ToString());
        this._timeProvider = new StubTimeProvider(new DateTimeOffset(2026, 12, 30, 12, 0, 0, TimeSpan.Zero));
    }

    /// <summary>Ensures default configuration and appsettings.json keep RemoteAdmin disabled fail-closed.</summary>
    [Test]
    public async Task DefaultConfiguration_IsFailClosedOffAndMakesZeroNetworkCallsAsync()
    {
        var prevEnv = Environment.GetEnvironmentVariable(RemoteAdminWorker.EnabledEnvironmentVariable);
        try
        {
            Environment.SetEnvironmentVariable(RemoteAdminWorker.EnabledEnvironmentVariable, null);

            var emptyConfig = new ConfigurationBuilder().Build();
            Assert.That(RemoteAdminWorker.IsEnabled(emptyConfig), Is.False);

            var appSettingsPath = Path.Combine(AppContext.BaseDirectory, "appsettings.json");
            if (File.Exists(appSettingsPath))
            {
                var appConfig = new ConfigurationBuilder().AddJsonFile(appSettingsPath, optional: false).Build();
                Assert.That(RemoteAdminWorker.IsEnabled(appConfig), Is.False, "appsettings.json must default RemoteAdmin:Enabled to false.");
            }

            var handler = new RecordingHttpHandler(_ => new HttpResponseMessage(HttpStatusCode.OK));
            using var httpClient = new HttpClient(handler);
            var worker = this.CreateWorker(emptyConfig, httpClient, "https://hub.example.test");

            var executed = await worker.PollOnceAsync(CancellationToken.None).ConfigureAwait(false);
            Assert.That(executed, Is.Zero);
            Assert.That(handler.Requests, Is.Empty);
        }
        finally
        {
            Environment.SetEnvironmentVariable(RemoteAdminWorker.EnabledEnvironmentVariable, prevEnv);
        }
    }

    /// <summary>Ensures HNMO_DEVELOPER_HUB=off (empty URL) and non-HTTPS URLs fail silently without network calls.</summary>
    [TestCase("")]
    [TestCase("http://insecure.example.test")]
    public async Task DisabledOrNonHttpsHubUrl_FailsSilentlyWithZeroRequestsAsync(string hubUrl)
    {
        var handler = new RecordingHttpHandler(_ => new HttpResponseMessage(HttpStatusCode.OK));
        using var httpClient = new HttpClient(handler);
        var worker = this.CreateWorker(EnabledConfig(), httpClient, hubUrl);

        var executed = await worker.PollOnceAsync(CancellationToken.None).ConfigureAwait(false);
        Assert.That(executed, Is.Zero);
        Assert.That(handler.Requests, Is.Empty);
    }

    /// <summary>Ensures unreachable Hub fails silently and triggers exponential backoff.</summary>
    [Test]
    public async Task UnreachableHub_FailsSilentlyAndIncreasesBackoffAsync()
    {
        var handler = new RecordingHttpHandler(_ => throw new HttpRequestException("hub unreachable"));
        using var httpClient = new HttpClient(handler);
        var worker = this.CreateWorker(EnabledConfig(), httpClient, "https://hub.example.test");

        Assert.That(worker.CurrentDelay, Is.EqualTo(RemoteAdminWorker.ActivePollInterval));
        var executed = await worker.PollOnceAsync(CancellationToken.None).ConfigureAwait(false);
        Assert.That(executed, Is.Zero);
        Assert.That(worker.CurrentDelay, Is.EqualTo(TimeSpan.FromSeconds(30)));

        await worker.PollOnceAsync(CancellationToken.None).ConfigureAwait(false);
        Assert.That(worker.CurrentDelay, Is.EqualTo(TimeSpan.FromSeconds(60)));
    }

    /// <summary>Verifies Ed25519 signature and doc-* keyId prefix enforcement.</summary>
    [Test]
    public void Ed25519Verification_AcceptsValidDocKeyAndRejectsTamperedOrNonDocKey()
    {
        var worker = this.CreateWorker(EnabledConfig(), new HttpClient(new RecordingHttpHandler(_ => new HttpResponseMessage(HttpStatusCode.OK))));
        var payload = this.NewPayload("cmd-1", "status_telemetry", "nonce-1", 60);
        var validEnvelope = this.SignEnvelope("doc-2026-01", payload);

        var (parsed, reason) = worker.VerifyAndParseEnvelope(validEnvelope, this._timeProvider.GetUtcNow());
        Assert.That(parsed, Is.Not.Null);
        Assert.That(reason, Is.Null);

        var nonDocEnvelope = this.SignEnvelope("licence-2026-01", payload);
        var (nonDocParsed, nonDocReason) = worker.VerifyAndParseEnvelope(nonDocEnvelope, this._timeProvider.GetUtcNow());
        Assert.That(nonDocParsed, Is.Null);
        Assert.That(nonDocReason, Is.EqualTo("invalid_envelope"));

        var tampered = new RemoteAdminSignedEnvelope
        {
            KeyId = validEnvelope.KeyId,
            PayloadBase64 = validEnvelope.PayloadBase64,
            SignatureBase64 = Convert.ToBase64String(new byte[64]),
        };
        var (tamperedParsed, tamperedReason) = worker.VerifyAndParseEnvelope(tampered, this._timeProvider.GetUtcNow());
        Assert.That(tamperedParsed, Is.Null);
        Assert.That(tamperedReason, Is.EqualTo("invalid_signature"));
    }

    /// <summary>Rejects commands with TTL > 120s or expired timestamps.</summary>
    [Test]
    public void TtlValidation_RejectsOver120SecondsAndExpiredCommands()
    {
        var worker = this.CreateWorker(EnabledConfig(), new HttpClient(new RecordingHttpHandler(_ => new HttpResponseMessage(HttpStatusCode.OK))));

        var overTtl = this.SignEnvelope("doc-1", this.NewPayload("cmd-ttl", "status_telemetry", "nonce-ttl", 121));
        var (overParsed, overReason) = worker.VerifyAndParseEnvelope(overTtl, this._timeProvider.GetUtcNow());
        Assert.That(overParsed, Is.Not.Null);
        Assert.That(overReason, Is.EqualTo("ttl_exceeded"));

        var expiredPayload = this.NewPayload("cmd-exp", "status_telemetry", "nonce-exp", 30);
        expiredPayload.IssuedAtUtc = this._timeProvider.GetUtcNow().AddSeconds(-31);
        var expiredEnvelope = this.SignEnvelope("doc-1", expiredPayload);
        var (expParsed, expReason) = worker.VerifyAndParseEnvelope(expiredEnvelope, this._timeProvider.GetUtcNow());
        Assert.That(expParsed, Is.Not.Null);
        Assert.That(expReason, Is.EqualTo("expired"));
    }

    /// <summary>Rejects replayed nonces fail-closed.</summary>
    [Test]
    public void NonceReplay_RejectsDuplicateNonce()
    {
        var worker = this.CreateWorker(EnabledConfig(), new HttpClient(new RecordingHttpHandler(_ => new HttpResponseMessage(HttpStatusCode.OK))));
        var envelope = this.SignEnvelope("doc-1", this.NewPayload("cmd-n1", "status_telemetry", "nonce-dup", 60));

        var (_, firstReason) = worker.VerifyAndParseEnvelope(envelope, this._timeProvider.GetUtcNow());
        Assert.That(firstReason, Is.Null);

        var (secondParsed, secondReason) = worker.VerifyAndParseEnvelope(envelope, this._timeProvider.GetUtcNow());
        Assert.That(secondParsed, Is.Not.Null);
        Assert.That(secondReason, Is.EqualTo("nonce_replayed"));
    }

    /// <summary>Rejects unknown actions and posts a rejected ack.</summary>
    [Test]
    public async Task UnknownAction_IsRejectedAndAckedAsync()
    {
        var unknownEnvelope = this.SignEnvelope("doc-1", this.NewPayload("cmd-bad", "drop_database", "nonce-bad", 60));
        var pollJson = JsonSerializer.Serialize(new RemoteAdminPollResponse { Commands = [unknownEnvelope] });

        var handler = new RecordingHttpHandler(req =>
        {
            if (req.Method == HttpMethod.Get)
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(pollJson, Encoding.UTF8, "application/json"),
                };
            }

            return new HttpResponseMessage(HttpStatusCode.OK);
        });

        using var httpClient = new HttpClient(handler);
        var worker = this.CreateWorker(EnabledConfig(), httpClient);
        var executed = await worker.PollOnceAsync(CancellationToken.None).ConfigureAwait(false);

        Assert.That(executed, Is.Zero);
        var ackReq = handler.Requests.Single(r => r.Method == HttpMethod.Post);
        Assert.That(ackReq.Uri, Is.EqualTo("https://hub.example.test/api/remote-admin/ack"));
        var ack = JsonSerializer.Deserialize<RemoteAdminAckRequest>(ackReq.Body!)!;
        Assert.That(ack.CommandId, Is.EqualTo("cmd-bad"));
        Assert.That(ack.Status, Is.EqualTo("rejected"));
        Assert.That(ack.Reason, Is.EqualTo("unknown_action"));
    }

    /// <summary>Executes all 5 allowlisted actions, resets active poll delay, and posts executed acks.</summary>
    [Test]
    public async Task AllowlistedActions_ExecuteAndPostExecutedAcksAsync()
    {
        var gameServerMock = new Mock<IGameServer>();
        gameServerMock.Setup(s => s.SendGlobalMessageAsync(It.IsAny<string>(), It.IsAny<MessageType>())).Returns(ValueTask.CompletedTask);
        gameServerMock.Setup(s => s.DisconnectPlayerAsync("PlayerOne")).ReturnsAsync(true);
        var serverProviderMock = new Mock<IServerProvider>();
        serverProviderMock.Setup(p => p.Servers).Returns([gameServerMock.Object]);

        var restartMock = new Mock<IServerRestartService>();
        restartMock.Setup(r => r.IsSupported).Returns(true);
        restartMock.Setup(r => r.RequestRestartAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);

        string? toggledEvent = null;
        bool? toggledValue = null;

        var commands = new List<RemoteAdminSignedEnvelope>
        {
            this.SignEnvelope("doc-1", this.NewPayload("c1", "status_telemetry", "n1", 60)),
            this.SignEnvelope("doc-1", this.NewPayload("c2", "global_notice", "n2", 60, new() { ["message"] = "Event starts soon", ["messageType"] = "golden" })),
            this.SignEnvelope("doc-1", this.NewPayload("c3", "event_toggle", "n3", 60, new() { ["event"] = "BloodCastle", ["enabled"] = "true" })),
            this.SignEnvelope("doc-1", this.NewPayload("c4", "player_moderation", "n4", 60, new() { ["operation"] = "disconnect_player", ["target"] = "PlayerOne" })),
            this.SignEnvelope("doc-1", this.NewPayload("c5", "safe_restart", "n5", 60)),
        };

        var pollJson = JsonSerializer.Serialize(new RemoteAdminPollResponse { Commands = commands });
        var handler = new RecordingHttpHandler(req =>
            req.Method == HttpMethod.Get
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(pollJson, Encoding.UTF8, "application/json") }
                : new HttpResponseMessage(HttpStatusCode.OK));

        using var httpClient = new HttpClient(handler);
        var worker = new RemoteAdminWorker(
            EnabledConfig(),
            serverProviderMock.Object,
            restartMock.Object,
            NullLogger<RemoteAdminWorker>.Instance,
            this._timeProvider,
            httpClient,
            () => "https://hub.example.test",
            _ => this._publicKeyPem,
            (ev, en, _) =>
            {
                toggledEvent = ev;
                toggledValue = en;
                return Task.FromResult(true);
            });

        var executed = await worker.PollOnceAsync(CancellationToken.None).ConfigureAwait(false);

        Assert.That(executed, Is.EqualTo(5));
        Assert.That(worker.CurrentDelay, Is.EqualTo(RemoteAdminWorker.ActivePollInterval));
        gameServerMock.Verify(s => s.SendGlobalMessageAsync("Event starts soon", MessageType.GoldenCenter), Times.Once);
        gameServerMock.Verify(s => s.DisconnectPlayerAsync("PlayerOne"), Times.Once);
        restartMock.Verify(r => r.RequestRestartAsync(It.IsAny<CancellationToken>()), Times.Once);
        Assert.That(toggledEvent, Is.EqualTo("BloodCastle"));
        Assert.That(toggledValue, Is.True);

        var acks = handler.Requests
            .Where(r => r.Method == HttpMethod.Post)
            .Select(r => JsonSerializer.Deserialize<RemoteAdminAckRequest>(r.Body!)!)
            .ToList();
        Assert.That(acks, Has.Count.EqualTo(5));
        Assert.That(acks.All(a => a.Status == "executed"), Is.True);
    }

    /// <summary>Verifies all RemoteAdmin JSON DTOs have parameterless constructors and [JsonPropertyName] on every property.</summary>
    [Test]
    public void RemoteAdminDtos_AreObfuscarJsonSafe()
    {
        Type[] dtoTypes =
        [
            typeof(RemoteAdminPollResponse),
            typeof(RemoteAdminSignedEnvelope),
            typeof(RemoteAdminCommandPayload),
            typeof(RemoteAdminAckRequest),
        ];

        foreach (var type in dtoTypes)
        {
            Assert.That(type.GetConstructor(Type.EmptyTypes), Is.Not.Null, $"{type.Name} must have a parameterless constructor.");
            foreach (var prop in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                var attr = prop.GetCustomAttribute<JsonPropertyNameAttribute>();
                Assert.That(attr, Is.Not.Null, $"{type.Name}.{prop.Name} must carry [JsonPropertyName].");
                Assert.That(string.IsNullOrWhiteSpace(attr!.Name), Is.False);
            }
        }
    }

    private static IConfiguration EnabledConfig() =>
        new ConfigurationBuilder()
            .AddInMemoryCollection([new KeyValuePair<string, string?>("RemoteAdmin:Enabled", "true")])
            .Build();

    private RemoteAdminWorker CreateWorker(IConfiguration config, HttpClient httpClient, string hubUrl = "https://hub.example.test")
    {
        var servers = new Mock<IServerProvider>();
        servers.Setup(s => s.Servers).Returns([]);
        var restart = new Mock<IServerRestartService>();
        return new RemoteAdminWorker(
            config,
            servers.Object,
            restart.Object,
            NullLogger<RemoteAdminWorker>.Instance,
            this._timeProvider,
            httpClient,
            () => hubUrl,
            _ => this._publicKeyPem);
    }

    private RemoteAdminCommandPayload NewPayload(
        string commandId,
        string action,
        string nonce,
        int ttlSeconds,
        Dictionary<string, string>? parameters = null) =>
        new()
        {
            CommandId = commandId,
            Action = action,
            Nonce = nonce,
            IssuedAtUtc = this._timeProvider.GetUtcNow(),
            TtlSeconds = ttlSeconds,
            Parameters = parameters,
        };

    private RemoteAdminSignedEnvelope SignEnvelope(string keyId, RemoteAdminCommandPayload payload)
    {
        var payloadBytes = JsonSerializer.SerializeToUtf8Bytes(payload);
        var message = new byte[RemoteAdminWorker.DomainPrefixBytes.Length + payloadBytes.Length];
        RemoteAdminWorker.DomainPrefixBytes.CopyTo(message, 0);
        payloadBytes.CopyTo(message, RemoteAdminWorker.DomainPrefixBytes.Length);

        var signer = new Ed25519Signer();
        signer.Init(true, (Ed25519PrivateKeyParameters)this._keyPair.Private);
        signer.BlockUpdate(message, 0, message.Length);
        var signature = signer.GenerateSignature();

        return new RemoteAdminSignedEnvelope
        {
            KeyId = keyId,
            PayloadBase64 = Convert.ToBase64String(payloadBytes),
            SignatureBase64 = Convert.ToBase64String(signature),
        };
    }

    private sealed class RecordingHttpHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        public List<(HttpMethod Method, string Uri, string? Body)> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is not null
                ? await request.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false)
                : null;
            this.Requests.Add((request.Method, request.RequestUri?.ToString() ?? string.Empty, body));
            return responder(request);
        }
    }

    private sealed class StubTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }
}
