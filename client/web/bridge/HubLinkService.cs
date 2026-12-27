// <copyright file="HubLinkService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using HNMO.Integrity;
using HNMO.Interfaces;

/// <summary>
/// Manages HNMO Hub account PKCE S256 host-linking sessions, offline signed receipt verification/persistence
/// in <c>save/developer-hub.json</c>, and best-effort unlink/refresh without touching running realm processes.
/// </summary>
internal sealed class HubLinkService
{
    /// <summary>Named <see cref="HttpClient"/> registered without redirects for Hub API calls.</summary>
    public const string HttpClientName = "hnmo-hub-link";

    private const int MinPollIntervalSeconds = 5;
    private const int MaxPendingSessions = 16;
    private const int MaxConsumedReplayEntries = 256;
    private static readonly TimeSpan SessionLifetime = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan UnlinkTimeout = TimeSpan.FromSeconds(3);

    private readonly string _stateFile;
    private readonly Func<HttpClient> _httpClientFactory;
    private readonly ILogger _logger;
    private readonly TimeProvider _timeProvider;
    private readonly Func<string> _machineIdProvider;
    private readonly Func<string> _legacyMachineIdProvider;
    private readonly Func<string> _folderCodeProvider;
    private readonly Func<string> _hubUrlProvider;
    private readonly Func<int> _loopbackPortProvider;
    private readonly byte[]? _overridePublicKeyPem;
    private readonly bool _allowTestOverrides;
    private readonly TestStoreHooks? _testStoreHooks;
    private readonly ConcurrentDictionary<string, PendingSession> _sessions = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, (HubLinkCallbackState Outcome, DateTimeOffset ExpiresUtc)> _callbackOutcomes = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, DateTimeOffset> _consumedNonces = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, DateTimeOffset> _consumedReceipts = new(StringComparer.Ordinal);

    /// <summary>Optional test-only store hooks supplied by <c>HNMO.Launcher.Tests</c> for isolated ephemeral key verification.</summary>
    internal delegate HostHubLinkStatus ReadStatusForTestsDelegate(
        string? stateFile,
        string? machineId,
        string? legacyMachineId,
        string? folderCode,
        DateTimeOffset? nowUtc,
        byte[]? overridePublicKeyPem);

    /// <summary>Optional test-only store hook supplied by <c>HNMO.Launcher.Tests</c> for persisting mock-signed receipts.</summary>
    internal delegate bool TrySaveVerifiedLinkForTestsDelegate(
        string stateFile,
        string? payloadBase64,
        string? signatureBase64,
        string? keyId,
        string? accountToken,
        string? machineId,
        string? legacyMachineId,
        string? folderCode,
        DateTimeOffset nowUtc,
        byte[]? overridePublicKeyPem,
        out HostLinkValidationResult result,
        string? expectedNonce = null);

    /// <summary>Test-only <see cref="HostAccountLinkStore"/> callbacks supplied by test assemblies.</summary>
    internal sealed record TestStoreHooks(
        ReadStatusForTestsDelegate ReadStatus,
        TrySaveVerifiedLinkForTestsDelegate TrySaveVerifiedLink);

    /// <summary>
    /// Initializes a new instance of the <see cref="HubLinkService"/> class.
    /// </summary>
    /// <param name="saveDirectory">Path to the host <c>save</c> folder holding <c>developer-hub.json</c>.</param>
    /// <param name="httpClientFactory">Factory returning the redirect-disabled Hub HTTP client.</param>
    /// <param name="logger">Logger instance (must never log secrets or tokens).</param>
    /// <param name="timeProvider">Optional clock override for tests.</param>
    /// <param name="machineIdProvider">Optional machine ID provider override for tests.</param>
    /// <param name="legacyMachineIdProvider">Optional legacy machine ID provider override for tests.</param>
    /// <param name="folderCodeProvider">Optional folder code provider override for tests.</param>
    /// <param name="hubUrlProvider">Optional Hub URL provider override for tests.</param>
    /// <param name="overridePublicKeyPem">Optional public key PEM override (ignored in Release production instances).</param>
    /// <param name="loopbackPortProvider">Optional local Bridge HTTP port provider for Hub <c>redirectKind: "loopback"</c>.</param>
    public HubLinkService(
        string saveDirectory,
        Func<HttpClient> httpClientFactory,
        ILogger logger,
        TimeProvider? timeProvider = null,
        Func<string>? machineIdProvider = null,
        Func<string>? legacyMachineIdProvider = null,
        Func<string>? folderCodeProvider = null,
        Func<string>? hubUrlProvider = null,
        byte[]? overridePublicKeyPem = null,
        Func<int>? loopbackPortProvider = null)
        : this(
            saveDirectory,
            httpClientFactory,
            logger,
            timeProvider,
            machineIdProvider,
            legacyMachineIdProvider,
            folderCodeProvider,
            hubUrlProvider,
            overridePublicKeyPem,
            loopbackPortProvider,
            allowTestOverrides: false,
            testStoreHooks: null)
    {
    }

    private HubLinkService(
        string saveDirectory,
        Func<HttpClient> httpClientFactory,
        ILogger logger,
        TimeProvider? timeProvider,
        Func<string>? machineIdProvider,
        Func<string>? legacyMachineIdProvider,
        Func<string>? folderCodeProvider,
        Func<string>? hubUrlProvider,
        byte[]? overridePublicKeyPem,
        Func<int>? loopbackPortProvider,
        bool allowTestOverrides,
        TestStoreHooks? testStoreHooks)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(saveDirectory);
        ArgumentNullException.ThrowIfNull(httpClientFactory);
        ArgumentNullException.ThrowIfNull(logger);

        this._stateFile = Path.Combine(saveDirectory, HubFolderLimits.StateFileName);
        this._httpClientFactory = httpClientFactory;
        this._logger = logger;
        this._timeProvider = timeProvider ?? TimeProvider.System;
        this._machineIdProvider = machineIdProvider ?? (() => HostMachineIdentity.MachineId);
        this._legacyMachineIdProvider = legacyMachineIdProvider ?? (() => HostMachineIdentity.LegacyMachineId);
        this._folderCodeProvider = folderCodeProvider ?? (() => FolderIdentity.CodeForSaveDirectory(saveDirectory));
        this._hubUrlProvider = hubUrlProvider ?? (() => DeveloperHubAddress.Url);
        this._loopbackPortProvider = loopbackPortProvider ?? (() => 8095);
        this._allowTestOverrides = allowTestOverrides;
        this._testStoreHooks = allowTestOverrides ? testStoreHooks : null;
#if !DEBUG
        this._overridePublicKeyPem = allowTestOverrides ? overridePublicKeyPem : null;
#else
        this._overridePublicKeyPem = overridePublicKeyPem;
#endif
    }

    /// <summary>
    /// Internal test-only factory exposed via <c>InternalsVisibleTo</c> allowing isolated test hosts
    /// in Release configuration to supply mock Hub origins and ephemeral verification public keys.
    /// </summary>
    internal static HubLinkService CreateForTests(
        string saveDirectory,
        Func<HttpClient> httpClientFactory,
        ILogger logger,
        TimeProvider? timeProvider = null,
        Func<string>? machineIdProvider = null,
        Func<string>? legacyMachineIdProvider = null,
        Func<string>? folderCodeProvider = null,
        Func<string>? hubUrlProvider = null,
        byte[]? overridePublicKeyPem = null,
        Func<int>? loopbackPortProvider = null,
        TestStoreHooks? testStoreHooks = null)
        => new(
            saveDirectory,
            httpClientFactory,
            logger,
            timeProvider,
            machineIdProvider,
            legacyMachineIdProvider,
            folderCodeProvider,
            hubUrlProvider,
            overridePublicKeyPem,
            loopbackPortProvider,
            allowTestOverrides: true,
            testStoreHooks: testStoreHooks);

    /// <summary>Gets the offline-verified host-link status without making any network requests.</summary>
    /// <returns>The verified <see cref="HostHubLinkStatus"/> containing no secrets.</returns>
    public HostHubLinkStatus GetStatus()
        => this._allowTestOverrides && this._testStoreHooks is { } hooks
            ? hooks.ReadStatus(
                this._stateFile,
                this._machineIdProvider(),
                this._legacyMachineIdProvider(),
                this._folderCodeProvider(),
                this._timeProvider.GetUtcNow(),
                this._overridePublicKeyPem)
            : HostAccountLinkStore.ReadStatus(
                this._stateFile,
                this._machineIdProvider(),
                this._legacyMachineIdProvider(),
                this._folderCodeProvider(),
                this._timeProvider.GetUtcNow(),
                this._overridePublicKeyPem);

    /// <summary>
    /// Gets the offline-verified host-link status and, when a valid same-machine receipt has a folder-mismatch
    /// soft warning while HNMO Hub is reachable, silently triggers a short-timeout refresh to re-sign with the
    /// current folder without ever locking out offline hosts.
    /// </summary>
    /// <param name="ct">Request cancellation token.</param>
    /// <returns>Updated verified <see cref="HostHubLinkStatus"/> containing no secrets.</returns>
    /// <summary>Gets the current offline status and proactively refreshes when folder-mismatched or nearing the 35-day expiry window while online.</summary>
    /// <param name="ct">Request cancellation token.</param>
    /// <returns>Updated verified <see cref="HostHubLinkStatus"/> containing no secrets.</returns>
    public async Task<HostHubLinkStatus> GetStatusAndSyncFolderIfOnlineAsync(CancellationToken ct)
    {
        var current = this.GetStatus();
        if (!current.IsLinked
            || string.IsNullOrEmpty(HostAccountLinkStore.TryReadAccountToken(this._stateFile))
            || !TryParseSafeHubOrigin(this._hubUrlProvider(), this._allowTestOverrides, out _, out _))
        {
            return current;
        }

        var now = this._timeProvider.GetUtcNow();
        var needsProactiveRefresh = current.FolderMismatchWarning || this.IsDueForProactiveRefresh(now);
        if (!needsProactiveRefresh || now < this._nextAutoRefreshAttemptUtc)
        {
            return current;
        }

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(AutoRefreshTimeout);
        try
        {
            _ = await this.RefreshCoreAsync(isAutomatic: true, timeoutCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            this.SetAutoRefreshCooldown(now + AutoRefreshFailureCooldown);
            this._logger.LogDebug("Proactive Hub-link refresh timed out; using offline-verified receipt.");
        }

        return this.GetStatus();
    }

    /// <summary>Starts the background Hub-link cadence loop (once per instance) to renew receipts before the 35-day expiry ceiling.</summary>
    /// <param name="interval">Polling interval between checks.</param>
    /// <param name="stopping">Cancellation token signalled on host shutdown.</param>
    /// <param name="initialDelay">Optional delay before the first background tick (defaults to <paramref name="interval"/>).</param>
    public void Start(TimeSpan interval, CancellationToken stopping, TimeSpan? initialDelay = null)
    {
        if (Interlocked.Exchange(ref this._backgroundStarted, 1) != 0)
        {
            return;
        }

        var effectiveInterval = interval > TimeSpan.Zero ? interval : DefaultBackgroundRefreshInterval;
        var firstDelay = initialDelay is { } delay && delay >= TimeSpan.Zero ? delay : effectiveInterval;
        _ = Task.Run(async () =>
        {
            if (firstDelay > TimeSpan.Zero)
            {
                try
                {
                    await Task.Delay(firstDelay, stopping).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
            }

            while (!stopping.IsCancellationRequested)
            {
                try
                {
                    await this.GetStatusAndSyncFolderIfOnlineAsync(stopping).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (stopping.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception ex)
                {
                    this._logger.LogDebug(ex, "Background Hub-link refresh tick skipped; local offline link remains valid.");
                }

                try
                {
                    await Task.Delay(effectiveInterval, stopping).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
            }
        });
    }

    /// <summary>Starts a PKCE S256 host-link sign-in session with the configured HNMO Hub origin.</summary>
    /// <param name="ct">Request cancellation token.</param>
    /// <returns>HTTP status code and JSON-safe payload containing <c>sessionId</c> and <c>startUrl</c>.</returns>
    public async Task<HubLinkResponse> StartAsync(CancellationToken ct)
    {
        this.PruneExpiredSessions();
        this.PruneConsumedReplayState();

        if (!TryParseSafeHubOrigin(this._hubUrlProvider(), this._allowTestOverrides, out var hubOrigin, out var originError))
        {
            return new HubLinkResponse(StatusCodes.Status400BadRequest, new { ok = false, error = originError });
        }

        var codeVerifier = GenerateBase64UrlToken(32);
        var challenge = ComputeS256Challenge(codeVerifier);
        var state = GenerateBase64UrlToken(24);
        var nonce = GenerateBase64UrlToken(24);

        try
        {
            var client = this._httpClientFactory();
            using var req = new HttpRequestMessage(HttpMethod.Post, new Uri(hubOrigin!, "/api/auth/client/start"))
            {
                Content = JsonContent.Create(new
                {
                    codeChallenge = challenge,
                    codeChallengeMethod = "S256",
                    clientState = state,
                    redirectKind = "loopback",
                    loopbackPort = this.ResolveLoopbackPort(),
                    nonce,
                }),
            };

            using var resp = await client.SendAsync(req, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
            {
                return new HubLinkResponse(StatusCodes.Status502BadGateway, new { ok = false, error = "Hub auth start failed." });
            }

            var raw = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            var root = JsonNode.Parse(raw) as JsonObject;
            var pollId = root?["pollId"]?.GetValue<string>()?.Trim();
            var pollSecret = root?["pollSecret"]?.GetValue<string>()?.Trim();
            var rawStartUrl = root?["startUrl"]?.GetValue<string>()?.Trim();

            if (string.IsNullOrEmpty(pollId) || string.IsNullOrEmpty(pollSecret) || string.IsNullOrEmpty(rawStartUrl))
            {
                return new HubLinkResponse(StatusCodes.Status502BadGateway, new { ok = false, error = "Hub returned incomplete auth start payload." });
            }

            if (!TryResolveSameOriginStartUrl(hubOrigin!, rawStartUrl, this._allowTestOverrides, out var safeStartUrl))
            {
                return new HubLinkResponse(StatusCodes.Status502BadGateway, new { ok = false, error = "Hub returned an unsafe or cross-origin start URL." });
            }

            var sessionId = GenerateBase64UrlToken(24);
            var now = this._timeProvider.GetUtcNow();
            var session = new PendingSession(
                sessionId,
                hubOrigin!,
                pollId,
                pollSecret,
                codeVerifier,
                state,
                nonce,
                safeStartUrl!,
                now,
                now);

            this._sessions[sessionId] = session;
            this.EnforceMaxPendingSessions();

            return new HubLinkResponse(StatusCodes.Status200OK, new
            {
                ok = true,
                sessionId,
                startUrl = safeStartUrl,
            });
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException)
        {
            this._logger.LogWarning(ex, "Hub link start failed.");
            return new HubLinkResponse(StatusCodes.Status502BadGateway, new { ok = false, error = "Unable to reach HNMO Hub." });
        }
    }

    /// <summary>Polls an active PKCE session, honors <c>429 Retry-After</c>, exchanges the auth code, and persists verified receipts.</summary>
    /// <param name="sessionId">Local pending session identifier returned by <see cref="StartAsync"/>.</param>
    /// <param name="ct">Request cancellation token.</param>
    /// <returns>HTTP status code and safe status payload without tokens.</returns>
    public async Task<HubLinkResponse> PollAsync(string? sessionId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(sessionId) || !this._sessions.TryGetValue(sessionId.Trim(), out var session))
        {
            return new HubLinkResponse(StatusCodes.Status404NotFound, new { ok = false, status = "not_found", isLinked = false, error = "Hub link session not found." });
        }

        await session.Gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (session.Completed || !this._sessions.ContainsKey(session.SessionId))
            {
                return new HubLinkResponse(StatusCodes.Status409Conflict, new { ok = false, status = "replay", isLinked = false, error = "Hub link session has already been consumed." });
            }

            var now = this._timeProvider.GetUtcNow();
            if (now - session.CreatedUtc > SessionLifetime)
            {
                this._sessions.TryRemove(session.SessionId, out _);
                return new HubLinkResponse(StatusCodes.Status410Gone, new { ok = false, status = "expired", isLinked = false, error = "Hub link session expired." });
            }

            if (now < session.NextAllowedPollUtc)
            {
                var remaining = Math.Max(1, (int)Math.Ceiling((session.NextAllowedPollUtc - now).TotalSeconds));
                return new HubLinkResponse(StatusCodes.Status200OK, new
                {
                    ok = true,
                    status = "pending",
                    isLinked = false,
                    retryAfterSeconds = remaining,
                });
            }

            var client = this._httpClientFactory();
            using var pollReq = new HttpRequestMessage(
                HttpMethod.Get,
                new Uri(session.HubOrigin, $"/api/auth/client/poll?pollId={Uri.EscapeDataString(session.PollId)}"));
            pollReq.Headers.TryAddWithoutValidation("x-hnmo-poll-secret", session.PollSecret);

            using var pollResp = await client.SendAsync(pollReq, ct).ConfigureAwait(false);
            if (pollResp.StatusCode == HttpStatusCode.TooManyRequests)
            {
                var retryAfter = ResolveRetryAfterSeconds(pollResp);
                session.NextAllowedPollUtc = this._timeProvider.GetUtcNow().AddSeconds(retryAfter);
                return new HubLinkResponse(StatusCodes.Status200OK, new
                {
                    ok = true,
                    status = "pending",
                    isLinked = false,
                    retryAfterSeconds = retryAfter,
                });
            }

            if (pollResp.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone)
            {
                this._sessions.TryRemove(session.SessionId, out _);
                this.RecordCallbackOutcome(session.State, HubLinkCallbackState.Refused);
                return new HubLinkResponse(StatusCodes.Status410Gone, new { ok = false, status = "expired", isLinked = false, error = "Hub link session expired." });
            }

            if (!pollResp.IsSuccessStatusCode)
            {
                return new HubLinkResponse(StatusCodes.Status502BadGateway, new { ok = false, status = "error", isLinked = false, error = "Hub poll request failed." });
            }

            var pollJson = JsonNode.Parse(await pollResp.Content.ReadAsStringAsync(ct).ConfigureAwait(false)) as JsonObject;
            var pollStatus = pollJson?["status"]?.GetValue<string>()?.Trim();
            var pollState = pollJson?["state"]?.GetValue<string>()?.Trim();
            var authCode = pollJson?["authCode"]?.GetValue<string>()?.Trim();

            if (!string.IsNullOrEmpty(pollState) && !FixedTimeEquals(pollState, session.State))
            {
                this._sessions.TryRemove(session.SessionId, out _);
                this.RecordCallbackOutcome(session.State, HubLinkCallbackState.Refused);
                return new HubLinkResponse(StatusCodes.Status400BadRequest, new { ok = false, status = "invalid", isLinked = false, error = "Hub poll response state mismatch." });
            }

            if (string.Equals(pollStatus, "expired", StringComparison.OrdinalIgnoreCase))
            {
                this._sessions.TryRemove(session.SessionId, out _);
                this.RecordCallbackOutcome(session.State, HubLinkCallbackState.Refused);
                return new HubLinkResponse(StatusCodes.Status410Gone, new { ok = false, status = "expired", isLinked = false, error = "Hub link session expired." });
            }

            if (string.Equals(pollStatus, "refused", StringComparison.OrdinalIgnoreCase)
                || string.Equals(pollStatus, "denied", StringComparison.OrdinalIgnoreCase)
                || string.Equals(pollStatus, "rejected", StringComparison.OrdinalIgnoreCase)
                || string.Equals(pollStatus, "cancelled", StringComparison.OrdinalIgnoreCase))
            {
                this._sessions.TryRemove(session.SessionId, out _);
                this.RecordCallbackOutcome(session.State, HubLinkCallbackState.Refused);
                return new HubLinkResponse(StatusCodes.Status403Forbidden, new { ok = false, status = "refused", isLinked = false, error = "Hub link request was refused." });
            }

            if (!string.Equals(pollStatus, "ready", StringComparison.OrdinalIgnoreCase) || string.IsNullOrEmpty(authCode))
            {
                session.NextAllowedPollUtc = this._timeProvider.GetUtcNow().AddSeconds(MinPollIntervalSeconds);
                return new HubLinkResponse(StatusCodes.Status200OK, new
                {
                    ok = true,
                    status = "pending",
                    isLinked = false,
                    retryAfterSeconds = MinPollIntervalSeconds,
                });
            }

            if (string.IsNullOrEmpty(pollState) || !FixedTimeEquals(pollState, session.State))
            {
                this._sessions.TryRemove(session.SessionId, out _);
                this.RecordCallbackOutcome(session.State, HubLinkCallbackState.Refused);
                return new HubLinkResponse(StatusCodes.Status400BadRequest, new { ok = false, status = "invalid", isLinked = false, error = "Hub poll response is missing matching state." });
            }

            if (this._consumedNonces.ContainsKey(session.Nonce))
            {
                this._sessions.TryRemove(session.SessionId, out _);
                this.RecordCallbackOutcome(session.State, HubLinkCallbackState.Refused);
                return new HubLinkResponse(StatusCodes.Status400BadRequest, new { ok = false, status = "replay", isLinked = false, error = "Hub link session nonce has already been consumed." });
            }

            var machine = this._machineIdProvider();
            var legacyMachine = this._legacyMachineIdProvider();
            var folder = this._folderCodeProvider();

            using var exchangeReq = new HttpRequestMessage(
                HttpMethod.Post,
                new Uri(session.HubOrigin, "/api/auth/client/exchange"))
            {
                Content = JsonContent.Create(new
                {
                    authCode,
                    code_verifier = session.CodeVerifier,
                    pollId = session.PollId,
                    nonce = session.Nonce,
                    machine,
                    legacyMachine = string.IsNullOrWhiteSpace(legacyMachine) ? null : legacyMachine,
                    folder = string.IsNullOrWhiteSpace(folder) ? null : folder,
                }),
            };

            using var exchangeResp = await client.SendAsync(exchangeReq, ct).ConfigureAwait(false);
            if (exchangeResp.StatusCode is HttpStatusCode.ServiceUnavailable
                or HttpStatusCode.RequestTimeout
                or (HttpStatusCode)425
                or HttpStatusCode.TooManyRequests)
            {
                if (exchangeResp.StatusCode == HttpStatusCode.TooManyRequests)
                {
                    session.NextAllowedPollUtc = this._timeProvider.GetUtcNow().AddSeconds(ResolveRetryAfterSeconds(exchangeResp));
                }

                return new HubLinkResponse(StatusCodes.Status503ServiceUnavailable, new { ok = false, status = "unavailable", isLinked = false, error = "Host link signing is currently unavailable on Hub." });
            }

            if (!exchangeResp.IsSuccessStatusCode)
            {
                if ((int)exchangeResp.StatusCode is >= 400 and < 500)
                {
                    this._sessions.TryRemove(session.SessionId, out _);
                    this.RecordCallbackOutcome(session.State, HubLinkCallbackState.Refused);
                    if (exchangeResp.StatusCode == HttpStatusCode.Forbidden)
                    {
                        return new HubLinkResponse(StatusCodes.Status403Forbidden, new { ok = false, status = "refused", isLinked = false, error = "Hub link request was refused." });
                    }
                }

                return new HubLinkResponse(StatusCodes.Status502BadGateway, new { ok = false, status = "error", isLinked = false, error = "Hub auth code exchange failed." });
            }

            var exchangeJson = JsonNode.Parse(await exchangeResp.Content.ReadAsStringAsync(ct).ConfigureAwait(false)) as JsonObject;
            var accountToken = exchangeJson?["accountToken"]?.GetValue<string>()?.Trim();
            var hostLinkObj = exchangeJson?["hostLink"] as JsonObject;
            var payload = hostLinkObj?["payload"]?.GetValue<string>();
            var signature = hostLinkObj?["signature"]?.GetValue<string>();
            var keyId = hostLinkObj?["keyId"]?.GetValue<string>();

            var receiptReplayKey = ComputeReceiptReplayKey(payload, signature);
            if (!string.IsNullOrEmpty(receiptReplayKey) && this._consumedReceipts.ContainsKey(receiptReplayKey))
            {
                this._sessions.TryRemove(session.SessionId, out _);
                this.RecordCallbackOutcome(session.State, HubLinkCallbackState.Refused);
                return new HubLinkResponse(StatusCodes.Status400BadRequest, new { ok = false, status = "replay", isLinked = false, error = "Host-link receipt replay detected." });
            }

            var keyResolution = this.ResolveVerificationKey();
            if (keyResolution.ErrorResponse is { } keyError)
            {
                return keyError;
            }

            var verifyNow = this._timeProvider.GetUtcNow();
            if (!this._consumedNonces.TryAdd(session.Nonce, verifyNow))
            {
                this._sessions.TryRemove(session.SessionId, out _);
                this.RecordCallbackOutcome(session.State, HubLinkCallbackState.Refused);
                return new HubLinkResponse(StatusCodes.Status400BadRequest, new { ok = false, status = "replay", isLinked = false, error = "Hub link session nonce has already been consumed." });
            }

            HostLinkValidationResult verification;
            var saved = this._allowTestOverrides && this._testStoreHooks is { } hooks
                ? hooks.TrySaveVerifiedLink(
                    this._stateFile,
                    payload,
                    signature,
                    keyId,
                    accountToken,
                    machine,
                    legacyMachine,
                    folder,
                    verifyNow,
                    keyResolution.KeyPemBytes,
                    out verification,
                    expectedNonce: session.Nonce)
                : HostAccountLinkStore.TrySaveVerifiedLink(
                    this._stateFile,
                    payload,
                    signature,
                    keyId,
                    accountToken,
                    machine,
                    legacyMachine,
                    folder,
                    verifyNow,
                    overridePublicKeyPem: null,
                    out verification,
                    pinnedPublicKeyPem: null,
                    expectedNonce: session.Nonce);

            if (!saved)
            {
                this._sessions.TryRemove(session.SessionId, out _);
                this.RecordCallbackOutcome(session.State, HubLinkCallbackState.Refused);
                this._logger.LogWarning("Rejected host-link receipt from Hub exchange: {Status}", verification.Status);
                return new HubLinkResponse(StatusCodes.Status400BadRequest, new
                {
                    ok = false,
                    status = "invalid",
                    isLinked = false,
                    error = verification.Reason,
                });
            }

            if (!string.IsNullOrEmpty(receiptReplayKey))
            {
                this._consumedReceipts[receiptReplayKey] = verifyNow;
            }

            this.RecordCallbackOutcome(session.State, HubLinkCallbackState.Linked);
            session.Completed = true;
            this._sessions.TryRemove(session.SessionId, out _);
            return LinkedResponse(this.GetStatus());
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException)
        {
            this._logger.LogWarning(ex, "Hub link poll/exchange failed.");
            return new HubLinkResponse(StatusCodes.Status502BadGateway, new { ok = false, status = "error", isLinked = false, error = "Unable to complete HNMO Hub link." });
        }
        finally
        {
            session.Gate.Release();
        }
    }

    /// <summary>
    /// Reads only this program's own link-session state matching <paramref name="state"/>
    /// without storing or logging the value from the browser address bar.
    /// </summary>
    public HubLinkCallbackState GetCallbackState(string? state)
    {
        if (string.IsNullOrWhiteSpace(state) || state.Length > 256)
        {
            return HubLinkCallbackState.Neutral;
        }

        var now = this._timeProvider.GetUtcNow();
        foreach (var session in this._sessions.Values)
        {
            if (now - session.CreatedUtc > SessionLifetime)
            {
                continue;
            }

            if (!session.Completed && FixedTimeEquals(session.State, state))
            {
                return HubLinkCallbackState.Pending;
            }
        }

        var digest = HashCallbackState(state);
        if (this._callbackOutcomes.TryGetValue(digest, out var recorded))
        {
            if (recorded.ExpiresUtc > now)
            {
                return recorded.Outcome;
            }

            this._callbackOutcomes.TryRemove(digest, out _);
        }

        return HubLinkCallbackState.Neutral;
    }

    private void RecordCallbackOutcome(string sessionState, HubLinkCallbackState outcome)
    {
        if (string.IsNullOrEmpty(sessionState))
        {
            return;
        }

        var now = this._timeProvider.GetUtcNow();
        foreach (var entry in this._callbackOutcomes)
        {
            if (entry.Value.ExpiresUtc <= now)
            {
                this._callbackOutcomes.TryRemove(entry.Key, out _);
            }
        }

        if (this._callbackOutcomes.Count >= MaxConsumedReplayEntries)
        {
            string? oldestKey = null;
            var oldestExpiry = DateTimeOffset.MaxValue;
            foreach (var entry in this._callbackOutcomes)
            {
                if (entry.Value.ExpiresUtc < oldestExpiry)
                {
                    oldestExpiry = entry.Value.ExpiresUtc;
                    oldestKey = entry.Key;
                }
            }

            if (oldestKey is not null)
            {
                this._callbackOutcomes.TryRemove(oldestKey, out _);
            }
        }

        this._callbackOutcomes[HashCallbackState(sessionState)] = (outcome, now + SessionLifetime);
    }

    private static string HashCallbackState(string state)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(state)));

    /// <summary>Refreshes the bound host link against Hub and clears local proof immediately if Hub returns <c>409 not-linked</c>.</summary>
    /// <param name="ct">Request cancellation token.</param>
    /// <returns>HTTP status code and updated offline-verified link status.</returns>
    public Task<HubLinkResponse> RefreshAsync(CancellationToken ct)
        => this.RefreshCoreAsync(isAutomatic: false, ct);

    private async Task<HubLinkResponse> RefreshCoreAsync(bool isAutomatic, CancellationToken ct)
    {
        await this._refreshGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var now = this._timeProvider.GetUtcNow();
            if (isAutomatic && now < this._nextAutoRefreshAttemptUtc)
            {
                return StatusResponse(this.GetStatus());
            }

            var current = this.GetStatus();
            var accountToken = HostAccountLinkStore.TryReadAccountToken(this._stateFile);
            if (!current.IsLinked || string.IsNullOrEmpty(accountToken))
            {
                return StatusResponse(current);
            }

            if (!TryParseSafeHubOrigin(this._hubUrlProvider(), this._allowTestOverrides, out var hubOrigin, out _))
            {
                return StatusResponse(current);
            }

            var machine = this._machineIdProvider();
            var legacyMachine = this._legacyMachineIdProvider();
            var folder = this._folderCodeProvider();

            try
            {
                var client = this._httpClientFactory();
                using var req = new HttpRequestMessage(HttpMethod.Post, new Uri(hubOrigin!, "/api/account/host-link/refresh"))
                {
                    Content = JsonContent.Create(new
                    {
                        machine,
                        legacyMachine = string.IsNullOrWhiteSpace(legacyMachine) ? null : legacyMachine,
                        folder = string.IsNullOrWhiteSpace(folder) ? null : folder,
                    }),
                };
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accountToken);
                req.Headers.TryAddWithoutValidation("x-hnmo-account", "1");

                using var resp = await client.SendAsync(req, ct).ConfigureAwait(false);
                if (resp.StatusCode == HttpStatusCode.Conflict)
                {
                    long? revokedRev = null;
                    try
                    {
                        var conflictJson = JsonNode.Parse(await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false)) as JsonObject;
                        if (conflictJson?["rev"] is JsonValue revVal && revVal.TryGetValue<long>(out var revNum))
                        {
                            revokedRev = revNum;
                        }
                    }
                    catch (JsonException)
                    {
                    }

                    HostAccountLinkStore.RecordRevokedRevisionAndClearLink(this._stateFile, revokedRev);
                    this.SetAutoRefreshCooldown(DateTimeOffset.MinValue);
                    return StatusResponse(this.GetStatus());
                }

                if (resp.StatusCode == HttpStatusCode.TooManyRequests)
                {
                    var retrySeconds = ResolveAutoRefreshRetryAfterSeconds(resp, now);
                    this.SetAutoRefreshCooldown(now.AddSeconds(retrySeconds));
                    return StatusResponse(this.GetStatus());
                }

                if (!resp.IsSuccessStatusCode)
                {
                    if ((int)resp.StatusCode >= 500 || resp.StatusCode == HttpStatusCode.RequestTimeout)
                    {
                        this.SetAutoRefreshCooldown(now + AutoRefreshFailureCooldown);
                    }

                    return StatusResponse(this.GetStatus());
                }

                var okJson = JsonNode.Parse(await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false)) as JsonObject;
                var hostLinkObj = okJson?["hostLink"] as JsonObject;
                if (hostLinkObj is not null)
                {
                    var payload = hostLinkObj["payload"]?.GetValue<string>();
                    var signature = hostLinkObj["signature"]?.GetValue<string>();
                    var keyId = hostLinkObj["keyId"]?.GetValue<string>();
                    var keyResolution = this.ResolveVerificationKey();
                    if (keyResolution.ErrorResponse is null)
                    {
                        var verifyNow = this._timeProvider.GetUtcNow();

                        // No token: the one in the file stays, since the server may have got a newer one meanwhile.
                        var saved = this._allowTestOverrides && this._testStoreHooks is { } hooks
                            ? hooks.TrySaveVerifiedLink(
                                this._stateFile,
                                payload,
                                signature,
                                keyId,
                                null,
                                machine,
                                legacyMachine,
                                folder,
                                verifyNow,
                                keyResolution.KeyPemBytes,
                                out _)
                            : HostAccountLinkStore.TrySaveVerifiedLink(
                                this._stateFile,
                                payload,
                                signature,
                                keyId,
                                null,
                                machine,
                                legacyMachine,
                                folder,
                                verifyNow,
                                overridePublicKeyPem: null,
                                out _,
                                pinnedPublicKeyPem: null);
                        if (saved)
                        {
                            this.SetAutoRefreshCooldown(DateTimeOffset.MinValue);
                        }
                        else
                        {
                            this.SetAutoRefreshCooldown(now + AutoRefreshFailureCooldown);
                        }
                    }
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException)
            {
                this.SetAutoRefreshCooldown(now + AutoRefreshFailureCooldown);
                this._logger.LogDebug(ex, "Hub link refresh skipped while offline.");
            }

            return StatusResponse(this.GetStatus());
        }
        finally
        {
            this._refreshGate.Release();
        }
    }

    /// <summary>
    /// Clears the local Hub link and token immediately without ever stopping running games,
    /// then sends a short-timeout best-effort notification to Hub <c>/api/account/unlink-server</c>.
    /// </summary>
    /// <param name="ct">Request cancellation token.</param>
    /// <returns>Unlinked status response (<c>ok = true, isLinked = false</c>).</returns>
    public async Task<HubLinkResponse> UnlinkAsync(CancellationToken ct)
    {
        var accountToken = HostAccountLinkStore.TryReadAccountToken(this._stateFile);
        var machine = this._machineIdProvider();
        var folder = this._folderCodeProvider();

        // Always clear locally first so offline unlink cannot be blocked by Hub availability.
        HostAccountLinkStore.ClearLink(this._stateFile);

        if (!string.IsNullOrEmpty(accountToken) && TryParseSafeHubOrigin(this._hubUrlProvider(), this._allowTestOverrides, out var hubOrigin, out _))
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(UnlinkTimeout);
            try
            {
                var client = this._httpClientFactory();
                using var req = new HttpRequestMessage(HttpMethod.Post, new Uri(hubOrigin!, "/api/account/unlink-server"))
                {
                    Content = JsonContent.Create(new { machine, folder = string.IsNullOrWhiteSpace(folder) ? null : folder }),
                };
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accountToken);
                req.Headers.TryAddWithoutValidation("x-hnmo-account", "1");
                using var resp = await client.SendAsync(req, timeoutCts.Token).ConfigureAwait(false);
                if (resp.IsSuccessStatusCode)
                {
                    var body = JsonNode.Parse(await resp.Content.ReadAsStringAsync(timeoutCts.Token).ConfigureAwait(false)) as JsonObject;
                    if (body?["rev"] is JsonValue revVal && revVal.TryGetValue<long>(out var revNum))
                    {
                        HostAccountLinkStore.RecordRevokedRevisionAndClearLink(this._stateFile, revNum);
                    }
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException)
            {
                this._logger.LogDebug(ex, "Best-effort Hub unlink notification did not complete.");
            }
        }

        return new HubLinkResponse(StatusCodes.Status200OK, new
        {
            ok = true,
            isLinked = false,
            maskedEmail = (string?)null,
            accountId = (string?)null,
            authMethods = Array.Empty<string>(),
            linkedAtUtc = (DateTimeOffset?)null,
            folderMismatchWarning = false,
            reason = "Not linked",
        });
    }

    private static HubLinkResponse StatusResponse(HostHubLinkStatus status)
        => new(StatusCodes.Status200OK, new
        {
            ok = true,
            isLinked = status.IsLinked,
            maskedEmail = status.MaskedEmail,
            accountId = status.AccountId,
            authMethods = status.AuthMethods,
            linkedAtUtc = status.LinkedAtUtc,
            folderMismatchWarning = status.FolderMismatchWarning,
            reason = status.Reason,
        });

    private static HubLinkResponse LinkedResponse(HostHubLinkStatus status)
        => new(StatusCodes.Status200OK, new
        {
            ok = true,
            status = status.IsLinked ? "linked" : "invalid",
            isLinked = status.IsLinked,
            maskedEmail = status.MaskedEmail,
            accountId = status.AccountId,
            authMethods = status.AuthMethods,
            linkedAtUtc = status.LinkedAtUtc,
            folderMismatchWarning = status.FolderMismatchWarning,
            reason = status.Reason,
        });

    private int ResolveLoopbackPort()
    {
        var port = this._loopbackPortProvider();
        return port is >= 1024 and <= 65535 ? port : 8095;
    }

    private static bool TryParseSafeHubOrigin(string? rawUrl, bool allowNonProductionOrigins, out Uri? origin, out string error)
    {
        origin = null;
        if (string.IsNullOrWhiteSpace(rawUrl)
            || rawUrl.Trim().Equals("off", StringComparison.OrdinalIgnoreCase)
            || rawUrl.Trim().Equals("none", StringComparison.OrdinalIgnoreCase))
        {
            error = "HNMO Hub URL is disabled or not configured.";
            return false;
        }

        if (!Uri.TryCreate(rawUrl.Trim(), UriKind.Absolute, out var parsed)
            || !string.IsNullOrEmpty(parsed.UserInfo))
        {
            error = "HNMO Hub URL is not configured or invalid.";
            return false;
        }

        if (!allowNonProductionOrigins)
        {
#if !DEBUG
            if (parsed.Scheme == Uri.UriSchemeHttps
                && parsed.IsDefaultPort
                && string.Equals(parsed.Host, "hnmo.au", StringComparison.OrdinalIgnoreCase))
            {
                origin = new Uri(parsed.GetLeftPart(UriPartial.Authority), UriKind.Absolute);
                error = string.Empty;
                return true;
            }

            error = "HNMO Hub URL must use HTTPS on hnmo.au in Release builds.";
            return false;
#endif
        }

        if (parsed.Scheme == Uri.UriSchemeHttps)
        {
            origin = new Uri(parsed.GetLeftPart(UriPartial.Authority), UriKind.Absolute);
            error = string.Empty;
            return true;
        }

        if (parsed.Scheme == Uri.UriSchemeHttp && parsed.IsLoopback)
        {
            origin = new Uri(parsed.GetLeftPart(UriPartial.Authority), UriKind.Absolute);
            error = string.Empty;
            return true;
        }

        error = "HNMO Hub URL must use HTTPS (or loopback HTTP).";
        return false;
    }

    private static bool TryResolveSameOriginStartUrl(Uri hubOrigin, string rawStartUrl, bool allowNonProductionOrigins, out string? safeStartUrl)
    {
        safeStartUrl = null;
        if (rawStartUrl.StartsWith("//", StringComparison.Ordinal))
        {
            return false;
        }

        if (!Uri.TryCreate(rawStartUrl, UriKind.RelativeOrAbsolute, out var parsed))
        {
            return false;
        }

        var resolved = parsed.IsAbsoluteUri ? parsed : new Uri(hubOrigin, parsed);
        if (!string.IsNullOrEmpty(resolved.UserInfo))
        {
            return false;
        }

        if (!allowNonProductionOrigins)
        {
#if !DEBUG
            if (resolved.Scheme != Uri.UriSchemeHttps
                || !resolved.IsDefaultPort
                || !string.Equals(resolved.Host, "hnmo.au", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
#endif
        }

        if (resolved.Scheme != Uri.UriSchemeHttps && !(resolved.Scheme == Uri.UriSchemeHttp && resolved.IsLoopback))
        {
            return false;
        }

        if (!string.Equals(
                resolved.GetLeftPart(UriPartial.Authority),
                hubOrigin.GetLeftPart(UriPartial.Authority),
                StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        safeStartUrl = resolved.ToString();
        return true;
    }

    private static int ResolveRetryAfterSeconds(HttpResponseMessage response)
    {
        if (response.Headers.RetryAfter?.Delta is { } delta)
        {
            return Math.Max(MinPollIntervalSeconds, (int)Math.Ceiling(delta.TotalSeconds));
        }

        if (response.Headers.RetryAfter?.Date is { } retryDate)
        {
            var seconds = (int)Math.Ceiling((retryDate - DateTimeOffset.UtcNow).TotalSeconds);
            return Math.Max(MinPollIntervalSeconds, seconds);
        }

        return MinPollIntervalSeconds;
    }

    private static string GenerateBase64UrlToken(int byteLength)
        => ToBase64Url(RandomNumberGenerator.GetBytes(byteLength));

    private static string ComputeS256Challenge(string codeVerifier)
        => ToBase64Url(SHA256.HashData(Encoding.ASCII.GetBytes(codeVerifier)));

    private static string ToBase64Url(byte[] bytes)
        => Convert.ToBase64String(bytes).Replace('+', '-').Replace('/', '_').TrimEnd('=');

    private static bool FixedTimeEquals(string left, string right)
        => CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(left),
            Encoding.UTF8.GetBytes(right));

    private static string? ComputeReceiptReplayKey(string? payloadBase64, string? signatureBase64)
    {
        if (string.IsNullOrWhiteSpace(payloadBase64) || string.IsNullOrWhiteSpace(signatureBase64))
        {
            return null;
        }

        var material = Encoding.UTF8.GetBytes(payloadBase64.Trim() + "." + signatureBase64.Trim());
        return Convert.ToHexString(SHA256.HashData(material));
    }

    private (byte[]? KeyPemBytes, HubLinkResponse? ErrorResponse) ResolveVerificationKey()
    {
        if (this._allowTestOverrides && this._overridePublicKeyPem is { Length: > 0 })
        {
            return (this._overridePublicKeyPem, null);
        }

        if (IntegrityVerifier.LoadEmbeddedHubLinkKeyPem() is { Length: > 0 } embedded)
        {
            if (IntegrityVerifier.IsHubLinkKeyColliding(embedded))
            {
                return (
                    null,
                    new HubLinkResponse(StatusCodes.Status503ServiceUnavailable, new
                    {
                        ok = false,
                        status = "unavailable",
                        isLinked = false,
                        error = "Embedded Hub link signing public key collides with another key purpose.",
                    }));
            }

            return (embedded, null);
        }

#if DEBUG
        if (this._overridePublicKeyPem is { Length: > 0 })
        {
            return (this._overridePublicKeyPem, null);
        }
#endif

        return (
            null,
            new HubLinkResponse(StatusCodes.Status503ServiceUnavailable, new
            {
                ok = false,
                status = "unavailable",
                isLinked = false,
                error = "Hub link signing public key is not embedded in this build.",
            }));
    }

    private void PruneConsumedReplayState()
    {
        var cutoff = this._timeProvider.GetUtcNow() - HostLinkVerifier.MaxReceiptLifetime;
        PruneTimestampMap(this._consumedNonces, cutoff);
        PruneTimestampMap(this._consumedReceipts, cutoff);
    }

    private static void PruneTimestampMap(ConcurrentDictionary<string, DateTimeOffset> map, DateTimeOffset cutoff)
    {
        foreach (var pair in map)
        {
            if (pair.Value < cutoff)
            {
                map.TryRemove(pair.Key, out _);
            }
        }

        while (map.Count > MaxConsumedReplayEntries)
        {
            var oldest = map.OrderBy(kv => kv.Value).FirstOrDefault().Key;
            if (string.IsNullOrEmpty(oldest))
            {
                break;
            }

            map.TryRemove(oldest, out _);
        }
    }

    private void PruneExpiredSessions()
    {
        var now = this._timeProvider.GetUtcNow();
        foreach (var pair in this._sessions)
        {
            if (now - pair.Value.CreatedUtc > SessionLifetime)
            {
                this._sessions.TryRemove(pair.Key, out _);
            }
        }
    }

    private void EnforceMaxPendingSessions()
    {
        while (this._sessions.Count > MaxPendingSessions)
        {
            var oldest = this._sessions.OrderBy(kv => kv.Value.CreatedUtc).FirstOrDefault().Key;
            if (string.IsNullOrEmpty(oldest))
            {
                break;
            }

            this._sessions.TryRemove(oldest, out _);
        }
    }

    private static readonly TimeSpan RefreshBeforeExpiryWindow = TimeSpan.FromDays(10);
    private static readonly TimeSpan AutoRefreshFailureCooldown = TimeSpan.FromHours(1);
    private static readonly TimeSpan AutoRefreshTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan DefaultBackgroundRefreshInterval = TimeSpan.FromHours(6);

    private readonly SemaphoreSlim _refreshGate = new(1, 1);
    private long _nextAutoRefreshAttemptTicks = DateTimeOffset.MinValue.UtcTicks;
    private int _backgroundStarted;

    private DateTimeOffset _nextAutoRefreshAttemptUtc => new(Interlocked.Read(ref this._nextAutoRefreshAttemptTicks), TimeSpan.Zero);

    private void SetAutoRefreshCooldown(DateTimeOffset untilUtc)
        => Interlocked.Exchange(ref this._nextAutoRefreshAttemptTicks, untilUtc.UtcTicks);

    private bool IsDueForProactiveRefresh(DateTimeOffset nowUtc)
    {
        var link = HostAccountLinkStore.TryReadCurrentLink(this._stateFile);
        return link?.ExpiresAtUtc is { } expiresAt && expiresAt - nowUtc <= RefreshBeforeExpiryWindow;
    }

    private static int ResolveAutoRefreshRetryAfterSeconds(HttpResponseMessage response, DateTimeOffset nowUtc)
    {
        if (response.Headers.RetryAfter?.Delta is { } delta)
        {
            return Math.Max(MinPollIntervalSeconds, (int)Math.Ceiling(delta.TotalSeconds));
        }

        if (response.Headers.RetryAfter?.Date is { } retryDate)
        {
            return Math.Max(MinPollIntervalSeconds, (int)Math.Ceiling((retryDate - nowUtc).TotalSeconds));
        }

        return (int)AutoRefreshFailureCooldown.TotalSeconds;
    }

    internal enum HubLinkCallbackState
    {
        Neutral = 0,
        Pending = 1,
        Linked = 2,
        Refused = 3,
    }

    internal sealed record HubLinkResponse(int StatusCode, object Body);

    private sealed class PendingSession(
        string sessionId,
        Uri hubOrigin,
        string pollId,
        string pollSecret,
        string codeVerifier,
        string state,
        string nonce,
        string startUrl,
        DateTimeOffset createdUtc,
        DateTimeOffset nextAllowedPollUtc)
    {
        public string SessionId { get; } = sessionId;

        public Uri HubOrigin { get; } = hubOrigin;

        public string PollId { get; } = pollId;

        public string PollSecret { get; } = pollSecret;

        public string CodeVerifier { get; } = codeVerifier;

        public string State { get; } = state;

        public string Nonce { get; } = nonce;

        public string StartUrl { get; } = startUrl;

        public DateTimeOffset CreatedUtc { get; } = createdUtc;

        public DateTimeOffset NextAllowedPollUtc { get; set; } = nextAllowedPollUtc;

        public bool Completed { get; set; }

        public SemaphoreSlim Gate { get; } = new(1, 1);
    }
}
