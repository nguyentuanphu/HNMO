// <copyright file="RemoteAdminWorker.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.Startup;

using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using HNMO.GameLogic;
using HNMO.Interfaces;
using HNMO.Security.Core;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

/// <summary>
/// Outbound-only HTTPS background worker (<c>RHA-AE-01</c>) that polls the HNMO Hub for signed remote-admin
/// commands, verifies their Ed25519 signature and that they are for this computer, enforces <c>TTL &lt;= 120s</c> and nonce
/// replay protection, executes only the 5 allowlisted actions, and posts what really came of them.
/// Off until the host switches <see cref="HostSettings.RemoteAdminEnabled"/> on, which is read anew before every question and
/// every command. Each season's program asks for itself. Opens zero listening ports.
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

    /// <summary>Maximum allowed future clock skew for <c>issuedAtUtc</c>.</summary>
    internal static readonly TimeSpan MaxFutureSkew = TimeSpan.FromMinutes(5);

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

    private readonly Func<bool> _isEnabled;
    private readonly IServerProvider _servers;
    private readonly IServerRestartService _restartService;
    private readonly ILogger<RemoteAdminWorker> _logger;
    private readonly TimeProvider _timeProvider;
    private readonly Func<string, JsonObject, Task<(int Status, JsonNode? Answer)>> _send;
    private readonly Func<string> _machineId;
    private readonly IReadOnlyList<byte[]> _publicKeys;
    private readonly Func<string, bool, CancellationToken, Task<bool>>? _eventToggleHandler;
    private readonly Lock _nonceLock = new();
    private readonly Dictionary<string, DateTimeOffset> _seenNonces = new(StringComparer.Ordinal);

    private TimeSpan _currentDelay = ActivePollInterval;

    /// <summary>Initializes a new instance of the <see cref="RemoteAdminWorker"/> class.</summary>
    /// <param name="servers">The local server provider.</param>
    /// <param name="restartService">The server restart service.</param>
    /// <param name="logger">The logger.</param>
    public RemoteAdminWorker(
        IServerProvider servers,
        IServerRestartService restartService,
        ILogger<RemoteAdminWorker> logger)
        : this(
            servers,
            restartService,
            logger,
            TimeProvider.System,
            IsEnabledNow,
            (step, message) => DeveloperHub.SendRemoteControlAsync(step, message),
            () => DeveloperHub.MachineId,
            SecurityKeys.Documents)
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
        Func<string, bool, CancellationToken, Task<bool>>? eventToggleHandler = null)
    {
        this._servers = servers;
        this._restartService = restartService;
        this._logger = logger;
        this._timeProvider = timeProvider;
        this._isEnabled = isEnabled;
        this._send = send;
        this._machineId = machineId;
        this._publicKeys = publicKeys;
        this._eventToggleHandler = eventToggleHandler;
    }

    /// <summary>Gets the current polling delay (active 15s or exponential backoff).</summary>
    internal TimeSpan CurrentDelay => this._currentDelay;

    /// <summary>Determines whether the host allows the remote control (fail-closed default <c>false</c>).</summary>
    /// <param name="settings">The host's settings as they are saved now; <see langword="null"/> when they can't be read.</param>
    /// <returns><c>true</c> only when the host switched it on.</returns>
    internal static bool IsEnabled(HostSettings? settings) =>
        settings is { RemoteAdminEnabled: true, IsOldCopy: false, IsFromMissingFile: false };

    /// <summary>Runs one poll-verify-execute-ack cycle.</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The number of executed commands.</returns>
    internal async Task<int> PollOnceAsync(CancellationToken cancellationToken)
    {
        if (!this._isEnabled())
        {
            this._currentDelay = SwitchedOffInterval;
            return 0;
        }

        RemoteAdminPollResponse? pollResponse;
        try
        {
            var (status, answer) = await this._send("poll", []).ConfigureAwait(false);
            pollResponse = status is >= 200 and < 300 ? answer.Deserialize<RemoteAdminPollResponse>(JsonOptions) : null;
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
        TimeSpan? pendingRestart = null;

        foreach (var envelope in envelopes)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!this._isEnabled())
            {
                // Switched off meanwhile: the rest isn't done.
                break;
            }

            var nowUtc = this._timeProvider.GetUtcNow();
            var (payload, rejectReason) = this.VerifyAndParseEnvelope(envelope, nowUtc);
            if (payload is null)
            {
                this._logger.LogDebug("RemoteAdminWorker: rejected envelope ({Reason}).", rejectReason);
                continue;
            }

            if (rejectReason is not null)
            {
                await this.TryPostAckAsync(payload, false, rejectReason, null).ConfigureAwait(false);
                continue;
            }

            var (ok, execReason, result, restartAfter) = await this.ExecuteAllowlistedActionAsync(payload, cancellationToken).ConfigureAwait(false);
            if (ok)
            {
                executedCount++;
            }

            await this.TryPostAckAsync(payload, ok, execReason, result).ConfigureAwait(false);
            pendingRestart ??= restartAfter;
        }

        if (pendingRestart is { } grace)
        {
            if (grace > TimeSpan.Zero)
            {
                var seconds = (int)grace.TotalSeconds;
                await this.SendNoticeAsync($"Server restarts in {seconds} seconds. / Server khởi động lại sau {seconds} giây.", cancellationToken).ConfigureAwait(false);
                await Task.Delay(grace, this._timeProvider, cancellationToken).ConfigureAwait(false);
            }

            await this._restartService.RequestRestartAsync(cancellationToken).ConfigureAwait(false);
        }

        return executedCount;
    }

    /// <summary>Verifies signature, keyId, TTL, expiry, nonce replay, and allowlist for a signed envelope.</summary>
    internal (RemoteAdminCommandPayload? Payload, string? RejectReason) VerifyAndParseEnvelope(
        RemoteAdminSignedEnvelope? envelope,
        DateTimeOffset nowUtc)
    {
        if (envelope is null
            || !string.Equals(envelope.Domain, SignatureDomain, StringComparison.Ordinal)
            || string.IsNullOrWhiteSpace(envelope.SignedText)
            || string.IsNullOrWhiteSpace(envelope.SignatureBase64Url))
        {
            return (null, "invalid_envelope");
        }

        // The keys are built in: nothing in a file or in the environment can add one.
        var payloadBytes = System.Text.Encoding.UTF8.GetBytes(envelope.SignedText);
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

        if (!this.TryRecordNonce(payload.Nonce, payload.IssuedAtUtc.AddSeconds(MaxCommandTtlSeconds), nowUtc))
        {
            return (payload, "nonce_replayed");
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
        IsEnabled(HostSettingsStore.TryLoad(HostSettingsStore.ResolveDefaultPath(AppContext.BaseDirectory)))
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

    private bool TryRecordNonce(string nonce, DateTimeOffset expiresAtUtc, DateTimeOffset nowUtc)
    {
        lock (this._nonceLock)
        {
            foreach (var expired in this._seenNonces.Where(kv => kv.Value <= nowUtc).Select(kv => kv.Key).ToArray())
            {
                this._seenNonces.Remove(expired);
            }

            if (this._seenNonces.ContainsKey(nonce))
            {
                return false;
            }

            this._seenNonces[nonce] = expiresAtUtc;
            return true;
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
                    return await this.ToggleEventAsync(payload, cancellationToken).ConfigureAwait(false);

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

    private async Task<(bool Ok, string? Error, JsonObject? Result, TimeSpan? RestartAfter)> ToggleEventAsync(RemoteAdminCommandPayload payload, CancellationToken cancellationToken)
    {
        if (Text(payload, "eventId") is not { } eventId
            || payload.Parameters?.TryGetValue("enabled", out var raw) != true
            || raw.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
        {
            return (false, "invalid_parameters", null, null);
        }

        if (this._eventToggleHandler is null)
        {
            // Nothing switches an event yet, so it isn't reported as done.
            return (false, "not_supported", null, null);
        }

        var isOn = raw.ValueKind == JsonValueKind.True;
        return await this._eventToggleHandler(eventId, isOn, cancellationToken).ConfigureAwait(false)
            ? (true, null, new JsonObject { ["eventId"] = eventId, ["enabled"] = isOn }, null)
            : (false, "event_toggle_failed", null, null);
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
}
