// <copyright file="AdminGoogleAuthStateStore.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Auth;

using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using Microsoft.AspNetCore.DataProtection;

/// <summary>
/// Distinguishes between login, explicit existing-account linking, and first-run host account creation OAuth transactions.
/// </summary>
public enum AdminGoogleFlowKind
{
    /// <summary>Sign in to an existing linked or pre-invited admin account.</summary>
    SignIn,

    /// <summary>Link a Google account to the currently authenticated admin user after re-authentication.</summary>
    Link,

    /// <summary>Create the first passwordless host Administrator account via HNMO Hub Google relay.</summary>
    FirstHostSetup,
}

/// <summary>
/// Server-side ephemeral state store for AdminPanel Google Sign-In transactions, pending remote 2FA handoffs,
/// single-use account link challenges, <c>jti</c> replay prevention, and JWKS key caching.
/// </summary>
public sealed class AdminGoogleAuthStateStore
{
    /// <summary>Lifetime of an OAuth start-to-callback transaction.</summary>
    public static readonly TimeSpan OAuthTransactionLifetime = TimeSpan.FromMinutes(5);

    /// <summary>Lifetime of a remote external 2FA step-up token.</summary>
    public static readonly TimeSpan PendingTwoFactorLifetime = TimeSpan.FromMinutes(2);

    /// <summary>Lifetime of a login-page pending Google link proof.</summary>
    public static readonly TimeSpan PendingGoogleLinkLifetime = TimeSpan.FromMinutes(10);

    /// <summary>Lifetime of a post-reauth account-linking challenge.</summary>
    public static readonly TimeSpan LinkChallengeLifetime = TimeSpan.FromSeconds(60);

    /// <summary>Minimum retention window for seen assertion/JWT <c>jti</c> identifiers.</summary>
    public static readonly TimeSpan MinimumJtiRetention = TimeSpan.FromMinutes(5);

    /// <summary>Lifetime of an opaque SSR-to-SignalR login circuit handoff token.</summary>
    public static readonly TimeSpan LoginCircuitHandoffLifetime = TimeSpan.FromMinutes(5);

    /// <summary>Maximum number of live SSR-to-SignalR login circuit handoff entries retained in memory.</summary>
    public const int MaxLoginCircuitHandoffs = 2048;

    /// <summary>Minimum interval between forced JWKS refreshes on unknown <c>kid</c>.</summary>
    public static readonly TimeSpan UnknownKidRefreshCooldown = TimeSpan.FromSeconds(30);

    /// <summary>Regular JWKS refresh interval.</summary>
    public static readonly TimeSpan JwksCacheDuration = TimeSpan.FromHours(1);

    private readonly ITimeLimitedDataProtector _oauthCookieProtector;
    private readonly ITimeLimitedDataProtector _extTwoFactorProtector;
    private readonly ITimeLimitedDataProtector _pendingGoogleLinkProtector;
    private readonly ITimeLimitedDataProtector _trustedBrowserProtector;
    private readonly ConcurrentDictionary<string, OAuthTransaction> _transactions = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, PendingExternalTwoFactor> _pendingTwoFactor = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, PendingGoogleLink> _pendingGoogleLinks = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, StoredLoginCircuitHandoff> _loginCircuitHandoffs = new(StringComparer.Ordinal);
    private readonly object _handoffSync = new();
    private long _handoffSequence;
    private readonly ConcurrentDictionary<string, ExternalLinkChallenge> _linkChallenges = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, DateTimeOffset> _seenJtis = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, JwksCacheBucket> _jwksCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, HubKeyCacheBucket> _hubKeysCache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Initializes a new instance of the <see cref="AdminGoogleAuthStateStore"/> class.
    /// </summary>
    /// <param name="dataProtectionProvider">Data protection provider used to encrypt correlation cookies.</param>
    public AdminGoogleAuthStateStore(IDataProtectionProvider dataProtectionProvider)
    {
        ArgumentNullException.ThrowIfNull(dataProtectionProvider);
        this._oauthCookieProtector = dataProtectionProvider
            .CreateProtector("HNMO.AdminPanel.GoogleOAuthCorrelation")
            .ToTimeLimitedDataProtector();
        this._extTwoFactorProtector = dataProtectionProvider
            .CreateProtector("HNMO.AdminPanel.PendingExternalTwoFactor")
            .ToTimeLimitedDataProtector();
        this._pendingGoogleLinkProtector = dataProtectionProvider
            .CreateProtector("HNMO.AdminPanel.PendingGoogleLink")
            .ToTimeLimitedDataProtector();
        this._trustedBrowserProtector = dataProtectionProvider
            .CreateProtector(TrustedBrowserService.ProtectorPurpose)
            .ToTimeLimitedDataProtector();
    }

    /// <summary>Generates a cryptographically random base64url token.</summary>
    /// <param name="byteLength">Number of random bytes.</param>
    /// <returns>Base64url encoded string without padding.</returns>
    public static string GenerateRandomBase64Url(int byteLength = 32)
        => Base64UrlEncode(RandomNumberGenerator.GetBytes(byteLength));

    /// <summary>Computes the PKCE S256 challenge (<c>base64url(SHA256(verifier))</c>).</summary>
    /// <param name="codeVerifier">The ASCII PKCE code verifier.</param>
    /// <returns>The base64url-encoded SHA-256 hash.</returns>
    public static string ComputeBase64UrlSha256(string codeVerifier)
        => Base64UrlEncode(SHA256.HashData(System.Text.Encoding.ASCII.GetBytes(codeVerifier)));

    /// <summary>Gets the number of currently stored SSR-to-SignalR login circuit handoff entries.</summary>
    public int LoginCircuitHandoffCount => this._loginCircuitHandoffs.Count;

    /// <summary>
    /// Stores sensitive SSR request context (valid pending external 2FA or trusted-browser cookies) strictly server-side
    /// and returns an opaque single-use random handoff token safe for <c>PersistentComponentState</c>,
    /// or <see langword="null"/> when neither cookie is present in valid format.
    /// </summary>
    /// <param name="externalTwoFactorCookie">Pending external 2FA cookie value, if present.</param>
    /// <param name="isFromAfar">Whether the SSR request originated remotely rather than on the host computer.</param>
    /// <param name="trustedBrowserCookie">Trusted browser cookie value, if present.</param>
    /// <param name="canUseGoogleOnThisRequest">Whether Google Sign-In is available for the SSR request transport.</param>
    /// <returns>Opaque 256-bit base64url lookup token, or <see langword="null"/> when no valid sensitive cookies exist.</returns>
    public string? TryCreateLoginCircuitHandoff(
        string? externalTwoFactorCookie,
        bool isFromAfar,
        string? trustedBrowserCookie,
        bool canUseGoogleOnThisRequest,
        string? pendingGoogleLinkCookie = null)
    {
        var validExternalTwoFactor = this.TryPeekPendingExternalTwoFactor(externalTwoFactorCookie, out _)
            ? externalTwoFactorCookie
            : null;
        var validTrustedBrowser = this.IsValidTrustedBrowserCookie(trustedBrowserCookie)
            ? trustedBrowserCookie
            : null;
        var validPendingGoogleLink = this.TryPeekPendingGoogleLink(pendingGoogleLinkCookie, out _)
            ? pendingGoogleLinkCookie
            : null;
        if (validExternalTwoFactor is null && validTrustedBrowser is null && validPendingGoogleLink is null)
        {
            return null;
        }

        var now = DateTimeOffset.UtcNow;
        var handoffId = GenerateRandomBase64Url(32);
        var entryState = new LoginCircuitState(
            validExternalTwoFactor,
            isFromAfar,
            validTrustedBrowser,
            canUseGoogleOnThisRequest,
            now + LoginCircuitHandoffLifetime,
            validPendingGoogleLink);

        lock (this._handoffSync)
        {
            this.PruneExpiredLoginHandoffs(now);
            while (this._loginCircuitHandoffs.Count >= MaxLoginCircuitHandoffs)
            {
                string? oldestKey = null;
                var oldestSequence = long.MaxValue;
                foreach (var pair in this._loginCircuitHandoffs)
                {
                    if (pair.Value.Sequence < oldestSequence)
                    {
                        oldestSequence = pair.Value.Sequence;
                        oldestKey = pair.Key;
                    }
                }

                if (oldestKey is null || !this._loginCircuitHandoffs.TryRemove(oldestKey, out _))
                {
                    break;
                }
            }

            this._loginCircuitHandoffs[handoffId] = new StoredLoginCircuitHandoff(entryState, ++this._handoffSequence);
        }

        return handoffId;
    }

    /// <summary>
    /// Atomically consumes a server-side SSR-to-SignalR login handoff entry by its opaque <paramref name="handoffId"/>.
    /// </summary>
    /// <param name="handoffId">Opaque handoff token read from <c>PersistentComponentState</c>.</param>
    /// <param name="state">Restored server-side state if present and unexpired.</param>
    /// <returns><see langword="true"/> when valid; otherwise <see langword="false"/>.</returns>
    public bool TryTakeLoginCircuitHandoff(string? handoffId, out LoginCircuitState? state)
    {
        state = null;
        if (string.IsNullOrEmpty(handoffId) || !this._loginCircuitHandoffs.TryRemove(handoffId, out var found))
        {
            return false;
        }

        if (found.State.ExpiresAtUtc < DateTimeOffset.UtcNow)
        {
            return false;
        }

        state = found.State;
        return true;
    }

    /// <summary>
    /// Creates and stores a single-use OAuth transaction and returns its encrypted correlation cookie payload.
    /// </summary>
    /// <param name="mode">Resolved OAuth flow mode (<see cref="AdminGoogleSignInMode.HubRelay"/> or <see cref="AdminGoogleSignInMode.Direct"/>).</param>
    /// <param name="callbackUrl">Exact expected callback URL (<c>aud</c> / <c>redirect_uri</c>).</param>
    /// <param name="returnUrl">Sanitized relative return URL.</param>
    /// <param name="flowKind">Sign-in, link, or first-host setup flow.</param>
    /// <param name="linkUserId">Target admin user ID when <paramref name="flowKind"/> is <see cref="AdminGoogleFlowKind.Link"/>.</param>
    /// <param name="pendingFirstHostSetup">Optional validated non-secret setup metadata held server-side for <see cref="AdminGoogleFlowKind.FirstHostSetup"/>.</param>
    /// <returns>The transaction record and its DataProtection-encrypted correlation cookie value.</returns>
    public (OAuthTransaction Transaction, string ProtectedCookieValue) CreateOAuthTransaction(
        AdminGoogleSignInMode mode,
        string callbackUrl,
        string returnUrl,
        AdminGoogleFlowKind flowKind,
        Guid? linkUserId = null,
        PendingFirstHostSetup? pendingFirstHostSetup = null)
    {
        this.PruneExpired();

        var state = GenerateRandomBase64Url(32);
        var codeVerifier = GenerateRandomBase64Url(32);
        var nonce = GenerateRandomBase64Url(32);
        var nonceHash = ComputeBase64UrlSha256(nonce);
        var browserNonce = GenerateRandomBase64Url(32);
        var expiresAt = DateTimeOffset.UtcNow + OAuthTransactionLifetime;

        var tx = new OAuthTransaction(
            state,
            mode,
            codeVerifier,
            nonce,
            nonceHash,
            callbackUrl,
            returnUrl,
            flowKind,
            linkUserId,
            browserNonce,
            expiresAt,
            pendingFirstHostSetup);

        this._transactions[state] = tx;

        var cookieJson = JsonSerializer.Serialize(new OAuthCookiePayload(state, browserNonce, callbackUrl));
        var protectedCookie = this._oauthCookieProtector.Protect(cookieJson, OAuthTransactionLifetime);
        return (tx, protectedCookie);
    }

    /// <summary>
    /// Decrypts the <c>hnmo_admin_oauth</c> cookie value without consuming any server-side state.
    /// </summary>
    /// <param name="protectedCookie">Raw cookie value from the request.</param>
    /// <param name="payload">Decoded cookie payload if authentic and unexpired.</param>
    /// <returns><see langword="true"/> when decryption succeeds; otherwise <see langword="false"/>.</returns>
    public bool TryUnprotectOAuthCookie(string? protectedCookie, out OAuthCookiePayload? payload)
    {
        payload = null;
        if (string.IsNullOrWhiteSpace(protectedCookie))
        {
            return false;
        }

        try
        {
            var json = this._oauthCookieProtector.Unprotect(protectedCookie);
            payload = JsonSerializer.Deserialize<OAuthCookiePayload>(json);
            return payload is not null
                && !string.IsNullOrEmpty(payload.State)
                && !string.IsNullOrEmpty(payload.BrowserNonce)
                && !string.IsNullOrEmpty(payload.CallbackUrl);
        }
        catch (Exception ex) when (ex is CryptographicException or JsonException)
        {
            return false;
        }
    }

    /// <summary>
    /// Atomically removes and returns an OAuth transaction by <paramref name="state"/>, rejecting expired entries.
    /// </summary>
    /// <param name="state">The OAuth state key.</param>
    /// <param name="transaction">The removed transaction if present and unexpired.</param>
    /// <returns><see langword="true"/> when valid; otherwise <see langword="false"/>.</returns>
    public bool TryConsumeOAuthTransaction(string? state, out OAuthTransaction? transaction)
        => this.TryConsumeOAuthTransactionWithReason(state, out transaction, out _);

    /// <summary>
    /// Atomically removes and returns an OAuth transaction by <paramref name="state"/>, reporting a non-secret failure detail when absent or expired.
    /// </summary>
    /// <param name="state">The OAuth state key.</param>
    /// <param name="transaction">The removed transaction if present and unexpired.</param>
    /// <param name="failureDetail">Non-secret snake_case diagnostic reason when returning <see langword="false"/>.</param>
    /// <returns><see langword="true"/> when valid; otherwise <see langword="false"/>.</returns>
    internal bool TryConsumeOAuthTransactionWithReason(string? state, out OAuthTransaction? transaction, out string failureDetail)
    {
        transaction = null;
        if (string.IsNullOrEmpty(state) || !this._transactions.TryRemove(state, out var found))
        {
            failureDetail = "tx_missing_or_replayed";
            return false;
        }

        if (found.ExpiresAtUtc < DateTimeOffset.UtcNow)
        {
            failureDetail = "tx_expired";
            return false;
        }

        transaction = found;
        failureDetail = string.Empty;
        return true;
    }

    /// <summary>
    /// Creates a short-lived pending external 2FA token and its encrypted <c>hnmo_admin_ext_2fa</c> cookie value.
    /// </summary>
    /// <param name="userId">Authenticated admin user ID requiring TOTP verification.</param>
    /// <param name="provider">External login provider name.</param>
    /// <param name="providerSubject">External login subject.</param>
    /// <param name="returnUrl">Sanitized relative return URL.</param>
    /// <param name="isPersistent">Whether the final login cookie should persist.</param>
    /// <param name="pendingHostLink">Optional server-side Hub host-link receipt held until 2FA succeeds.</param>
    /// <returns>The protected cookie value to send to the browser.</returns>
    public string CreatePendingExternalTwoFactor(
        Guid userId,
        string provider,
        string providerSubject,
        string returnUrl,
        bool isPersistent = false,
        PendingHostLinkReceipt? pendingHostLink = null)
    {
        this.PruneExpired();

        var token = GenerateRandomBase64Url(32);
        var entry = new PendingExternalTwoFactor(
            token,
            userId,
            provider,
            providerSubject,
            returnUrl,
            isPersistent,
            DateTimeOffset.UtcNow + PendingTwoFactorLifetime,
            pendingHostLink);

        this._pendingTwoFactor[token] = entry;
        return this._extTwoFactorProtector.Protect(token, PendingTwoFactorLifetime);
    }

    /// <summary>
    /// Peeks a pending external 2FA session from a protected <c>hnmo_admin_ext_2fa</c> cookie value.
    /// </summary>
    /// <param name="protectedCookieValue">The encrypted cookie value.</param>
    /// <param name="pending">The active pending session, if valid.</param>
    /// <returns><see langword="true"/> when active; otherwise <see langword="false"/>.</returns>
    public bool TryPeekPendingExternalTwoFactor(string? protectedCookieValue, out PendingExternalTwoFactor? pending)
    {
        pending = null;
        if (!this.TryUnprotectPendingToken(protectedCookieValue, out var token))
        {
            return false;
        }

        if (!this._pendingTwoFactor.TryGetValue(token, out var found))
        {
            return false;
        }

        if (found.ExpiresAtUtc < DateTimeOffset.UtcNow || found.RemainingAttempts <= 0)
        {
            this._pendingTwoFactor.TryRemove(token, out _);
            return false;
        }

        pending = found;
        return true;
    }

    /// <summary>
    /// Consumes a pending external 2FA session on completion or cancellation.
    /// </summary>
    /// <param name="protectedCookieValue">The encrypted cookie value.</param>
    /// <param name="pending">The removed pending session, if valid.</param>
    /// <returns><see langword="true"/> when active and consumed; otherwise <see langword="false"/>.</returns>
    public bool TryConsumePendingExternalTwoFactor(string? protectedCookieValue, out PendingExternalTwoFactor? pending)
    {
        pending = null;
        if (!this.TryUnprotectPendingToken(protectedCookieValue, out var token))
        {
            return false;
        }

        if (!this._pendingTwoFactor.TryRemove(token, out var found))
        {
            return false;
        }

        if (found.ExpiresAtUtc < DateTimeOffset.UtcNow || found.RemainingAttempts <= 0)
        {
            return false;
        }

        pending = found;
        return true;
    }

    /// <summary>
    /// Records one failed 2FA attempt on a pending external 2FA session and invalidates it once attempts are exhausted.
    /// </summary>
    /// <param name="protectedCookieValue">The encrypted cookie value.</param>
    public void RecordPendingExternalTwoFactorFailure(string? protectedCookieValue)
    {
        if (!this.TryUnprotectPendingToken(protectedCookieValue, out var token))
        {
            return;
        }

        if (this._pendingTwoFactor.TryGetValue(token, out var found) && found.DecrementAttemptAndShouldInvalidate())
        {
            this._pendingTwoFactor.TryRemove(token, out _);
        }
    }

    /// <summary>
    /// Issues a single-use 60-second challenge authorizing <paramref name="userId"/> to initiate Google linking.
    /// </summary>
    /// <param name="userId">The re-authenticated admin user ID.</param>
    /// <returns>Opaque challenge token for <c>/auth/google/start?flow=link&amp;challenge=...</c>.</returns>
    public string CreateLinkChallenge(Guid userId)
    {
        this.PruneExpired();
        var token = GenerateRandomBase64Url(32);
        this._linkChallenges[token] = new ExternalLinkChallenge(userId, DateTimeOffset.UtcNow + LinkChallengeLifetime);
        return token;
    }

    /// <summary>
    /// Atomically consumes a link challenge verifying it belongs to <paramref name="userId"/>.
    /// </summary>
    /// <param name="token">The challenge query parameter.</param>
    /// <param name="userId">The currently signed-in admin user ID.</param>
    /// <returns><see langword="true"/> when valid and consumed; otherwise <see langword="false"/>.</returns>
    public bool TryConsumeLinkChallenge(string? token, Guid userId)
    {
        if (string.IsNullOrEmpty(token) || !this._linkChallenges.TryRemove(token, out var found))
        {
            return false;
        }

        return found.ExpiresAtUtc >= DateTimeOffset.UtcNow && found.UserId == userId;
    }

    /// <summary>
    /// Records an assertion/JWT <c>jti</c> in the replay cache.
    /// </summary>
    /// <param name="jti">The unique token identifier.</param>
    /// <param name="tokenExpiryUtc">Token expiration timestamp.</param>
    /// <returns><see langword="true"/> if this is the first observation of <paramref name="jti"/>; <see langword="false"/> on replay.</returns>
    public bool TryRecordJti(string? jti, DateTimeOffset tokenExpiryUtc)
    {
        if (string.IsNullOrWhiteSpace(jti))
        {
            return false;
        }

        var now = DateTimeOffset.UtcNow;
        this.PruneExpiredJtis(now);
        var minRetain = now + MinimumJtiRetention;
        var retainUntil = tokenExpiryUtc > minRetain ? tokenExpiryUtc : minRetain;
        return this._seenJtis.TryAdd(jti, retainUntil);
    }

    /// <summary>
    /// Gets cached JWKS public keys for <paramref name="jwksEndpoint"/> or <see langword="null"/> if stale/missing.
    /// </summary>
    /// <param name="jwksEndpoint">The JWKS URL.</param>
    /// <param name="requiredKid">Optional key ID demanded by the JWT header.</param>
    /// <param name="shouldForceRefresh">Outputs whether a cooled-down refresh for an unknown <paramref name="requiredKid"/> is allowed.</param>
    /// <returns>The cached keys if fresh and matching, or <see langword="null"/>.</returns>
    public IReadOnlyDictionary<string, AsymmetricAlgorithm>? TryGetCachedJwks(
        string jwksEndpoint,
        string requiredKid,
        out bool shouldForceRefresh)
    {
        shouldForceRefresh = false;
        if (!this._jwksCache.TryGetValue(jwksEndpoint, out var bucket))
        {
            shouldForceRefresh = true;
            return null;
        }

        var now = DateTimeOffset.UtcNow;
        if (bucket.ExpiresAtUtc <= now)
        {
            shouldForceRefresh = true;
            return null;
        }

        if (bucket.Keys.ContainsKey(requiredKid))
        {
            return bucket.Keys;
        }

        if (now - bucket.LastUnknownKidRefreshUtc >= UnknownKidRefreshCooldown)
        {
            shouldForceRefresh = true;
        }

        return null;
    }

    /// <summary>
    /// Replaces the cached JWKS keys for <paramref name="jwksEndpoint"/>.
    /// </summary>
    /// <param name="jwksEndpoint">The JWKS URL.</param>
    /// <param name="keys">Parsed asymmetric verification keys indexed by <c>kid</c>.</param>
    /// <param name="triggeredByUnknownKid">Whether the fetch was triggered due to a missing <c>kid</c>.</param>
    public void StoreJwks(string jwksEndpoint, IReadOnlyDictionary<string, AsymmetricAlgorithm> keys, bool triggeredByUnknownKid)
    {
        var now = DateTimeOffset.UtcNow;
        var prevUnknownRefresh = this._jwksCache.TryGetValue(jwksEndpoint, out var existing)
            ? existing.LastUnknownKidRefreshUtc
            : DateTimeOffset.MinValue;
        this._jwksCache[jwksEndpoint] = new JwksCacheBucket(
            keys,
            now + JwksCacheDuration,
            triggeredByUnknownKid ? now : prevUnknownRefresh);
    }

    /// <summary>Gets a cached Hub Ed25519 key for <paramref name="cacheEndpoint"/> if present and fresh.</summary>
    /// <param name="cacheEndpoint">Normalized Hub public key endpoint URL.</param>
    /// <param name="requiredKeyId">Requested key identifier, or empty for the latest key.</param>
    /// <param name="shouldForceRefresh">Outputs whether a cooled-down refresh for an unknown key ID is allowed.</param>
    /// <returns>The matching <see cref="CachedHubKey"/>, or <see langword="null"/>.</returns>
    public CachedHubKey? TryGetCachedHubKey(string cacheEndpoint, string? requiredKeyId, out bool shouldForceRefresh)
    {
        shouldForceRefresh = false;
        if (!this._hubKeysCache.TryGetValue(cacheEndpoint, out var bucket))
        {
            shouldForceRefresh = true;
            return null;
        }

        var now = DateTimeOffset.UtcNow;
        if (bucket.ExpiresAtUtc <= now)
        {
            shouldForceRefresh = true;
            return null;
        }

        if (string.IsNullOrWhiteSpace(requiredKeyId))
        {
            return bucket.Latest;
        }

        if (bucket.Keys.TryGetValue(requiredKeyId.Trim(), out var match))
        {
            return match;
        }

        if (now - bucket.LastUnknownKidRefreshUtc >= UnknownKidRefreshCooldown)
        {
            shouldForceRefresh = true;
        }

        return null;
    }

    /// <summary>Stores a validated Hub Ed25519 public key into the endpoint cache bucket.</summary>
    /// <param name="cacheEndpoint">Normalized Hub public key endpoint URL.</param>
    /// <param name="entry">Validated public key metadata.</param>
    /// <param name="triggeredByUnknownKeyId">Whether fetched due to an unknown key identifier.</param>
    public void StoreHubKey(string cacheEndpoint, CachedHubKey entry, bool triggeredByUnknownKeyId)
    {
        var now = DateTimeOffset.UtcNow;
        var existingBucket = this._hubKeysCache.TryGetValue(cacheEndpoint, out var existing) ? existing : null;
        var merged = existingBucket is not null && existingBucket.ExpiresAtUtc > now
            ? new Dictionary<string, CachedHubKey>(existingBucket.Keys, StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, CachedHubKey>(StringComparer.OrdinalIgnoreCase);
        merged[entry.KeyId] = entry;
        var prevUnknownRefresh = existingBucket?.LastUnknownKidRefreshUtc ?? DateTimeOffset.MinValue;
        this._hubKeysCache[cacheEndpoint] = new HubKeyCacheBucket(
            merged,
            entry,
            now + JwksCacheDuration,
            triggeredByUnknownKeyId ? now : prevUnknownRefresh);
    }

    /// <summary>Checks whether a key identifier or PEM matches any cached key stored under a different endpoint.</summary>
    /// <param name="otherCacheEndpoint">Normalized URL of the contrasting Hub key endpoint.</param>
    /// <param name="keyId">Candidate 16-char key identifier.</param>
    /// <param name="pemBytes">Candidate PEM bytes.</param>
    /// <returns><see langword="true"/> if the same key appears under the other purpose endpoint.</returns>
    public bool IsCachedUnderOtherEndpoint(string otherCacheEndpoint, string keyId, byte[] pemBytes)
    {
        if (!this._hubKeysCache.TryGetValue(otherCacheEndpoint, out var bucket))
        {
            return false;
        }

        foreach (var existing in bucket.Keys.Values)
        {
            if (string.Equals(existing.KeyId, keyId, StringComparison.OrdinalIgnoreCase)
                || existing.PublicKeyPem.AsSpan().SequenceEqual(pemBytes))
            {
                return true;
            }
        }

        return false;
    }

    private static string Base64UrlEncode(byte[] bytes)
        => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private bool IsValidTrustedBrowserCookie(string? protectedCookieValue)
    {
        if (string.IsNullOrWhiteSpace(protectedCookieValue)
            || protectedCookieValue.Length > TrustedBrowserService.MaxCookieValueLength)
        {
            return false;
        }

        try
        {
            var payload = this._trustedBrowserProtector.Unprotect(protectedCookieValue);
            return TrustedBrowserService.TryParsePayload(payload, out _, out _);
        }
        catch (CryptographicException)
        {
            return false;
        }
    }

    private bool TryUnprotectPendingToken(string? protectedCookieValue, out string token)
    {
        token = string.Empty;
        if (string.IsNullOrWhiteSpace(protectedCookieValue))
        {
            return false;
        }

        try
        {
            token = this._extTwoFactorProtector.Unprotect(protectedCookieValue);
            return !string.IsNullOrEmpty(token);
        }
        catch (CryptographicException)
        {
            return false;
        }
    }

    private void PruneExpired()
    {
        var now = DateTimeOffset.UtcNow;
        foreach (var pair in this._transactions)
        {
            if (pair.Value.ExpiresAtUtc < now)
            {
                this._transactions.TryRemove(pair.Key, out _);
            }
        }

        foreach (var pair in this._pendingTwoFactor)
        {
            if (pair.Value.ExpiresAtUtc < now)
            {
                this._pendingTwoFactor.TryRemove(pair.Key, out _);
            }
        }

        foreach (var pair in this._linkChallenges)
        {
            if (pair.Value.ExpiresAtUtc < now)
            {
                this._linkChallenges.TryRemove(pair.Key, out _);
            }
        }

        this.PruneExpiredLoginHandoffs(now);

        this.PruneExpiredJtis(now);
    }

    private void PruneExpiredLoginHandoffs(DateTimeOffset now)
    {
        foreach (var pair in this._loginCircuitHandoffs)
        {
            if (pair.Value.State.ExpiresAtUtc < now)
            {
                this._loginCircuitHandoffs.TryRemove(pair.Key, out _);
            }
        }
    }

    private void PruneExpiredJtis(DateTimeOffset now)
    {
        foreach (var pair in this._seenJtis)
        {
            if (pair.Value < now)
            {
                this._seenJtis.TryRemove(pair.Key, out _);
            }
        }
    }

    /// <summary>Encrypted cookie correlation payload stored in <c>hnmo_admin_oauth</c>.</summary>
    /// <param name="State">The transaction state ID.</param>
    /// <param name="BrowserNonce">Random nonce binding the callback to the initiating browser.</param>
    /// <param name="CallbackUrl">The callback URL sent when starting the transaction.</param>
    public sealed record OAuthCookiePayload(string State, string BrowserNonce, string CallbackUrl);

    /// <summary>Server-side SSR-to-SignalR login request context keyed by an opaque handoff token.</summary>
    /// <param name="ExternalTwoFactorCookie">Pending external 2FA cookie value, if any.</param>
    /// <param name="IsFromAfar">Whether the SSR request arrived remotely rather than on the host computer.</param>
    /// <param name="TrustedBrowserCookie">Trusted browser cookie value, if any.</param>
    /// <param name="CanUseGoogleOnThisRequest">Whether Google Sign-In is available over this request's transport.</param>
    /// <param name="ExpiresAtUtc">Short-lived expiration timestamp.</param>
    public sealed record LoginCircuitState(
        string? ExternalTwoFactorCookie,
        bool IsFromAfar,
        string? TrustedBrowserCookie,
        bool CanUseGoogleOnThisRequest,
        DateTimeOffset ExpiresAtUtc,
        string? PendingGoogleLinkCookie = null);

    /// <summary>Server-side OAuth transaction metadata.</summary>
    /// <param name="State">Single-use state key.</param>
    /// <param name="Mode">Flow mode (<see cref="AdminGoogleSignInMode.HubRelay"/> or <see cref="AdminGoogleSignInMode.Direct"/>).</param>
    /// <param name="CodeVerifier">PKCE S256 verifier.</param>
    /// <param name="Nonce">Raw OIDC nonce (Model B).</param>
    /// <param name="NonceHash">SHA-256 base64url hash of <paramref name="Nonce"/> (Model A).</param>
    /// <param name="CallbackUrl">Expected callback URL (<c>aud</c> / <c>redirect_uri</c>).</param>
    /// <param name="ReturnUrl">Validated relative return URL.</param>
    /// <param name="FlowKind">Sign-in, link, or first-host setup.</param>
    /// <param name="LinkUserId">Target admin user ID for <see cref="AdminGoogleFlowKind.Link"/>.</param>
    /// <param name="BrowserNonce">Random nonce bound inside <c>hnmo_admin_oauth</c>.</param>
    /// <param name="ExpiresAtUtc">Transaction expiration timestamp.</param>
    /// <param name="FirstHostSetup">Optional validated setup fields held server-side for <see cref="AdminGoogleFlowKind.FirstHostSetup"/>.</param>
    public sealed record OAuthTransaction(
        string State,
        AdminGoogleSignInMode Mode,
        string CodeVerifier,
        string Nonce,
        string NonceHash,
        string CallbackUrl,
        string ReturnUrl,
        AdminGoogleFlowKind FlowKind,
        Guid? LinkUserId,
        string BrowserNonce,
        DateTimeOffset ExpiresAtUtc,
        PendingFirstHostSetup? FirstHostSetup = null);

    /// <summary>Validated non-secret setup metadata held server-side during a first-run Google sign-up redirect.</summary>
    /// <param name="AgreementAcceptedAtUtc">When the current host agreement was accepted.</param>
    /// <param name="HostName">Optional host name saved for developer hub reports.</param>
    /// <param name="HostContact">Optional host contact saved for developer hub reports.</param>
    /// <param name="HeardFrom">Optional allow-listed referral source tag.</param>
    /// <param name="GameAddress">Optional validated game address.</param>
    /// <param name="GameAddressRefreshSeconds">Optional validated refresh interval in seconds.</param>
    /// <param name="BrandName">Optional validated initial server brand name.</param>
    /// <param name="BrandDescription">Optional validated initial server brand description.</param>
    /// <param name="BrandAccent">Optional validated initial server brand accent color.</param>
    /// <param name="IsVietnamese">Whether the page, and so the agreement, was shown in Vietnamese.</param>
    /// <param name="IsAgreementOpened">Whether the text of the agreement was opened before the tick.</param>
    public sealed record PendingFirstHostSetup(
        DateTimeOffset AgreementAcceptedAtUtc,
        string HostName,
        string HostContact,
        string? HeardFrom,
        string GameAddress,
        int? GameAddressRefreshSeconds,
        string BrandName,
        string BrandDescription,
        string BrandAccent,
        bool IsVietnamese,
        bool IsAgreementOpened);

    /// <summary>Server-side pending external 2FA verification entry.</summary>
    public sealed class PendingExternalTwoFactor
    {
        private int _remainingAttempts = 5;

        /// <summary>Initializes a new instance of the <see cref="PendingExternalTwoFactor"/> class.</summary>
        /// <param name="token">Opaque lookup token stored inside <c>hnmo_admin_ext_2fa</c>.</param>
        /// <param name="userId">Admin user ID awaiting TOTP verification.</param>
        /// <param name="provider">External provider identifier.</param>
        /// <param name="providerSubject">External subject identifier.</param>
        /// <param name="returnUrl">Sanitized relative return URL.</param>
        /// <param name="isPersistent">Whether the cookie persists after verification.</param>
        /// <param name="expiresAtUtc">Expiration timestamp.</param>
        /// <param name="pendingHostLink">Optional server-side Hub host-link receipt held until TOTP passes.</param>
        public PendingExternalTwoFactor(
            string token,
            Guid userId,
            string provider,
            string providerSubject,
            string returnUrl,
            bool isPersistent,
            DateTimeOffset expiresAtUtc,
            PendingHostLinkReceipt? pendingHostLink = null)
        {
            this.Token = token;
            this.UserId = userId;
            this.Provider = provider;
            this.ProviderSubject = providerSubject;
            this.ReturnUrl = returnUrl;
            this.IsPersistent = isPersistent;
            this.ExpiresAtUtc = expiresAtUtc;
            this.PendingHostLink = pendingHostLink;
        }

        /// <summary>Gets the opaque lookup token.</summary>
        public string Token { get; }

        /// <summary>Gets the authenticated admin user ID.</summary>
        public Guid UserId { get; }

        /// <summary>Gets the external provider identifier.</summary>
        public string Provider { get; }

        /// <summary>Gets the verified external subject identifier.</summary>
        public string ProviderSubject { get; }

        /// <summary>Gets the sanitized return URL.</summary>
        public string ReturnUrl { get; }

        /// <summary>Gets a value indicating whether the session should persist across browser restarts.</summary>
        public bool IsPersistent { get; }

        /// <summary>Gets the UTC expiration timestamp.</summary>
        public DateTimeOffset ExpiresAtUtc { get; }

        /// <summary>Gets the optional verified Hub host-link receipt held server-side until TOTP succeeds.</summary>
        public PendingHostLinkReceipt? PendingHostLink { get; }

        /// <summary>Gets the remaining verification attempts.</summary>
        public int RemainingAttempts => Volatile.Read(ref this._remainingAttempts);

        /// <summary>Decrements remaining attempts and returns whether the entry should be invalidated.</summary>
        /// <returns><see langword="true"/> when attempts are exhausted; otherwise <see langword="false"/>.</returns>
        internal bool DecrementAttemptAndShouldInvalidate() => Interlocked.Decrement(ref this._remainingAttempts) <= 0;
    }

    /// <summary>Validated Hub Ed25519 key cached per endpoint and key identifier.</summary>
    /// <param name="KeyId">16-char lowercase hex SPKI SHA-256 identifier.</param>
    /// <param name="PublicKeyPem">Validated PEM public key bytes.</param>
    /// <param name="Purpose">Validated key purpose (<c>"admin"</c> or <c>"hnmo-host-link"</c>).</param>
    public sealed record CachedHubKey(string KeyId, byte[] PublicKeyPem, string Purpose);

    /// <summary>Server-side Hub host-link receipt held inside pending external 2FA state until TOTP passes.</summary>
    /// <param name="PayloadBase64">Signed receipt base64 JSON payload.</param>
    /// <param name="SignatureBase64">Ed25519 signature bytes encoded as base64.</param>
    /// <param name="KeyId">Signing key ID.</param>
    /// <param name="AccountToken">Optional Hub account token retained locally for unlink/refresh.</param>
    /// <param name="MachineId">Host primary machine ID.</param>
    /// <param name="LegacyMachineId">Host legacy machine ID.</param>
    /// <param name="FolderCode">Host folder identity code.</param>
    /// <param name="OverridePublicKeyPem">Optional public key PEM bytes for verification.</param>
    /// <param name="PinnedPublicKeyPem">Unused legacy field (pinned keys are never persisted or trusted).</param>
    /// <param name="TargetStateFilePath">Explicit save state file path when <c>DeveloperHub.StateFile</c> is unset.</param>
    /// <param name="AllowTestOverrides">Test-only marker propagated strictly in-memory from <see cref="AdminGoogleAuthOptions.AllowTestOverrides"/>.</param>
    /// <param name="SaveHostLinkWithTestKey">Optional test-only callback supplied by <c>HNMO.Web.Tests</c>.</param>
    public sealed record PendingHostLinkReceipt(
        string PayloadBase64,
        string SignatureBase64,
        string? KeyId,
        string? AccountToken,
        string MachineId,
        string? LegacyMachineId,
        string? FolderCode,
        byte[]? OverridePublicKeyPem,
        string? PinnedPublicKeyPem,
        string? TargetStateFilePath,
        bool AllowTestOverrides = false,
        Func<PendingHostLinkReceipt, HNMO.Integrity.HostLinkValidationResult>? SaveHostLinkWithTestKey = null);

    private sealed record HubKeyCacheBucket(
        IReadOnlyDictionary<string, CachedHubKey> Keys,
        CachedHubKey Latest,
        DateTimeOffset ExpiresAtUtc,
        DateTimeOffset LastUnknownKidRefreshUtc);

    private sealed record StoredLoginCircuitHandoff(LoginCircuitState State, long Sequence);

    private sealed record ExternalLinkChallenge(Guid UserId, DateTimeOffset ExpiresAtUtc);

    /// <summary>Server-side pending Google identity held for one-go linking on the login page.</summary>
    /// <param name="Token">Server-side opaque lookup key.</param>
    /// <param name="BrowserBinding">Browser-bound secret stored inside the encrypted cookie.</param>
    /// <param name="Subject">Verified Google subject identifier.</param>
    /// <param name="Email">Verified Google email address.</param>
    /// <param name="EmailVerified">Whether the email was verified by Google/Hub.</param>
    /// <param name="PendingHostLink">Optional Hub host-link receipt.</param>
    /// <param name="ExpiresAtUtc">UTC expiration timestamp.</param>
    public sealed record PendingGoogleLink(
        string Token,
        string BrowserBinding,
        string Subject,
        string Email,
        bool EmailVerified,
        PendingHostLinkReceipt? PendingHostLink,
        DateTimeOffset ExpiresAtUtc);

    /// <summary>
    /// Issues a short-lived, single-use, browser-bound pending Google link cookie after a login-page Google sign-in
    /// returned <c>NotLinked</c>.
    /// </summary>
    public string CreatePendingGoogleLink(
        string subject,
        string email,
        bool emailVerified,
        PendingHostLinkReceipt? pendingHostLink = null,
        DateTimeOffset? nowUtc = null)
    {
        this.PruneExpiredPendingGoogleLinks(nowUtc ?? DateTimeOffset.UtcNow);
        var now = nowUtc ?? DateTimeOffset.UtcNow;
        var token = GenerateRandomBase64Url(32);
        var binding = GenerateRandomBase64Url(24);
        var entry = new PendingGoogleLink(
            token,
            binding,
            subject,
            email,
            emailVerified,
            pendingHostLink,
            now + PendingGoogleLinkLifetime);
        this._pendingGoogleLinks[token] = entry;
        return this._pendingGoogleLinkProtector.Protect($"{token}:{binding}", PendingGoogleLinkLifetime);
    }

    /// <summary>Checks whether a browser cookie references a live pending Google link without consuming it.</summary>
    public bool TryPeekPendingGoogleLink(string? protectedCookieValue, out PendingGoogleLink? pending, DateTimeOffset? nowUtc = null)
    {
        pending = null;
        if (!this.TryUnprotectPendingGoogleLinkCookie(protectedCookieValue, out var token, out var binding))
        {
            return false;
        }

        if (!this._pendingGoogleLinks.TryGetValue(token, out var entry))
        {
            return false;
        }

        var now = nowUtc ?? DateTimeOffset.UtcNow;
        if (entry.ExpiresAtUtc <= now || !FixedTimeStringEquals(entry.BrowserBinding, binding))
        {
            return false;
        }

        pending = entry;
        return true;
    }

    /// <summary>Atomically consumes a browser-bound pending Google link if valid and unexpired.</summary>
    public bool TryConsumePendingGoogleLink(string? protectedCookieValue, out PendingGoogleLink? pending, DateTimeOffset? nowUtc = null)
    {
        pending = null;
        if (!this.TryUnprotectPendingGoogleLinkCookie(protectedCookieValue, out var token, out var binding))
        {
            return false;
        }

        if (!this._pendingGoogleLinks.TryGetValue(token, out var existing))
        {
            return false;
        }

        var now = nowUtc ?? DateTimeOffset.UtcNow;
        if (existing.ExpiresAtUtc <= now || !FixedTimeStringEquals(existing.BrowserBinding, binding))
        {
            if (existing.ExpiresAtUtc <= now)
            {
                this._pendingGoogleLinks.TryRemove(token, out _);
            }

            return false;
        }

        if (!this._pendingGoogleLinks.TryRemove(token, out var removed))
        {
            return false;
        }

        pending = removed;
        return true;
    }

    /// <summary>Cancels a pending Google link entry if present.</summary>
    public void CancelPendingGoogleLink(string? protectedCookieValue)
    {
        if (this.TryUnprotectPendingGoogleLinkCookie(protectedCookieValue, out var token, out var binding)
            && this._pendingGoogleLinks.TryGetValue(token, out var existing)
            && FixedTimeStringEquals(existing.BrowserBinding, binding))
        {
            this._pendingGoogleLinks.TryRemove(token, out _);
        }
    }

    private bool TryUnprotectPendingGoogleLinkCookie(string? protectedCookieValue, out string token, out string binding)
    {
        token = string.Empty;
        binding = string.Empty;
        if (string.IsNullOrWhiteSpace(protectedCookieValue))
        {
            return false;
        }

        try
        {
            var raw = this._pendingGoogleLinkProtector.Unprotect(protectedCookieValue, out var expiration);
            if (expiration <= DateTimeOffset.UtcNow)
            {
                return false;
            }

            var sep = raw.IndexOf(':', StringComparison.Ordinal);
            if (sep <= 0 || sep >= raw.Length - 1)
            {
                return false;
            }

            token = raw[..sep];
            binding = raw[(sep + 1)..];
            return true;
        }
        catch
        {
            return false;
        }
    }

    private void PruneExpiredPendingGoogleLinks(DateTimeOffset now)
    {
        foreach (var kv in this._pendingGoogleLinks)
        {
            if (kv.Value.ExpiresAtUtc <= now)
            {
                this._pendingGoogleLinks.TryRemove(kv.Key, out _);
            }
        }
    }

    private static bool FixedTimeStringEquals(string a, string b)
    {
        var ba = System.Text.Encoding.UTF8.GetBytes(a);
        var bb = System.Text.Encoding.UTF8.GetBytes(b);
        return CryptographicOperations.FixedTimeEquals(ba, bb);
    }

    private sealed record JwksCacheBucket(
        IReadOnlyDictionary<string, AsymmetricAlgorithm> Keys,
        DateTimeOffset ExpiresAtUtc,
        DateTimeOffset LastUnknownKidRefreshUtc);
}
