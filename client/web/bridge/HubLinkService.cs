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
    private readonly byte[]? _overridePublicKeyPem;
    private readonly ConcurrentDictionary<string, PendingSession> _sessions = new(StringComparer.Ordinal);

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
    /// <param name="overridePublicKeyPem">Optional public key PEM override for tests.</param>
    public HubLinkService(
        string saveDirectory,
        Func<HttpClient> httpClientFactory,
        ILogger logger,
        TimeProvider? timeProvider = null,
        Func<string>? machineIdProvider = null,
        Func<string>? legacyMachineIdProvider = null,
        Func<string>? folderCodeProvider = null,
        Func<string>? hubUrlProvider = null,
        byte[]? overridePublicKeyPem = null)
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
        this._overridePublicKeyPem = overridePublicKeyPem;
    }

    /// <summary>Gets the offline-verified host-link status without making any network requests.</summary>
    /// <returns>The verified <see cref="HostHubLinkStatus"/> containing no secrets.</returns>
    public HostHubLinkStatus GetStatus()
        => HostAccountLinkStore.ReadStatus(
            this._stateFile,
            this._machineIdProvider(),
            this._legacyMachineIdProvider(),
            this._folderCodeProvider(),
            this._timeProvider.GetUtcNow(),
            this._overridePublicKeyPem);

    /// <summary>Starts a PKCE S256 host-link sign-in session with the configured HNMO Hub origin.</summary>
    /// <param name="ct">Request cancellation token.</param>
    /// <returns>HTTP status code and JSON-safe payload containing <c>sessionId</c> and <c>startUrl</c>.</returns>
    public async Task<HubLinkResponse> StartAsync(CancellationToken ct)
    {
        this.PruneExpiredSessions();

        if (!TryParseSafeHubOrigin(this._hubUrlProvider(), out var hubOrigin, out var originError))
        {
            return new HubLinkResponse(StatusCodes.Status400BadRequest, new { ok = false, error = originError });
        }

        var codeVerifier = GenerateBase64UrlToken(32);
        var challenge = ComputeS256Challenge(codeVerifier);
        var state = GenerateBase64UrlToken(24);

        try
        {
            var client = this._httpClientFactory();
            using var req = new HttpRequestMessage(HttpMethod.Post, new Uri(hubOrigin!, "/api/auth/client/start"))
            {
                Content = JsonContent.Create(new
                {
                    challenge,
                    clientType = "host",
                    state,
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

            if (!TryResolveSameOriginStartUrl(hubOrigin!, rawStartUrl, out var safeStartUrl))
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
            if (session.Completed)
            {
                return LinkedResponse(this.GetStatus());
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
                return new HubLinkResponse(StatusCodes.Status410Gone, new { ok = false, status = "expired", isLinked = false, error = "Hub link session expired." });
            }

            if (!pollResp.IsSuccessStatusCode)
            {
                return new HubLinkResponse(StatusCodes.Status502BadGateway, new { ok = false, status = "error", isLinked = false, error = "Hub poll request failed." });
            }

            var pollJson = JsonNode.Parse(await pollResp.Content.ReadAsStringAsync(ct).ConfigureAwait(false)) as JsonObject;
            var pollStatus = pollJson?["status"]?.GetValue<string>()?.Trim();
            var authCode = pollJson?["authCode"]?.GetValue<string>()?.Trim();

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
                    codeVerifier = session.CodeVerifier,
                    code_verifier = session.CodeVerifier,
                    pollId = session.PollId,
                    machine,
                    legacyMachine = string.IsNullOrWhiteSpace(legacyMachine) ? null : legacyMachine,
                    folder = string.IsNullOrWhiteSpace(folder) ? null : folder,
                }),
            };

            using var exchangeResp = await client.SendAsync(exchangeReq, ct).ConfigureAwait(false);
            if (exchangeResp.StatusCode == HttpStatusCode.ServiceUnavailable)
            {
                return new HubLinkResponse(StatusCodes.Status503ServiceUnavailable, new { ok = false, status = "unavailable", isLinked = false, error = "Host link signing is currently unavailable on Hub." });
            }

            if (!exchangeResp.IsSuccessStatusCode)
            {
                return new HubLinkResponse(StatusCodes.Status502BadGateway, new { ok = false, status = "error", isLinked = false, error = "Hub auth code exchange failed." });
            }

            var exchangeJson = JsonNode.Parse(await exchangeResp.Content.ReadAsStringAsync(ct).ConfigureAwait(false)) as JsonObject;
            var accountToken = exchangeJson?["accountToken"]?.GetValue<string>()?.Trim();
            var hostLinkObj = exchangeJson?["hostLink"] as JsonObject;
            var payload = hostLinkObj?["payload"]?.GetValue<string>();
            var signature = hostLinkObj?["signature"]?.GetValue<string>();
            var keyId = hostLinkObj?["keyId"]?.GetValue<string>();

            var keyResolution = await this.ResolveVerificationKeyAsync(
                client,
                session.HubOrigin,
                keyId,
                cachedPinnedPem: null,
                forceRefetch: true,
                ct).ConfigureAwait(false);
            if (keyResolution.ErrorResponse is { } keyError)
            {
                return keyError;
            }

            var saved = HostAccountLinkStore.TrySaveVerifiedLink(
                this._stateFile,
                payload,
                signature,
                keyId,
                accountToken,
                machine,
                legacyMachine,
                folder,
                this._timeProvider.GetUtcNow(),
                keyResolution.KeyPemBytes,
                out var verification,
                keyResolution.PinnedPublicKeyPem);

            if (!saved)
            {
                this._logger.LogWarning("Rejected host-link receipt from Hub exchange: {Status}", verification.Status);
                return new HubLinkResponse(StatusCodes.Status400BadRequest, new
                {
                    ok = false,
                    status = "invalid",
                    isLinked = false,
                    error = verification.Reason,
                });
            }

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

    /// <summary>Refreshes the bound host link against Hub and clears local proof immediately if Hub returns <c>409 not-linked</c>.</summary>
    /// <param name="ct">Request cancellation token.</param>
    /// <returns>HTTP status code and updated offline-verified link status.</returns>
    public async Task<HubLinkResponse> RefreshAsync(CancellationToken ct)
    {
        var current = this.GetStatus();
        var accountToken = HostAccountLinkStore.TryReadAccountToken(this._stateFile);
        if (!current.IsLinked || string.IsNullOrEmpty(accountToken))
        {
            return StatusResponse(current);
        }

        if (!TryParseSafeHubOrigin(this._hubUrlProvider(), out var hubOrigin, out _))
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
                return StatusResponse(this.GetStatus());
            }

            if (resp.IsSuccessStatusCode)
            {
                var okJson = JsonNode.Parse(await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false)) as JsonObject;
                var hostLinkObj = okJson?["hostLink"] as JsonObject;
                if (hostLinkObj is not null)
                {
                    var payload = hostLinkObj["payload"]?.GetValue<string>();
                    var signature = hostLinkObj["signature"]?.GetValue<string>();
                    var keyId = hostLinkObj["keyId"]?.GetValue<string>();
                    var existingLink = HostAccountLinkStore.TryReadCurrentLink(this._stateFile);
                    var keyRotated = !string.IsNullOrWhiteSpace(keyId)
                        && !string.Equals(keyId.Trim(), existingLink?.KeyId, StringComparison.OrdinalIgnoreCase);

                    var keyResolution = await this.ResolveVerificationKeyAsync(
                        client,
                        hubOrigin!,
                        keyId,
                        existingLink?.PinnedPublicKeyPem,
                        forceRefetch: keyRotated,
                        ct).ConfigureAwait(false);

                    if (keyResolution.ErrorResponse is null)
                    {
                        var saved = HostAccountLinkStore.TrySaveVerifiedLink(
                            this._stateFile,
                            payload,
                            signature,
                            keyId,
                            accountToken,
                            machine,
                            legacyMachine,
                            folder,
                            this._timeProvider.GetUtcNow(),
                            keyResolution.KeyPemBytes,
                            out _,
                            keyResolution.PinnedPublicKeyPem);

                        // If embedded key is absent and cached pinned key failed (e.g., Hub rotated key without changing/matching keyId), refetch /api/hub-link/key once.
                        if (!saved && !keyRotated && this._overridePublicKeyPem is null && IntegrityVerifier.LoadEmbeddedHubLinkKeyPem() is null)
                        {
                            var refreshedKey = await this.ResolveVerificationKeyAsync(
                                client,
                                hubOrigin!,
                                keyId,
                                existingLink?.PinnedPublicKeyPem,
                                forceRefetch: true,
                                ct).ConfigureAwait(false);
                            if (refreshedKey.ErrorResponse is null)
                            {
                                HostAccountLinkStore.TrySaveVerifiedLink(
                                    this._stateFile,
                                    payload,
                                    signature,
                                    keyId,
                                    accountToken,
                                    machine,
                                    legacyMachine,
                                    folder,
                                    this._timeProvider.GetUtcNow(),
                                    refreshedKey.KeyPemBytes,
                                    out _,
                                    refreshedKey.PinnedPublicKeyPem);
                            }
                        }
                    }
                }
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException)
        {
            this._logger.LogDebug(ex, "Hub link refresh skipped while offline.");
        }

        return StatusResponse(this.GetStatus());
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

        // Always clear locally first so offline unlink cannot be blocked by Hub availability.
        HostAccountLinkStore.ClearLink(this._stateFile);

        if (!string.IsNullOrEmpty(accountToken) && TryParseSafeHubOrigin(this._hubUrlProvider(), out var hubOrigin, out _))
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(UnlinkTimeout);
            try
            {
                var client = this._httpClientFactory();
                using var req = new HttpRequestMessage(HttpMethod.Post, new Uri(hubOrigin!, "/api/account/unlink-server"))
                {
                    Content = JsonContent.Create(new { machine }),
                };
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accountToken);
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
            reason = status.Reason,
        });

    private static bool TryParseSafeHubOrigin(string? rawUrl, out Uri? origin, out string error)
    {
        origin = null;
        if (string.IsNullOrWhiteSpace(rawUrl)
            || !Uri.TryCreate(rawUrl.Trim(), UriKind.Absolute, out var parsed)
            || !string.IsNullOrEmpty(parsed.UserInfo))
        {
            error = "HNMO Hub URL is not configured or invalid.";
            return false;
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

    private static bool TryResolveSameOriginStartUrl(Uri hubOrigin, string rawStartUrl, out string? safeStartUrl)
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

    private async Task<(byte[]? KeyPemBytes, string? PinnedPublicKeyPem, HubLinkResponse? ErrorResponse)> ResolveVerificationKeyAsync(
        HttpClient client,
        Uri hubOrigin,
        string? receiptKeyId,
        string? cachedPinnedPem,
        bool forceRefetch,
        CancellationToken ct)
    {
        if (this._overridePublicKeyPem is { Length: > 0 })
        {
            return (this._overridePublicKeyPem, null, null);
        }

        if (IntegrityVerifier.LoadEmbeddedHubLinkKeyPem() is { Length: > 0 } embedded)
        {
            return (embedded, null, null);
        }

        if (!forceRefetch && HostLinkVerifier.TryValidatePinnedPublicKey(cachedPinnedPem, receiptKeyId, out var cachedBytes))
        {
            return (cachedBytes, cachedPinnedPem!.Trim(), null);
        }

        if (hubOrigin.Scheme != Uri.UriSchemeHttps)
        {
            return (
                null,
                null,
                new HubLinkResponse(StatusCodes.Status400BadRequest, new
                {
                    ok = false,
                    status = "invalid",
                    isLinked = false,
                    error = "Hub link public key endpoint requires HTTPS when no embedded key is present.",
                }));
        }

        using var keyReq = new HttpRequestMessage(HttpMethod.Get, new Uri(hubOrigin, "/api/hub-link/key"));
        keyReq.Headers.CacheControl = new CacheControlHeaderValue { NoStore = true };
        using var keyResp = await client.SendAsync(keyReq, ct).ConfigureAwait(false);
        if (keyResp.StatusCode == HttpStatusCode.NotFound)
        {
            return (
                null,
                null,
                new HubLinkResponse(StatusCodes.Status503ServiceUnavailable, new
                {
                    ok = false,
                    status = "unavailable",
                    isLinked = false,
                    error = "Hub link signing key is not configured on Hub.",
                }));
        }

        if (!keyResp.IsSuccessStatusCode)
        {
            return (
                null,
                null,
                new HubLinkResponse(StatusCodes.Status502BadGateway, new
                {
                    ok = false,
                    status = "error",
                    isLinked = false,
                    error = "Unable to retrieve Hub link signing public key.",
                }));
        }

        var keyJson = JsonNode.Parse(await keyResp.Content.ReadAsStringAsync(ct).ConfigureAwait(false)) as JsonObject;
        var publicPem = keyJson?["publicPem"]?.GetValue<string>();
        var fetchedKeyId = keyJson?["keyId"]?.GetValue<string>();
        var purpose = keyJson?["purpose"]?.GetValue<string>();
        var algorithm = keyJson?["algorithm"]?.GetValue<string>();

        if (!HostLinkVerifier.TryValidateFetchedPublicKey(
                publicPem,
                fetchedKeyId,
                purpose ?? string.Empty,
                algorithm,
                out var validatedBytes,
                out var computedKeyId,
                out var reason))
        {
            this._logger.LogWarning("Rejected Hub link public key from /api/hub-link/key: {Reason}", reason);
            return (
                null,
                null,
                new HubLinkResponse(StatusCodes.Status400BadRequest, new
                {
                    ok = false,
                    status = "invalid",
                    isLinked = false,
                    error = reason,
                }));
        }

        if (!string.IsNullOrWhiteSpace(receiptKeyId)
            && !string.Equals(receiptKeyId.Trim(), computedKeyId, StringComparison.OrdinalIgnoreCase))
        {
            return (
                null,
                null,
                new HubLinkResponse(StatusCodes.Status400BadRequest, new
                {
                    ok = false,
                    status = "invalid",
                    isLinked = false,
                    error = "Receipt keyId does not match /api/hub-link/key.",
                }));
        }

        return (validatedBytes, publicPem!.Trim(), null);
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

    internal sealed record HubLinkResponse(int StatusCode, object Body);

    private sealed class PendingSession(
        string sessionId,
        Uri hubOrigin,
        string pollId,
        string pollSecret,
        string codeVerifier,
        string state,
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

        public string StartUrl { get; } = startUrl;

        public DateTimeOffset CreatedUtc { get; } = createdUtc;

        public DateTimeOffset NextAllowedPollUtc { get; set; } = nextAllowedPollUtc;

        public bool Completed { get; set; }

        public SemaphoreSlim Gate { get; } = new(1, 1);
    }
}
