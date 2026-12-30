// <copyright file="RemoteAdminWorker.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.Startup;

using System.Globalization;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using HNMO.GameLogic;
using HNMO.Interfaces;
using HNMO.Security.Core;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

/// <summary>
/// Outbound-only HTTPS background worker (<c>RHA-AE-01</c>) that polls the HNMO Hub for signed remote-admin
/// commands, verifies <c>doc-*</c> Ed25519 signatures, enforces <c>TTL &lt;= 120s</c> and nonce replay protection,
/// executes only the 5 allowlisted actions, and posts acknowledgements.
/// Disabled by default (<c>RemoteAdmin:Enabled = false</c>) and opens zero listening ports.
/// </summary>
internal sealed class RemoteAdminWorker : BackgroundService
{
    /// <summary>Domain separation prefix for <c>RHA-AE-01</c> Ed25519 signatures.</summary>
    internal static readonly byte[] DomainPrefixBytes = "HNMO-REMOTE-ADMIN-V1\n"u8.ToArray();

    /// <summary>Active polling interval when commands are being processed.</summary>
    internal static readonly TimeSpan ActivePollInterval = TimeSpan.FromSeconds(15);

    /// <summary>Maximum idle/failure exponential backoff interval.</summary>
    internal static readonly TimeSpan MaxIdleBackoffInterval = TimeSpan.FromMinutes(5);

    /// <summary>Maximum allowed command TTL in seconds.</summary>
    internal const int MaxCommandTtlSeconds = 120;

    /// <summary>Maximum allowed future clock skew for <c>issuedAtUtc</c>.</summary>
    internal static readonly TimeSpan MaxFutureSkew = TimeSpan.FromMinutes(5);

    /// <summary>Environment variable override for <c>RemoteAdmin:Enabled</c>.</summary>
    internal const string EnabledEnvironmentVariable = "HNMO_REMOTE_ADMIN_ENABLED";

    /// <summary>Environment variable override for the <c>doc-*</c> Ed25519 public key PEM.</summary>
    internal const string PublicKeyEnvironmentVariable = "HNMO_REMOTE_ADMIN_PUBLIC_KEY_PEM";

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

    private static readonly HttpClient DefaultHttpClient = new() { Timeout = TimeSpan.FromSeconds(15) };

    private readonly IConfiguration _configuration;
    private readonly IServerProvider _servers;
    private readonly IServerRestartService _restartService;
    private readonly ILogger<RemoteAdminWorker> _logger;
    private readonly TimeProvider _timeProvider;
    private readonly HttpClient _httpClient;
    private readonly Func<string?> _hubBaseUrlResolver;
    private readonly Func<string, byte[]?> _publicKeyResolver;
    private readonly Func<string, bool, CancellationToken, Task<bool>>? _eventToggleHandler;
    private readonly Lock _nonceLock = new();
    private readonly Dictionary<string, DateTimeOffset> _seenNonces = new(StringComparer.Ordinal);

    private TimeSpan _currentDelay = ActivePollInterval;

    /// <summary>Initializes a new instance of the <see cref="RemoteAdminWorker"/> class.</summary>
    /// <param name="configuration">The application configuration.</param>
    /// <param name="servers">The local server provider.</param>
    /// <param name="restartService">The server restart service.</param>
    /// <param name="logger">The logger.</param>
    public RemoteAdminWorker(
        IConfiguration configuration,
        IServerProvider servers,
        IServerRestartService restartService,
        ILogger<RemoteAdminWorker> logger)
        : this(
            configuration,
            servers,
            restartService,
            logger,
            TimeProvider.System,
            DefaultHttpClient,
            () => DeveloperHub.Url,
            keyId => ResolveConfiguredPublicKey(configuration, keyId),
            null)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="RemoteAdminWorker"/> class for tests.</summary>
    internal RemoteAdminWorker(
        IConfiguration configuration,
        IServerProvider servers,
        IServerRestartService restartService,
        ILogger<RemoteAdminWorker> logger,
        TimeProvider timeProvider,
        HttpClient httpClient,
        Func<string?> hubBaseUrlResolver,
        Func<string, byte[]?>? publicKeyResolver = null,
        Func<string, bool, CancellationToken, Task<bool>>? eventToggleHandler = null)
    {
        this._configuration = configuration;
        this._servers = servers;
        this._restartService = restartService;
        this._logger = logger;
        this._timeProvider = timeProvider;
        this._httpClient = httpClient;
        this._hubBaseUrlResolver = hubBaseUrlResolver;
        this._publicKeyResolver = publicKeyResolver ?? (keyId => ResolveConfiguredPublicKey(configuration, keyId));
        this._eventToggleHandler = eventToggleHandler;
    }

    /// <summary>Gets the current polling delay (active 15s or exponential backoff).</summary>
    internal TimeSpan CurrentDelay => this._currentDelay;

    /// <summary>Determines whether remote admin polling is enabled (fail-closed default <c>false</c>).</summary>
    /// <param name="configuration">The configuration.</param>
    /// <returns><c>true</c> only when explicitly enabled; otherwise <c>false</c>.</returns>
    internal static bool IsEnabled(IConfiguration configuration)
    {
        var env = Environment.GetEnvironmentVariable(EnabledEnvironmentVariable);
        if (!string.IsNullOrWhiteSpace(env))
        {
            return env.Trim() is "1" or "true" or "TRUE" or "True";
        }

        return configuration.GetValue<bool>("RemoteAdmin:Enabled", false);
    }

    /// <summary>Runs one poll-verify-execute-ack cycle.</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The number of executed commands.</returns>
    internal async Task<int> PollOnceAsync(CancellationToken cancellationToken)
    {
        if (!IsEnabled(this._configuration))
        {
            return 0;
        }

        var baseUrl = this.ResolveHttpsHubBaseUrl();
        if (baseUrl is null)
        {
            return 0;
        }

        RemoteAdminPollResponse? pollResponse;
        try
        {
            var pollUri = $"{baseUrl}/api/remote-admin/poll";
            using var response = await this._httpClient.GetAsync(pollUri, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                this.AdvanceBackoff();
                return 0;
            }

            pollResponse = await response.Content.ReadFromJsonAsync<RemoteAdminPollResponse>(JsonOptions, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException)
        {
            this._logger.LogDebug(ex, "RemoteAdminWorker: Hub poll failed silently.");
            this.AdvanceBackoff();
            return 0;
        }

        var envelopes = pollResponse?.Commands;
        if (envelopes is null || envelopes.Count == 0)
        {
            this.AdvanceBackoff();
            return 0;
        }

        this._currentDelay = ActivePollInterval;
        var executedCount = 0;
        var pendingRestart = false;

        foreach (var envelope in envelopes)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var nowUtc = this._timeProvider.GetUtcNow();
            var (payload, rejectReason) = this.VerifyAndParseEnvelope(envelope, nowUtc);
            if (payload is null)
            {
                this._logger.LogDebug("RemoteAdminWorker: rejected envelope ({Reason}).", rejectReason);
                continue;
            }

            if (rejectReason is not null)
            {
                await this.TryPostAckAsync(
                    baseUrl,
                    new RemoteAdminAckRequest
                    {
                        CommandId = payload.CommandId,
                        Status = "rejected",
                        Reason = rejectReason,
                        ExecutedAtUtc = nowUtc,
                    },
                    cancellationToken).ConfigureAwait(false);
                continue;
            }

            var (ok, execReason, result, restartRequested) = await this.ExecuteAllowlistedActionAsync(payload, cancellationToken).ConfigureAwait(false);
            if (ok)
            {
                executedCount++;
            }

            await this.TryPostAckAsync(
                baseUrl,
                new RemoteAdminAckRequest
                {
                    CommandId = payload.CommandId,
                    Status = ok ? "executed" : "rejected",
                    Reason = execReason,
                    ExecutedAtUtc = this._timeProvider.GetUtcNow(),
                    Result = result,
                },
                cancellationToken).ConfigureAwait(false);

            if (restartRequested)
            {
                pendingRestart = true;
            }
        }

        if (pendingRestart && this._restartService.IsSupported)
        {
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
            || string.IsNullOrWhiteSpace(envelope.KeyId)
            || !envelope.KeyId.StartsWith("doc-", StringComparison.Ordinal)
            || string.IsNullOrWhiteSpace(envelope.PayloadBase64)
            || string.IsNullOrWhiteSpace(envelope.SignatureBase64))
        {
            return (null, "invalid_envelope");
        }

        var publicKeyPem = this._publicKeyResolver(envelope.KeyId);
        if (publicKeyPem is not { Length: > 0 })
        {
            return (null, "missing_public_key");
        }

        byte[] payloadBytes;
        byte[] signatureBytes;
        try
        {
            payloadBytes = Convert.FromBase64String(envelope.PayloadBase64.Trim());
            signatureBytes = Convert.FromBase64String(envelope.SignatureBase64.Trim());
        }
        catch (FormatException)
        {
            return (null, "invalid_base64");
        }

        if (signatureBytes.Length != Ed25519Verifier.SignatureSize
            || !Ed25519Verifier.VerifyDomainSeparatedPem(DomainPrefixBytes, payloadBytes, signatureBytes, publicKeyPem))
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
        if (!IsEnabled(this._configuration))
        {
            return;
        }

        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                await this.PollOnceAsync(stoppingToken).ConfigureAwait(false);
                await Task.Delay(this._currentDelay, this._timeProvider, stoppingToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // stopping
        }
    }

    private static byte[]? ResolveConfiguredPublicKey(IConfiguration configuration, string keyId)
    {
        if (!keyId.StartsWith("doc-", StringComparison.Ordinal))
        {
            return null;
        }

        var pem = Environment.GetEnvironmentVariable(PublicKeyEnvironmentVariable);
        if (string.IsNullOrWhiteSpace(pem))
        {
            pem = configuration[$"RemoteAdmin:Keys:{keyId}"];
        }

        if (string.IsNullOrWhiteSpace(pem))
        {
            pem = configuration["RemoteAdmin:PublicKeyPem"];
        }

        return string.IsNullOrWhiteSpace(pem) ? null : System.Text.Encoding.UTF8.GetBytes(pem.Trim());
    }

    private string? ResolveHttpsHubBaseUrl()
    {
        var raw = this._hubBaseUrlResolver()?.Trim().TrimEnd('/');
        if (string.IsNullOrWhiteSpace(raw)
            || !Uri.TryCreate(raw, UriKind.Absolute, out var uri)
            || !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return raw;
    }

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

    private async Task<(bool Ok, string? Reason, Dictionary<string, string>? Result, bool RestartRequested)> ExecuteAllowlistedActionAsync(
        RemoteAdminCommandPayload payload,
        CancellationToken cancellationToken)
    {
        var parameters = payload.Parameters ?? new Dictionary<string, string>(StringComparer.Ordinal);
        switch (payload.Action)
        {
            case "status_telemetry":
            {
                var servers = this._servers.Servers;
                var gameServers = servers.OfType<IGameServer>().ToArray();
                var result = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["serverCount"] = servers.Count.ToString(CultureInfo.InvariantCulture),
                    ["gameServerCount"] = gameServers.Length.ToString(CultureInfo.InvariantCulture),
                    ["onlinePlayers"] = LicensedPlayerLimit.Count.ToString(CultureInfo.InvariantCulture),
                    ["version"] = DeveloperHub.Version,
                };
                return (true, null, result, false);
            }

            case "global_notice":
            {
                if (!parameters.TryGetValue("message", out var message) || string.IsNullOrWhiteSpace(message) || message.Length > 512)
                {
                    return (false, "invalid_parameters", null, false);
                }

                var msgType = MessageType.GoldenCenter;
                if (parameters.TryGetValue("messageType", out var rawType) && !string.IsNullOrWhiteSpace(rawType))
                {
                    msgType = rawType.Trim().ToLowerInvariant() switch
                    {
                        "golden" => MessageType.GoldenCenter,
                        "blue" => MessageType.BlueNormal,
                        "slide" => MessageType.SlideNotice,
                        _ => MessageType.GoldenCenter,
                    };
                }

                var targets = this._servers.Servers.OfType<IGameServer>().ToArray();
                foreach (var target in targets)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    await target.SendGlobalMessageAsync(message, msgType).ConfigureAwait(false);
                }

                return (true, null, new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["sentServers"] = targets.Length.ToString(CultureInfo.InvariantCulture),
                }, false);
            }

            case "event_toggle":
            {
                if (!parameters.TryGetValue("event", out var eventName)
                    || string.IsNullOrWhiteSpace(eventName)
                    || !parameters.TryGetValue("enabled", out var rawEnabled)
                    || !bool.TryParse(rawEnabled, out var enabled))
                {
                    return (false, "invalid_parameters", null, false);
                }

                var applied = this._eventToggleHandler is null
                    || await this._eventToggleHandler(eventName.Trim(), enabled, cancellationToken).ConfigureAwait(false);
                return applied
                    ? (true, null, new Dictionary<string, string>(StringComparer.Ordinal)
                    {
                        ["event"] = eventName.Trim(),
                        ["enabled"] = enabled ? "true" : "false",
                    }, false)
                    : (false, "event_toggle_failed", null, false);
            }

            case "player_moderation":
            {
                if (!parameters.TryGetValue("operation", out var operation)
                    || string.IsNullOrWhiteSpace(operation)
                    || !parameters.TryGetValue("target", out var targetName)
                    || string.IsNullOrWhiteSpace(targetName))
                {
                    return (false, "invalid_parameters", null, false);
                }

                var gameServers = this._servers.Servers.OfType<IGameServer>().ToArray();
                var handled = false;
                switch (operation.Trim())
                {
                    case "disconnect_player":
                        foreach (var gs in gameServers)
                        {
                            if (await gs.DisconnectPlayerAsync(targetName.Trim()).ConfigureAwait(false))
                            {
                                handled = true;
                            }
                        }

                        break;
                    case "disconnect_account":
                        parameters.TryGetValue("reason", out var reason);
                        var blockMinutes = parameters.TryGetValue("blockMinutes", out var rawMinutes)
                            && int.TryParse(rawMinutes, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedMinutes)
                            && parsedMinutes > 0
                            ? parsedMinutes
                            : 0;
                        foreach (var gs in gameServers)
                        {
                            if (await gs.DisconnectAccountAsync(targetName.Trim(), reason, blockMinutes).ConfigureAwait(false))
                            {
                                handled = true;
                            }
                        }

                        break;
                    case "ban_player":
                        foreach (var gs in gameServers)
                        {
                            if (await gs.BanPlayerAsync(targetName.Trim()).ConfigureAwait(false))
                            {
                                handled = true;
                            }
                        }

                        break;
                    default:
                        return (false, "invalid_parameters", null, false);
                }

                return (true, null, new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["operation"] = operation.Trim(),
                    ["handled"] = handled ? "true" : "false",
                }, false);
            }

            case "safe_restart":
            {
                if (!this._restartService.IsSupported)
                {
                    return (false, "restart_not_supported", null, false);
                }

                return (true, null, new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["scheduled"] = "true",
                }, true);
            }

            default:
                return (false, "unknown_action", null, false);
        }
    }

    private async Task TryPostAckAsync(string baseUrl, RemoteAdminAckRequest ack, CancellationToken cancellationToken)
    {
        try
        {
            var ackUri = $"{baseUrl}/api/remote-admin/ack";
            using var response = await this._httpClient.PostAsJsonAsync(ackUri, ack, JsonOptions, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                this._logger.LogDebug("RemoteAdminWorker: ack returned {StatusCode} for {CommandId}.", response.StatusCode, ack.CommandId);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException)
        {
            this._logger.LogDebug(ex, "RemoteAdminWorker: Hub ack failed silently for {CommandId}.", ack.CommandId);
        }
    }
}
