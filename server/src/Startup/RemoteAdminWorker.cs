// <copyright file="RemoteAdminWorker.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.Startup;

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using HNMO.GameLogic;
using HNMO.Interfaces;
using HNMO.Persistence.AdminAuth;
using HNMO.Security.Core;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

/// <summary>
/// Asks the linked hub for commands of the remote control and carries them out. It only ever asks; no port is opened.
/// A command counts when it is signed with a built-in key, is for this computer, hasn't ended and wasn't here before.
/// Nothing is asked or done without the host's <see cref="HubRemoteControlConsent"/>, which is read anew before every question
/// and every command. Each command is written to the admin audit before it is carried out; if that can't be done, neither is the
/// command. Each season's program asks for itself.
/// </summary>
internal sealed class RemoteAdminWorker : BackgroundService
{
    /// <summary>Domain separation prefix for <c>RHA-AE-01</c> Ed25519 signatures.</summary>
    internal static readonly byte[] DomainPrefixBytes = "HNMO-REMOTE-ADMIN-CMD-V1\n"u8.ToArray();

    /// <summary>Active polling interval when commands are being processed.</summary>
    internal static readonly TimeSpan ActivePollInterval = TimeSpan.FromSeconds(15);

    /// <summary>Maximum idle/failure exponential backoff interval.</summary>
    internal static readonly TimeSpan MaxIdleBackoffInterval = TimeSpan.FromMinutes(5);

    /// <summary>Maximum allowed command TTL in seconds.</summary>
    internal const int MaxCommandTtlSeconds = 120;

    /// <summary>Maximum allowed future clock skew for <c>issuedAtUtc</c>: a command lives no longer than this and its TTL.</summary>
    internal static readonly TimeSpan MaxFutureSkew = TimeSpan.FromSeconds(30);

    /// <summary>The front end of the audit rows.</summary>
    internal const string AuditFrontend = "HubRemoteControl";

    /// <summary>The most commands taken from one answer.</summary>
    internal const int MaxCommandsPerPoll = 20;

    private const int MaxSignedTextLength = 8192;
    private const int MaxAuditedTextLength = 300;

    /// <summary>How often a server with the switch off looks whether it was turned on. Nothing is sent for it.</summary>
    internal static readonly TimeSpan SwitchedOffInterval = TimeSpan.FromSeconds(30);

    private const string SignatureDomain = "HNMO-REMOTE-ADMIN-CMD-V1";

    private static readonly HashSet<string> AllowedActions = new(StringComparer.Ordinal)
    {
        "status_telemetry",
        "global_notice",
        "event_toggle",
        "player_moderation",
        "safe_restart",
    };

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = false,
    };

    private static readonly long StartedAtSeconds = Environment.TickCount64 / 1000;
    private static readonly TimeSpan PollErrorLogInterval = TimeSpan.FromHours(1);

    private readonly Func<bool> _isEnabled;
    private readonly IServerProvider _servers;
    private readonly IServerRestartService _restartService;
    private readonly ILogger<RemoteAdminWorker> _logger;
    private readonly TimeProvider _timeProvider;
    private readonly Func<string, JsonObject, Task<(int Status, JsonNode? Answer)>> _send;
    private readonly Func<string> _machineId;
    private readonly IReadOnlyList<byte[]> _publicKeys;
    private readonly IAdminAuditRepository? _audit;

    private TimeSpan _currentDelay = ActivePollInterval;
    private int? _lastPollErrorStatus;
    private DateTimeOffset _lastPollErrorLoggedAt;

    /// <summary>Initializes a new instance of the <see cref="RemoteAdminWorker"/> class.</summary>
    /// <param name="servers">The local server provider.</param>
    /// <param name="restartService">The server restart service.</param>
    /// <param name="logger">The logger.</param>
    /// <param name="audit">The admin audit; without it nothing is asked or done.</param>
    public RemoteAdminWorker(
        IServerProvider servers,
        IServerRestartService restartService,
        ILogger<RemoteAdminWorker> logger,
        IAdminAuditRepository? audit = null)
        : this(
            servers,
            restartService,
            logger,
            TimeProvider.System,
            IsEnabledNow,
            (step, message) => DeveloperHub.SendRemoteControlAsync(step, message),
            () => DeveloperHub.MachineId,
            SecurityKeys.Documents,
            audit)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="RemoteAdminWorker"/> class for tests.</summary>
    internal RemoteAdminWorker(
        IServerProvider servers,
        IServerRestartService restartService,
        ILogger<RemoteAdminWorker> logger,
        TimeProvider timeProvider,
        Func<bool> isEnabled,
        Func<string, JsonObject, Task<(int Status, JsonNode? Answer)>> send,
        Func<string> machineId,
        IReadOnlyList<byte[]> publicKeys,
        IAdminAuditRepository? audit)
    {
        this._servers = servers;
        this._restartService = restartService;
        this._logger = logger;
        this._timeProvider = timeProvider;
        this._isEnabled = isEnabled;
        this._send = send;
        this._machineId = machineId;
        this._publicKeys = publicKeys;
        this._audit = audit;
    }

    /// <summary>Gets the current polling delay (active 15s or exponential backoff).</summary>
    internal TimeSpan CurrentDelay => this._currentDelay;

    /// <summary>Runs one poll-verify-execute-ack cycle.</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The number of executed commands.</returns>
    internal async Task<int> PollOnceAsync(CancellationToken cancellationToken)
    {
        if (this._audit is null || !this._isEnabled())
        {
            this._currentDelay = SwitchedOffInterval;
            return 0;
        }

        RemoteAdminPollResponse? pollResponse;
        try
        {
            var (status, answer) = await this._send("poll", []).ConfigureAwait(false);
            if (status is >= 200 and < 300)
            {
                this._lastPollErrorStatus = null;
                pollResponse = answer.Deserialize<RemoteAdminPollResponse>(JsonOptions);
            }
            else
            {
                var now = this._timeProvider.GetUtcNow();
                if (this._lastPollErrorStatus != status || now - this._lastPollErrorLoggedAt >= PollErrorLogInterval)
                {
                    this._lastPollErrorStatus = status;
                    this._lastPollErrorLoggedAt = now;
                    this._logger.LogWarning("RemoteAdminWorker: hub poll returned HTTP {StatusCode}.", status);
                }

                pollResponse = null;
            }
        }
        catch (JsonException ex)
        {
            this._logger.LogDebug(ex, "RemoteAdminWorker: the hub's answer can't be read.");
            pollResponse = null;
        }

        var envelopes = pollResponse?.Commands;
        if (envelopes is null || envelopes.Count == 0)
        {
            this.AdvanceBackoff();
            return 0;
        }

        this._currentDelay = ActivePollInterval;
        var executedCount = 0;
        (Guid AuditId, TimeSpan Grace)? pendingRestart = null;

        foreach (var envelope in envelopes.Take(MaxCommandsPerPoll))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!this._isEnabled())
            {
                // Switched off meanwhile: the rest isn't done.
                break;
            }

            var nowUtc = this._timeProvider.GetUtcNow();
            var (payload, rejectReason) = this.VerifyAndParseEnvelope(envelope, nowUtc);
            if (payload is null || rejectReason is not null)
            {
                this._logger.LogWarning("A command of the remote control was refused ({Reason}).", rejectReason);
                await this.AuditRefusalAsync(envelope, payload, rejectReason!, nowUtc, cancellationToken).ConfigureAwait(false);
                if (payload is not null)
                {
                    await this.TryPostAckAsync(payload, false, rejectReason, null).ConfigureAwait(false);
                }

                continue;
            }

            var auditId = CommandAuditId(payload.Nonce);
            switch (await this.ReserveAsync(auditId, payload, nowUtc, cancellationToken).ConfigureAwait(false))
            {
                case ReserveResult.Repeated:
                    // Not answered: what came of it the first time is what counts.
                    this._logger.LogWarning("The command {CommandId} of the remote control was here before; it isn't done again.", payload.CommandId);
                    continue;
                case ReserveResult.Failed:
                    await this.TryPostAckAsync(payload, false, "audit_unavailable", null).ConfigureAwait(false);
                    continue;
            }

            var (ok, execReason, result, restartAfter) = await this.ExecuteAllowlistedActionAsync(payload, cancellationToken).ConfigureAwait(false);
            if (ok)
            {
                executedCount++;
            }

            if (restartAfter is { } wait && pendingRestart is null)
            {
                // Its row is completed when it really restarts.
                pendingRestart = (auditId, wait);
            }
            else
            {
                await this.CompleteAuditAsync(auditId, ok ? "Succeeded" : "Failed", ok ? result : new JsonObject { ["error"] = execReason }).ConfigureAwait(false);
            }

            await this.TryPostAckAsync(payload, ok, execReason, result).ConfigureAwait(false);
        }

        if (pendingRestart is { } restart)
        {
            if (restart.Grace > TimeSpan.Zero)
            {
                var seconds = (int)restart.Grace.TotalSeconds;
                await this.SendNoticeAsync($"Server restarts in {seconds} seconds. / Server khởi động lại sau {seconds} giây.", cancellationToken).ConfigureAwait(false);
                await Task.Delay(restart.Grace, this._timeProvider, cancellationToken).ConfigureAwait(false);
            }

            if (!this._isEnabled())
            {
                // The host took the permission back while the players were waiting.
                await this.CompleteAuditAsync(restart.AuditId, "Refused", new JsonObject { ["error"] = "permission_ended" }).ConfigureAwait(false);
                return executedCount - 1;
            }

            await this.CompleteAuditAsync(restart.AuditId, "Succeeded", new JsonObject { ["restarting"] = true }).ConfigureAwait(false);
            await this._restartService.RequestRestartAsync(cancellationToken).ConfigureAwait(false);
        }

        return executedCount;
    }

    /// <summary>Verifies the signature, the computer, the time and the action of a signed envelope. Whether it was here before is seen in the audit.</summary>
    internal (RemoteAdminCommandPayload? Payload, string? RejectReason) VerifyAndParseEnvelope(
        RemoteAdminSignedEnvelope? envelope,
        DateTimeOffset nowUtc)
    {
        if (envelope is null
            || !string.Equals(envelope.Domain, SignatureDomain, StringComparison.Ordinal)
            || string.IsNullOrWhiteSpace(envelope.SignedText)
            || envelope.SignedText.Length > MaxSignedTextLength
            || string.IsNullOrWhiteSpace(envelope.SignatureBase64Url))
        {
            return (null, "invalid_envelope");
        }

        // The keys are built in: nothing in a file or in the environment can add one.
        var payloadBytes = Encoding.UTF8.GetBytes(envelope.SignedText);
        if (!TryDecodeSignature(envelope.SignatureBase64Url, out var signatureBytes)
            || !this._publicKeys.Any(key => Ed25519Verifier.VerifyDomainSeparatedPem(DomainPrefixBytes, payloadBytes, signatureBytes, key)))
        {
            return (null, "invalid_signature");
        }

        RemoteAdminCommandPayload? payload;
        try
        {
            payload = JsonSerializer.Deserialize<RemoteAdminCommandPayload>(payloadBytes, JsonOptions);
        }
        catch (JsonException)
        {
            return (null, "invalid_payload_json");
        }

        if (payload is null
            || string.IsNullOrWhiteSpace(payload.CommandId)
            || string.IsNullOrWhiteSpace(payload.Action)
            || string.IsNullOrWhiteSpace(payload.Nonce))
        {
            return (null, "missing_required_fields");
        }

        // A command for another computer isn't answered: the answer would count for that one.
        if (this._machineId() is not { Length: > 0 } machine || !string.Equals(payload.HostId, machine, StringComparison.OrdinalIgnoreCase))
        {
            return (null, "other_host");
        }

        if (payload.TtlSeconds <= 0 || payload.TtlSeconds > MaxCommandTtlSeconds)
        {
            return (payload, "ttl_exceeded");
        }

        if (payload.IssuedAtUtc == default || payload.IssuedAtUtc > nowUtc + MaxFutureSkew)
        {
            return (payload, "invalid_timestamp");
        }

        if (nowUtc > payload.IssuedAtUtc.AddSeconds(payload.TtlSeconds))
        {
            return (payload, "expired");
        }

        if (!AllowedActions.Contains(payload.Action))
        {
            return (payload, "unknown_action");
        }

        return (payload, null);
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (HnmoSeasonInstance.IsStandaloneSharedHostEnabled())
        {
            // It has the first season's key but no game servers, so it would take that season's commands away.
            return;
        }

        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    await this.PollOnceAsync(stoppingToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    this._logger.LogWarning(ex, "The remote control through the hub failed; it is tried again.");
                    this.AdvanceBackoff();
                }

                await Task.Delay(this._currentDelay, this._timeProvider, stoppingToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // stopping
        }
    }

    private static bool IsEnabledNow() =>
        HubRemoteControlConsent.IsGiven(HostSettingsStore.TryLoad(HostSettingsStore.ResolveDefaultPath(AppContext.BaseDirectory)), DateTimeOffset.UtcNow)
        && DeveloperHub.IsRemoteControlPossible;

    private static bool TryDecodeSignature(string text, out byte[] signature)
    {
        var base64 = text.Trim().Replace('-', '+').Replace('_', '/');
        signature = new byte[Ed25519Verifier.SignatureSize];
        return Convert.TryFromBase64String(base64.PadRight((base64.Length + 3) / 4 * 4, '='), signature, out var length)
            && length == signature.Length;
    }

    private static string? Text(RemoteAdminCommandPayload payload, string name) =>
        payload.Parameters?.TryGetValue(name, out var value) == true && value.ValueKind == JsonValueKind.String && value.GetString()?.Trim() is { Length: > 0 } text
            ? text
            : null;

    private void AdvanceBackoff()
    {
        var doubled = TimeSpan.FromTicks(this._currentDelay.Ticks * 2);
        this._currentDelay = doubled <= MaxIdleBackoffInterval ? doubled : MaxIdleBackoffInterval;
    }

    /// <summary>The id of a command's audit row comes from its nonce, so the database itself takes every command only once, over restarts too.</summary>
    private static Guid CommandAuditId(string nonce) => AuditId("command", nonce);

    private static Guid AuditId(string kind, string text) =>
        new(SHA256.HashData(Encoding.UTF8.GetBytes($"{SignatureDomain}|{kind}|{text}")).AsSpan(0, 16));

    private static string Shorten(string? text) =>
        text is null ? string.Empty : text.Length <= MaxAuditedTextLength ? text : text[..MaxAuditedTextLength];

    private static AdminAuditEntry CreateAuditEntry(Guid id, RemoteAdminCommandPayload? payload, DateTimeOffset nowUtc)
    {
        // Only the parameters which are known, so that nothing unexpected gets into the host's history.
        var parameters = new JsonObject();
        foreach (var name in new[] { "message", "eventId", "enabled", "op", "target", "reason", "graceSeconds" })
        {
            if (payload?.Parameters?.TryGetValue(name, out var value) == true)
            {
                parameters[name] = Shorten(value.ValueKind == JsonValueKind.String ? value.GetString() : value.GetRawText());
            }
        }

        return new AdminAuditEntry
        {
            Id = id,
            StartedAt = nowUtc.UtcDateTime,
            PrincipalId = "hub",
            PrincipalName = "HNMO Hub",
            Frontend = AuditFrontend,
            Operation = payload is not null && AllowedActions.Contains(payload.Action) ? "hub_remote_" + payload.Action : "hub_remote_command",
            ArgumentsJson = new JsonObject { ["commandId"] = Shorten(payload?.CommandId), ["action"] = Shorten(payload?.Action), ["params"] = parameters }.ToJsonString(),
        };
    }

    private async Task<ReserveResult> ReserveAsync(Guid auditId, RemoteAdminCommandPayload payload, DateTimeOffset nowUtc, CancellationToken cancellationToken)
    {
        try
        {
            if (await this._audit!.GetAsync(auditId, cancellationToken).ConfigureAwait(false) is not null)
            {
                return ReserveResult.Repeated;
            }

            await this._audit.AddAsync(CreateAuditEntry(auditId, payload, nowUtc), cancellationToken).ConfigureAwait(false);
            return ReserveResult.Reserved;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            this._logger.LogError(ex, "The command {CommandId} of the remote control can't be written to the admin audit, so it isn't carried out.", payload.CommandId);
            return ReserveResult.Failed;
        }
    }

    private async Task AuditRefusalAsync(RemoteAdminSignedEnvelope? envelope, RemoteAdminCommandPayload? payload, string reason, DateTimeOffset nowUtc, CancellationToken cancellationToken)
    {
        try
        {
            // The same refused command, sent again and again, is one row.
            var id = AuditId("refused", $"{reason}|{envelope?.SignatureBase64Url}|{envelope?.SignedText}");
            if (await this._audit!.GetAsync(id, cancellationToken).ConfigureAwait(false) is not null)
            {
                return;
            }

            var entry = CreateAuditEntry(id, payload, nowUtc);
            entry.CompletedAt = entry.StartedAt;
            entry.Outcome = "Refused";
            entry.ResultJson = new JsonObject { ["error"] = reason }.ToJsonString();
            await this._audit.AddAsync(entry, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            this._logger.LogError(ex, "The refusal of a command of the remote control can't be written to the admin audit.");
        }
    }

    private async Task CompleteAuditAsync(Guid auditId, string outcome, JsonObject? result)
    {
        try
        {
            // It is done already, so a stop of the server doesn't cancel this.
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            await this._audit!.CompleteAsync(auditId, outcome, result?.ToJsonString() ?? "{}", timeout.Token).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            this._logger.LogError(ex, "The result of the remote command {AuditId} can't be written to the admin audit; it stays pending there.", auditId);
        }
    }

    private async Task<int> SendNoticeAsync(string message, CancellationToken cancellationToken)
    {
        var targets = this._servers.Servers.OfType<IGameServer>().ToArray();
        foreach (var target in targets)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await target.SendGlobalMessageAsync(message, MessageType.GoldenCenter).ConfigureAwait(false);
        }

        return targets.Length;
    }

    private async Task<(bool Ok, string? Error, JsonObject? Result, TimeSpan? RestartAfter)> ExecuteAllowlistedActionAsync(
        RemoteAdminCommandPayload payload,
        CancellationToken cancellationToken)
    {
        try
        {
            switch (payload.Action)
            {
                case "status_telemetry":
                    return (true, null, new JsonObject
                    {
                        ["online"] = true,
                        ["gameServers"] = this._servers.Servers.OfType<IGameServer>().Count(),
                        ["playersOnline"] = LicensedPlayerLimit.Count,
                        ["uptimeSeconds"] = Environment.TickCount64 / 1000 - StartedAtSeconds,
                        ["version"] = DeveloperHub.Version,
                    }, null);

                case "global_notice":
                    if (Text(payload, "message") is not { Length: <= 240 } message)
                    {
                        return (false, "invalid_parameters", null, null);
                    }

                    var servers = await this.SendNoticeAsync(message, cancellationToken).ConfigureAwait(false);
                    return servers > 0 ? (true, null, new JsonObject { ["sentServers"] = servers }, null) : (false, "no_game_server", null, null);

                case "event_toggle":
                    // Nothing switches an event from here yet, so it isn't reported as done.
                    return (false, "not_supported", null, null);

                case "player_moderation":
                    return await this.ModerateAsync(payload).ConfigureAwait(false);

                case "safe_restart":
                    if (!this._restartService.IsSupported)
                    {
                        return (false, "restart_not_supported", null, null);
                    }

                    if (payload.Parameters?.TryGetValue("graceSeconds", out var raw) != true || raw.ValueKind != JsonValueKind.Number || !raw.TryGetInt32(out var seconds) || seconds is < 0 or > 300)
                    {
                        return (false, "invalid_parameters", null, null);
                    }

                    return (true, null, new JsonObject { ["restartInSeconds"] = seconds }, TimeSpan.FromSeconds(seconds));

                default:
                    return (false, "unknown_action", null, null);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            this._logger.LogWarning(ex, "The command {Action} of the remote control failed.", payload.Action);
            return (false, "execution_failed", null, null);
        }
    }

    private async Task<(bool Ok, string? Error, JsonObject? Result, TimeSpan? RestartAfter)> ModerateAsync(RemoteAdminCommandPayload payload)
    {
        if (Text(payload, "op") is not { } operation || Text(payload, "target") is not { } target)
        {
            return (false, "invalid_parameters", null, null);
        }

        if (operation is not ("kick" or "ban"))
        {
            return (false, operation == "unban" ? "not_supported" : "invalid_parameters", null, null);
        }

        var servers = this._servers.Servers.OfType<IGameServer>().ToArray();
        foreach (var server in servers)
        {
            if (operation == "ban" ? await server.BanPlayerAsync(target).ConfigureAwait(false) : await server.DisconnectPlayerAsync(target).ConfigureAwait(false))
            {
                return (true, null, new JsonObject { ["operation"] = operation }, null);
            }
        }

        if (operation == "kick")
        {
            // No character of this name is here: the name of an account.
            foreach (var server in servers)
            {
                if (await server.DisconnectAccountAsync(target, Text(payload, "reason")).ConfigureAwait(false))
                {
                    return (true, null, new JsonObject { ["operation"] = operation }, null);
                }
            }
        }

        return (false, "not_online", null, null);
    }

    private async Task TryPostAckAsync(RemoteAdminCommandPayload payload, bool ok, string? error, JsonObject? result)
    {
        var ack = new RemoteAdminAckRequest
        {
            CommandId = payload.CommandId,
            Nonce = payload.Nonce,
            Status = ok ? "succeeded" : "failed",
            Error = error,
            Result = result?.Deserialize<Dictionary<string, JsonElement>>(JsonOptions),
        };
        var (status, _) = await this._send("ack", JsonSerializer.SerializeToNode(ack, JsonOptions)!.AsObject()).ConfigureAwait(false);
        if (status is < 200 or >= 300)
        {
            this._logger.LogDebug("RemoteAdminWorker: the hub answered {Status} to the result of {CommandId}.", status, payload.CommandId);
        }
    }

    private enum ReserveResult
    {
        Reserved,
        Repeated,
        Failed,
    }
}
