// <copyright file="RemoteAdminWorkerTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Threading;
using HNMO.Interfaces;
using HNMO.Persistence.AdminAuth;
using HNMO.Startup;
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
/// Unit and integration tests for <see cref="RemoteAdminWorker"/>.
/// </summary>
[TestFixture]
public class RemoteAdminWorkerTests
{
    private const string Machine = "0123456789abcdef";

    // Made by the hub's own code (enqueue and poll) with a throwaway key.
    private const string HubKey = """
        -----BEGIN PUBLIC KEY-----
        MCowBQYDK2VwAyEA77qcCPHe59dyOUBuDnhPsICLOIgAwd0Y0/Nvo90YNxQ=
        -----END PUBLIC KEY-----
        """;

    private const string HubAnswer = """
        {
         "ok": true,
         "hostId": "0123456789abcdef",
         "commands": [
          {
           "schemaVersion": 1,
           "domain": "HNMO-REMOTE-ADMIN-CMD-V1",
           "kid": "6312a6b01079e84f",
           "signatureBase64Url": "MkQgxm7r6tR27p_-VJfyOiAxcl_qkFGZApOx4PJ8C4BWy0GPflx6OpqxuZ9qT6NJdpvht35gcPSf15qhCiqbCA",
           "signedText": "{\"action\":\"global_notice\",\"commandId\":\"rha_c1feb8ce5c866132\",\"expiresAtUtc\":\"2026-12-30T12:02:00.000Z\",\"hostId\":\"0123456789abcdef\",\"issuedAtUtc\":\"2026-12-30T12:00:00.000Z\",\"nonce\":\"31fa388c769b3b8073813e6b\",\"params\":{\"message\":\"Bảo trì \\\"10 phút\\\" <b> 🎉\"},\"ttlSeconds\":120}",
           "payload": {
            "commandId": "rha_c1feb8ce5c866132",
            "hostId": "0123456789abcdef",
            "action": "global_notice",
            "params": {
             "message": "Bảo trì \"10 phút\" <b> 🎉"
            },
            "nonce": "31fa388c769b3b8073813e6b",
            "ttlSeconds": 120,
            "issuedAtUtc": "2026-12-30T12:00:00.000Z",
            "expiresAtUtc": "2026-12-30T12:02:00.000Z"
           }
          },
          {
           "schemaVersion": 1,
           "domain": "HNMO-REMOTE-ADMIN-CMD-V1",
           "kid": "6312a6b01079e84f",
           "signatureBase64Url": "p1Ba-IIeZAMhz-MYvGduBFOdCbdEdALEH-eKmZGfqS5X0ENWQugojm9_oWwPyOV4LY2Rj2Qrqr83XgtmWoEJDw",
           "signedText": "{\"action\":\"player_moderation\",\"commandId\":\"rha_39869876b8bc3bf8\",\"expiresAtUtc\":\"2026-12-30T12:02:00.000Z\",\"hostId\":\"0123456789abcdef\",\"issuedAtUtc\":\"2026-12-30T12:00:00.000Z\",\"nonce\":\"8255f81447a472c5067cb3f9\",\"params\":{\"op\":\"kick\",\"reason\":\"spam\",\"target\":\"PlayerOne\"},\"ttlSeconds\":120}",
           "payload": {
            "commandId": "rha_39869876b8bc3bf8",
            "hostId": "0123456789abcdef",
            "action": "player_moderation",
            "params": {
             "op": "kick",
             "target": "PlayerOne",
             "reason": "spam"
            },
            "nonce": "8255f81447a472c5067cb3f9",
            "ttlSeconds": 120,
            "issuedAtUtc": "2026-12-30T12:00:00.000Z",
            "expiresAtUtc": "2026-12-30T12:02:00.000Z"
           }
          },
          {
           "schemaVersion": 1,
           "domain": "HNMO-REMOTE-ADMIN-CMD-V1",
           "kid": "6312a6b01079e84f",
           "signatureBase64Url": "vyx-RrzbKPJgxKIlvKBiaY7K9--UfNN5oUkDBodFCcvgFOsk8jpYz6nCByoiYw-T-n2wtFaC5DiZk0JzB1rwCg",
           "signedText": "{\"action\":\"safe_restart\",\"commandId\":\"rha_1f314577101c7983\",\"expiresAtUtc\":\"2026-12-30T12:02:00.000Z\",\"hostId\":\"0123456789abcdef\",\"issuedAtUtc\":\"2026-12-30T12:00:00.000Z\",\"nonce\":\"b8a472c4bf603ede08023f2d\",\"params\":{\"graceSeconds\":0},\"ttlSeconds\":120}",
           "payload": {
            "commandId": "rha_1f314577101c7983",
            "hostId": "0123456789abcdef",
            "action": "safe_restart",
            "params": {
             "graceSeconds": 0
            },
            "nonce": "b8a472c4bf603ede08023f2d",
            "ttlSeconds": 120,
            "issuedAtUtc": "2026-12-30T12:00:00.000Z",
            "expiresAtUtc": "2026-12-30T12:02:00.000Z"
           }
          }
         ]
        }
        """;

    private readonly List<(string Step, JsonObject Message)> _sent = [];
    private Mock<IGameServer> _gameServer = null!;
    private Mock<IServerRestartService> _restart = null!;
    private List<AdminAuditEntry> _rows = null!;
    private Mock<IAdminAuditRepository> _audit = null!;
    private bool _isEnabled;
    private int _pollStatus;
    private string _machine = Machine;
    private JsonNode? _answer;
    private AsymmetricCipherKeyPair _keyPair = null!;
    private byte[] _publicKeyPem = null!;
    private StubTimeProvider _timeProvider = null!;

    /// <summary>Generates a fresh Ed25519 keypair and clock for each test.</summary>
    [SetUp]
    public void SetUp()
    {
        this._sent.Clear();
        this._rows = [];
        this._audit = new Mock<IAdminAuditRepository>();
        this._audit.Setup(a => a.GetAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .Returns((Guid id, CancellationToken _) => ValueTask.FromResult(this._rows.Find(r => r.Id == id)));
        this._audit.Setup(a => a.AddAsync(It.IsAny<AdminAuditEntry>(), It.IsAny<CancellationToken>()))
            .Returns((AdminAuditEntry entry, CancellationToken _) =>
            {
                this._rows.Add(entry);
                return ValueTask.CompletedTask;
            });
        this._audit.Setup(a => a.CompleteAsync(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns((Guid id, string outcome, string result, CancellationToken _) =>
            {
                var row = this._rows.Single(r => r.Id == id);
                (row.Outcome, row.ResultJson) = (outcome, result);
                return ValueTask.CompletedTask;
            });
        this._isEnabled = true;
        this._pollStatus = 200;
        this._machine = Machine;
        this._gameServer = new Mock<IGameServer>();
        this._restart = new Mock<IServerRestartService>();
        this._restart.Setup(r => r.IsSupported).Returns(true);
        var generator = new Ed25519KeyPairGenerator();
        generator.Init(new Ed25519KeyGenerationParameters(new SecureRandom()));
        this._keyPair = generator.GenerateKeyPair();
        using var writer = new StringWriter();
        new PemWriter(writer).WriteObject(this._keyPair.Public);
        this._publicKeyPem = Encoding.UTF8.GetBytes(writer.ToString());
        this._timeProvider = new StubTimeProvider(new DateTimeOffset(2026, 12, 30, 12, 0, 0, TimeSpan.Zero));
    }

    /// <summary>Only a saved permission which hasn't ended and isn't longer than allowed counts; an old switch doesn't.</summary>
    [Test]
    public void ThePermissionIsClosedInDoubt()
    {
        var now = this._timeProvider.GetUtcNow();
        HostSettings Until(double minutes) => new() { HubRemoteControlUntilUtc = now.AddMinutes(minutes) };
        Assert.That(HubRemoteControlConsent.IsGiven(null, now), Is.False);
        Assert.That(HubRemoteControlConsent.IsGiven(new HostSettings(), now), Is.False);
        Assert.That(HubRemoteControlConsent.IsGiven(Until(0), now), Is.False);
        Assert.That(HubRemoteControlConsent.IsGiven(Until(HubRemoteControlConsent.MaxMinutes + 1), now), Is.False);
        Assert.That(HubRemoteControlConsent.IsGiven(new HostSettings { HubRemoteControlUntilUtc = now.AddMinutes(5), IsOldCopy = true }, now), Is.False);
        Assert.That(HubRemoteControlConsent.IsGiven(new HostSettings { HubRemoteControlUntilUtc = now.AddMinutes(5), IsFromMissingFile = true }, now), Is.False);
        Assert.That(HubRemoteControlConsent.IsGiven(JsonSerializer.Deserialize<HostSettings>("""{"RemoteAdminEnabled":true}"""), now), Is.False);
        Assert.That(HubRemoteControlConsent.IsGiven(Until(HubRemoteControlConsent.MaxMinutes), now), Is.True);
        Assert.That(HubRemoteControlConsent.IsGiven(JsonSerializer.Deserialize<HostSettings>(JsonSerializer.Serialize(Until(5))), now), Is.True);
    }

    /// <summary>Without the host's permission nothing is sent.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task NothingIsSentWhileTheSwitchIsOffAsync()
    {
        this._isEnabled = false;
        var worker = this.CreateWorker(this.Command("c", "status_telemetry"));
        Assert.That(await worker.PollOnceAsync(CancellationToken.None).ConfigureAwait(false), Is.Zero);
        Assert.That(this._sent, Is.Empty);
        Assert.That(worker.CurrentDelay, Is.EqualTo(RemoteAdminWorker.SwitchedOffInterval));

        this._isEnabled = true;
        await worker.PollOnceAsync(CancellationToken.None).ConfigureAwait(false);
        Assert.That(this._sent, Has.Count.EqualTo(2), "switched on without a restart: a question and an answer");
    }

    /// <summary>Turned off between two commands, the second one isn't done.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SwitchingOffStopsTheRestAsync()
    {
        this._gameServer.Setup(s => s.SendGlobalMessageAsync(It.IsAny<string>(), It.IsAny<MessageType>()))
            .Callback(() => this._isEnabled = false).Returns(ValueTask.CompletedTask);
        var worker = this.CreateWorker(
            this.Command("c1", "global_notice", new { message = "One" }),
            this.Command("c2", "safe_restart", new { graceSeconds = 0 }));
        Assert.That(await worker.PollOnceAsync(CancellationToken.None).ConfigureAwait(false), Is.EqualTo(1));
        this._restart.Verify(r => r.RequestRestartAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    /// <summary>A hub which doesn't answer or refuses is asked less and less often.</summary>
    /// <param name="status">The hub's status; 0: no answer.</param>
    /// <returns>The task.</returns>
    [TestCase(0)]
    [TestCase(401)]
    [TestCase(500)]
    public async Task AFailingHubIsAskedLessOftenAsync(int status)
    {
        var worker = this.CreateWorker();
        this._pollStatus = status;
        await worker.PollOnceAsync(CancellationToken.None).ConfigureAwait(false);
        Assert.That(worker.CurrentDelay, Is.EqualTo(TimeSpan.FromSeconds(30)));
        await worker.PollOnceAsync(CancellationToken.None).ConfigureAwait(false);
        Assert.That(worker.CurrentDelay, Is.EqualTo(TimeSpan.FromSeconds(60)));
    }

    /// <summary>What the hub's own code made is understood: the signature, the names, the values, special characters.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task CommandsMadeByTheHubAreCarriedOutAsync()
    {
        this._publicKeyPem = Encoding.UTF8.GetBytes(HubKey);
        this._gameServer.Setup(s => s.DisconnectPlayerAsync("PlayerOne")).ReturnsAsync(true);
        var worker = this.CreateWorker();
        this._answer = JsonNode.Parse(HubAnswer);
        Assert.That(await worker.PollOnceAsync(CancellationToken.None).ConfigureAwait(false), Is.EqualTo(3));

        this._gameServer.Verify(s => s.SendGlobalMessageAsync("Bảo trì \"10 phút\" <b> 🎉", MessageType.GoldenCenter), Times.Once);
        this._gameServer.Verify(s => s.DisconnectPlayerAsync("PlayerOne"), Times.Once);
        this._restart.Verify(r => r.RequestRestartAsync(It.IsAny<CancellationToken>()), Times.Once);
        var acks = this.Acks();
        Assert.That(acks.Select(a => a.Status), Is.All.EqualTo("succeeded"));
        Assert.That(acks.Select(a => a.Nonce), Is.All.Not.Empty);
    }

    /// <summary>A command with another key, a changed text, for another computer, or for another purpose isn't taken.</summary>
    [Test]
    public void ForeignCommandsAreRefused()
    {
        var worker = this.CreateWorker();
        var now = this._timeProvider.GetUtcNow();
        Assert.That(worker.VerifyAndParseEnvelope(this.Command("ok", "status_telemetry"), now).RejectReason, Is.Null);

        var changed = this.Command("c1", "status_telemetry");
        changed.SignedText = changed.SignedText.Replace("status_telemetry", "safe_restart", StringComparison.Ordinal);
        Assert.That(worker.VerifyAndParseEnvelope(changed, now), Is.EqualTo(((RemoteAdminCommandPayload?)null, "invalid_signature")));

        var other = this.Command("c2", "status_telemetry", hostId: "fedcba9876543210");
        Assert.That(worker.VerifyAndParseEnvelope(other, now), Is.EqualTo(((RemoteAdminCommandPayload?)null, "other_host")));

        var purpose = this.Command("c3", "status_telemetry", domain: "HNMO-FEATURE-POLICY-V1");
        Assert.That(worker.VerifyAndParseEnvelope(purpose, now).RejectReason, Is.EqualTo("invalid_signature"));

        this._machine = string.Empty;
        Assert.That(worker.VerifyAndParseEnvelope(this.Command("c4", "status_telemetry"), now).RejectReason, Is.EqualTo("other_host"));
    }

    /// <summary>A command counts once and for a short time.</summary>
    [Test]
    public void OldAndRepeatedCommandsAreRefused()
    {
        var worker = this.CreateWorker();
        var now = this._timeProvider.GetUtcNow();
        Assert.That(worker.VerifyAndParseEnvelope(this.Command("c1", "status_telemetry", ttl: 121), now).RejectReason, Is.EqualTo("ttl_exceeded"));
        Assert.That(worker.VerifyAndParseEnvelope(this.Command("c2", "status_telemetry", ttl: 30), now.AddSeconds(31)).RejectReason, Is.EqualTo("expired"));
        Assert.That(worker.VerifyAndParseEnvelope(this.Command("c3", "status_telemetry"), now.AddSeconds(-31)).RejectReason, Is.EqualTo("invalid_timestamp"));
    }

    /// <summary>A command sent again isn't done again, not even by a program which was started anew.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ARepeatedCommandIsNotDoneAgainAsync()
    {
        var command = this.Command("c", "safe_restart", new { graceSeconds = 0 });
        Assert.That(await this.CreateWorker(command, command).PollOnceAsync(CancellationToken.None).ConfigureAwait(false), Is.EqualTo(1));
        Assert.That(await this.CreateWorker(command).PollOnceAsync(CancellationToken.None).ConfigureAwait(false), Is.Zero);
        this._restart.Verify(r => r.RequestRestartAsync(It.IsAny<CancellationToken>()), Times.Once);
        Assert.That(this._rows, Has.Count.EqualTo(1));
        Assert.That(this.Acks(), Has.Count.EqualTo(1));
    }

    /// <summary>Every command has its row, the refused ones too; a refused command sent again has only one.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task EveryCommandIsInTheAuditAsync()
    {
        this._gameServer.Setup(s => s.DisconnectPlayerAsync("Somebody")).Callback(() => Assert.That(this._rows.Single().Outcome, Is.EqualTo("Pending"), "written before it is done")).ReturnsAsync(true);
        var forged = this.Command("c2", "safe_restart", new { graceSeconds = 0 });
        forged.SignedText += " ";
        await this.CreateWorker(
            this.Command("c1", "player_moderation", new { op = "kick", target = "Somebody", secret = "x" }),
            forged,
            forged,
            this.Command("c3", "status_telemetry", ttl: 500),
            this.Command("c4", "player_moderation", new { op = "kick", target = "Nobody" })).PollOnceAsync(CancellationToken.None).ConfigureAwait(false);

        Assert.That(
            this._rows.Select(r => (r.Operation, r.Outcome)),
            Is.EqualTo(new[] { ("hub_remote_player_moderation", "Succeeded"), ("hub_remote_command", "Refused"), ("hub_remote_status_telemetry", "Refused"), ("hub_remote_player_moderation", "Failed") }));
        Assert.That(this._rows[0].ArgumentsJson, Does.Contain("Somebody").And.Not.Contain("secret"));
        Assert.That(this._rows[1].ResultJson, Does.Contain("invalid_signature"));
        Assert.That(this._rows.Select(r => r.Frontend), Is.All.EqualTo(RemoteAdminWorker.AuditFrontend));
        this._restart.Verify(r => r.RequestRestartAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    /// <summary>What can't be written to the audit isn't done, and without an audit nothing is asked.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task WithoutTheAuditNothingIsDoneAsync()
    {
        this._audit.Setup(a => a.AddAsync(It.IsAny<AdminAuditEntry>(), It.IsAny<CancellationToken>())).Throws(new InvalidOperationException("no database"));
        var command = this.Command("c", "safe_restart", new { graceSeconds = 0 });
        Assert.That(await this.CreateWorker(command).PollOnceAsync(CancellationToken.None).ConfigureAwait(false), Is.Zero);
        Assert.That(this.Acks().Single().Error, Is.EqualTo("audit_unavailable"));
        this._restart.Verify(r => r.RequestRestartAsync(It.IsAny<CancellationToken>()), Times.Never);

        this._sent.Clear();
        this._audit = null!;
        Assert.That(await this.CreateWorker(command).PollOnceAsync(CancellationToken.None).ConfigureAwait(false), Is.Zero);
        Assert.That(this._sent, Is.Empty);
    }

    /// <summary>The host takes the permission back while the players are waiting for the restart: it doesn't come.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ARestartStopsWhenThePermissionEndsAsync()
    {
        this._gameServer.Setup(s => s.SendGlobalMessageAsync(It.IsAny<string>(), It.IsAny<MessageType>()))
            .Callback(() => this._isEnabled = false).Returns(ValueTask.CompletedTask);
        Assert.That(await this.CreateWorker(this.Command("c", "safe_restart", new { graceSeconds = 1 })).PollOnceAsync(CancellationToken.None).ConfigureAwait(false), Is.Zero);
        this._restart.Verify(r => r.RequestRestartAsync(It.IsAny<CancellationToken>()), Times.Never);
        Assert.That(this._rows.Single().Outcome, Is.EqualTo("Refused"));
    }

    /// <summary>What wasn't done is reported as failed, with the reason.</summary>
    /// <param name="action">The action.</param>
    /// <param name="parameters">Its parameters.</param>
    /// <param name="error">The expected error.</param>
    /// <returns>The task.</returns>
    [TestCase("drop_database", "{}", "unknown_action")]
    [TestCase("event_toggle", "{\"eventId\":\"BloodCastle\",\"enabled\":true}", "not_supported")]
    [TestCase("player_moderation", "{\"op\":\"unban\",\"target\":\"Somebody\"}", "not_supported")]
    [TestCase("player_moderation", "{\"op\":\"ban\",\"target\":\"Somebody\"}", "not_online")]
    [TestCase("player_moderation", "{\"op\":\"kick\",\"target\":\"Somebody\"}", "not_online")]
    [TestCase("global_notice", "{\"message\":5}", "invalid_parameters")]
    [TestCase("safe_restart", "{\"graceSeconds\":301}", "invalid_parameters")]
    public async Task WhatWasNotDoneIsReportedAsFailedAsync(string action, string parameters, string error)
    {
        var worker = this.CreateWorker(this.Command("c", action, JsonNode.Parse(parameters)));
        Assert.That(await worker.PollOnceAsync(CancellationToken.None).ConfigureAwait(false), Is.Zero);
        var ack = this.Acks().Single();
        Assert.That((ack.Status, ack.Error), Is.EqualTo(("failed", error)));
        this._restart.Verify(r => r.RequestRestartAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    /// <summary>The name of an account works too when no character has it.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task KickAlsoTakesAnAccountAsync()
    {
        this._gameServer.Setup(s => s.DisconnectAccountAsync("account1", "spam", 0)).ReturnsAsync(true);
        var worker = this.CreateWorker(this.Command("c", "player_moderation", new { op = "kick", target = "account1", reason = "spam" }));
        Assert.That(await worker.PollOnceAsync(CancellationToken.None).ConfigureAwait(false), Is.EqualTo(1));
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

    /// <summary>
    /// Refused polls log a warning when the HTTP status changes, once per hour while unchanged, and again after recovery.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task PollErrorWarningIsLoggedOnStatusChangeOncePerHourAndAfterRecoveryAsync()
    {
        var clock = new StubTimeProvider(new DateTimeOffset(2027, 1, 2, 10, 0, 0, TimeSpan.Zero));
        var warnings = new List<string>();
        var logger = new RecordingLogger(warnings);
        var servers = new Mock<IServerProvider>();
        servers.Setup(s => s.Servers).Returns([this._gameServer.Object]);
        var worker = new RemoteAdminWorker(
            servers.Object,
            this._restart.Object,
            logger,
            clock,
            () => true,
            (step, _) => Task.FromResult(step == "poll"
                ? (this._pollStatus, JsonSerializer.SerializeToNode(new RemoteAdminPollResponse { Commands = [] }))
                : (200, (JsonNode?)null)),
            () => this._machine,
            [this._publicKeyPem],
            this._audit?.Object);

        this._pollStatus = 503;
        await worker.PollOnceAsync(CancellationToken.None).ConfigureAwait(false);
        Assert.That(warnings.Count, Is.EqualTo(1));
        Assert.That(warnings[0], Does.Contain("503"));

        // Same status within 1 hour: suppressed.
        clock.UtcNow = clock.UtcNow.AddMinutes(30);
        await worker.PollOnceAsync(CancellationToken.None).ConfigureAwait(false);
        Assert.That(warnings.Count, Is.EqualTo(1));

        // Status change: logged immediately.
        this._pollStatus = 401;
        clock.UtcNow = clock.UtcNow.AddMinutes(5);
        await worker.PollOnceAsync(CancellationToken.None).ConfigureAwait(false);
        Assert.That(warnings.Count, Is.EqualTo(2));
        Assert.That(warnings[1], Does.Contain("401"));

        // Same status after 1 hour: logged again.
        clock.UtcNow = clock.UtcNow.AddMinutes(61);
        await worker.PollOnceAsync(CancellationToken.None).ConfigureAwait(false);
        Assert.That(warnings.Count, Is.EqualTo(3));
        Assert.That(warnings[2], Does.Contain("401"));

        // Recovery to 200 resets throttle, so the next 401 logs immediately.
        this._pollStatus = 200;
        clock.UtcNow = clock.UtcNow.AddMinutes(1);
        await worker.PollOnceAsync(CancellationToken.None).ConfigureAwait(false);
        this._pollStatus = 401;
        clock.UtcNow = clock.UtcNow.AddMinutes(1);
        await worker.PollOnceAsync(CancellationToken.None).ConfigureAwait(false);
        Assert.That(warnings.Count, Is.EqualTo(4));
        Assert.That(warnings[3], Does.Contain("401"));
    }

    private RemoteAdminWorker CreateWorker(params RemoteAdminSignedEnvelope[] commands)
    {
        this._answer = JsonSerializer.SerializeToNode(new RemoteAdminPollResponse { Commands = [.. commands] });
        var servers = new Mock<IServerProvider>();
        servers.Setup(s => s.Servers).Returns([this._gameServer.Object]);
        return new RemoteAdminWorker(
            servers.Object,
            this._restart.Object,
            NullLogger<RemoteAdminWorker>.Instance,
            this._timeProvider,
            () => this._isEnabled,
            (step, message) =>
            {
                this._sent.Add((step, message));
                return Task.FromResult(step == "poll" ? (this._pollStatus, this._answer) : (200, (JsonNode?)null));
            },
            () => this._machine,
            [this._publicKeyPem],
            this._audit?.Object);
    }

    private List<RemoteAdminAckRequest> Acks() =>
        this._sent.Where(m => m.Step == "ack").Select(m => m.Message.Deserialize<RemoteAdminAckRequest>()!).ToList();

    private RemoteAdminSignedEnvelope Command(string id, string action, object? parameters = null, int ttl = 60, string hostId = Machine, string domain = "HNMO-REMOTE-ADMIN-CMD-V1")
    {
        var text = JsonSerializer.Serialize(new
        {
            action,
            commandId = id,
            hostId,
            issuedAtUtc = this._timeProvider.GetUtcNow(),
            nonce = "nonce-" + id,
            @params = parameters ?? new { },
            ttlSeconds = ttl,
        });
        var bytes = Encoding.UTF8.GetBytes(domain + "\n" + text);
        var signer = new Ed25519Signer();
        signer.Init(true, (Ed25519PrivateKeyParameters)this._keyPair.Private);
        signer.BlockUpdate(bytes, 0, bytes.Length);
        return new RemoteAdminSignedEnvelope
        {
            Domain = "HNMO-REMOTE-ADMIN-CMD-V1",
            KeyId = "0011223344556677",
            SignedText = text,
            SignatureBase64Url = Convert.ToBase64String(signer.GenerateSignature()).TrimEnd('=').Replace('+', '-').Replace('/', '_'),
        };
    }

    private sealed class StubTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public DateTimeOffset UtcNow { get; set; } = utcNow;

        public override DateTimeOffset GetUtcNow() => this.UtcNow;
    }

    private sealed class RecordingLogger(List<string> warnings) : Microsoft.Extensions.Logging.ILogger<RemoteAdminWorker>
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel logLevel) => logLevel == Microsoft.Extensions.Logging.LogLevel.Warning;

        public void Log<TState>(
            Microsoft.Extensions.Logging.LogLevel logLevel,
            Microsoft.Extensions.Logging.EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (logLevel == Microsoft.Extensions.Logging.LogLevel.Warning)
            {
                warnings.Add(formatter(state, exception));
            }
        }
    }
}
