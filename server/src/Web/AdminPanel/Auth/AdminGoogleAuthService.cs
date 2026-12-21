// <copyright file="AdminGoogleAuthService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Auth;

using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns;
using HNMO.Integrity;
using HNMO.Interfaces;
using HNMO.Persistence.AdminAuth;
using HNMO.Security.Core;
using HNMO.Web.AdminPanel.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

/// <summary>
/// Implements fail-closed AdminPanel Google Sign-In via the HNMO Hub OIDC relay (<see cref="AdminGoogleSignInMode.HubRelay"/>,
/// default when Hub is reachable) or explicit per-host Google OIDC (<see cref="AdminGoogleSignInMode.Direct"/>),
/// isolated from player website configuration, with automatic Host Account Link receipt persistence on relay login.
/// </summary>
public sealed class AdminGoogleAuthService
{
    /// <summary>Named <see cref="HttpClient"/> used for outbound Google OAuth HTTP calls.</summary>
    public const string HttpClientName = "HNMO.AdminGoogleAuth";

    private const string ExpectedAuditFrontend = "panel";
    private const string AdminAuthDomainPrefix = "HNMO-ADMIN-AUTH-V1\n";
    private static readonly byte[] AdminAuthDomainPrefixBytes = Encoding.UTF8.GetBytes(AdminAuthDomainPrefix);
    private static readonly TimeSpan UpstreamTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan ClockSkewTolerance = TimeSpan.FromSeconds(60);

    private readonly IOptions<AdminPanelAuthOptions> _options;
    private readonly AdminGoogleAuthStateStore _stateStore;
    private readonly IAdminUserExternalLoginRepository _externalLogins;
    private readonly IAdminUserRepository _users;
    private readonly UserManager<AdminUser> _userManager;
    private readonly AdminUserSecretProtector _secretProtector;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger<AdminGoogleAuthService> _logger;
    private readonly TrustedBrowserService? _trustedBrowsers;
    private readonly IAdminRbacService? _rbacService;
    private readonly IHostSettingsService? _hostSettingsService;
    private readonly IAdminAuditRepository? _auditRepository;

    /// <summary>
    /// Initializes a new instance of the <see cref="AdminGoogleAuthService"/> class.
    /// </summary>
    /// <param name="options">Configured AdminPanel auth options.</param>
    /// <param name="stateStore">OAuth state, replay, 2FA handoff, and JWKS cache store.</param>
    /// <param name="externalLogins">Isolated external login repository.</param>
    /// <param name="users">Admin user repository.</param>
    /// <param name="userManager">Identity user manager for admin users.</param>
    /// <param name="secretProtector">DataProtection helper for encrypted Model B secrets.</param>
    /// <param name="httpClientFactory">Outbound HTTP client factory.</param>
    /// <param name="logger">Service logger.</param>
    /// <param name="trustedBrowsers">Optional trusted browser cookie verifier.</param>
    /// <param name="rbacService">Optional RBAC permission resolver.</param>
    /// <param name="hostSettingsService">Optional host settings accessor.</param>
    /// <param name="auditRepository">Optional append-only admin audit repository.</param>
    public AdminGoogleAuthService(
        IOptions<AdminPanelAuthOptions> options,
        AdminGoogleAuthStateStore stateStore,
        IAdminUserExternalLoginRepository externalLogins,
        IAdminUserRepository users,
        UserManager<AdminUser> userManager,
        AdminUserSecretProtector secretProtector,
        IHttpClientFactory httpClientFactory,
        ILogger<AdminGoogleAuthService> logger,
        TrustedBrowserService? trustedBrowsers = null,
        IAdminRbacService? rbacService = null,
        IHostSettingsService? hostSettingsService = null,
        IAdminAuditRepository? auditRepository = null)
    {
        this._options = options;
        this._stateStore = stateStore;
        this._externalLogins = externalLogins;
        this._users = users;
        this._userManager = userManager;
        this._secretProtector = secretProtector;
        this._httpClientFactory = httpClientFactory;
        this._logger = logger;
        this._trustedBrowsers = trustedBrowsers;
        this._rbacService = rbacService;
        this._hostSettingsService = hostSettingsService;
        this._auditRepository = auditRepository;
    }

    /// <summary>Masks an email address so local UI/audit output never reveals full external addresses unnecessarily.</summary>
    /// <param name="email">The raw email address.</param>
    /// <returns>Masked representation such as <c>a***@example.com</c>.</returns>
    public static string MaskEmail(string? email) => AdminExternalLoginNotice.MaskEmail(email);

    /// <summary>Computes a non-reversible truncated SHA-256 hex digest of an external subject for audit attribution.</summary>
    /// <param name="subject">Raw provider subject identifier.</param>
    /// <returns>16 lowercase hex characters.</returns>
    public static string HashSubject(string? subject)
    {
        if (string.IsNullOrWhiteSpace(subject))
        {
            return "unknown";
        }

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("google-sub|" + subject.Trim())))[..16].ToLowerInvariant();
    }

    /// <summary>Parses a persisted mode string into <see cref="AdminGoogleSignInMode"/>.</summary>
    /// <param name="rawMode">Raw configuration string.</param>
    /// <param name="mode">Parsed enum value.</param>
    /// <returns><see langword="true"/> when recognized; otherwise <see langword="false"/>.</returns>
    public static bool TryParseMode(string? rawMode, out AdminGoogleSignInMode mode)
    {
        mode = AdminGoogleSignInMode.Auto;
        if (string.IsNullOrWhiteSpace(rawMode))
        {
            return true;
        }

        switch (rawMode.Trim().ToLowerInvariant())
        {
            case "auto":
                mode = AdminGoogleSignInMode.Auto;
                return true;
            case "hub_relay":
            case "hubrelay":
            case "hub":
                mode = AdminGoogleSignInMode.HubRelay;
                return true;
            case "direct":
                mode = AdminGoogleSignInMode.Direct;
                return true;
            case "off":
            case "disabled":
                mode = AdminGoogleSignInMode.Disabled;
                return true;
            default:
                mode = AdminGoogleSignInMode.Disabled;
                return false;
        }
    }

    /// <summary>
    /// Returns whether Google Sign-In currently has Hub relay or Direct OIDC configured and enabled for the login page.
    /// </summary>
    /// <returns><see langword="true"/> when the Google button is configured.</returns>
    public bool IsAvailable() => this.ResolveEffectiveSettings().ActiveMode != AdminGoogleSignInMode.Disabled;

    /// <summary>Returns the currently active Google Sign-In mode resolved from options, host settings, and Hub URL.</summary>
    /// <returns>The resolved <see cref="AdminGoogleSignInMode"/>.</returns>
    public AdminGoogleSignInMode GetActiveMode() => this.ResolveEffectiveSettings().ActiveMode;

    /// <summary>
    /// Returns whether Google Sign-In should be shown for <paramref name="httpContext"/>
    /// (hidden on plain-HTTP non-loopback LAN requests where OAuth callbacks would fail closed).
    /// </summary>
    /// <param name="httpContext">Current HTTP context (if available).</param>
    /// <returns><see langword="true"/> when Google Sign-In is available for this request.</returns>
    public bool IsAvailableForRequest(HttpContext? httpContext)
    {
        if (!this.IsAvailable())
        {
            return false;
        }

        if (httpContext is null)
        {
            return true;
        }

        return HostComputerRequest.IsFromHostComputer(httpContext) || AdminRequestOrigin.IsEffectiveHttps(httpContext);
    }

    /// <summary>
    /// Returns whether account-level Google linking/unlinking is supported in the current deployment.
    /// </summary>
    /// <returns><see langword="true"/> when Google Sign-In and external login storage are available.</returns>
    public bool IsLinkSupported()
        => this.IsAvailable() && this._externalLogins is not UnavailableAdminUserExternalLoginRepository;

    /// <summary>
    /// Issues a single-use 60-second challenge allowing <paramref name="userId"/> to start <c>flow=link</c>
    /// after authenticating their current local password or TOTP.
    /// </summary>
    /// <param name="userId">Authenticated admin user ID.</param>
    /// <returns>Opaque single-use challenge token, or <see langword="null"/> if linking is unavailable.</returns>
    public string? TryCreateLinkChallenge(Guid userId)
    {
        if (!this.IsLinkSupported() || userId == Guid.Empty)
        {
            return null;
        }

        return this._stateStore.CreateLinkChallenge(userId);
    }

    /// <summary>
    /// Handles <c>GET /auth/google/start</c>, validating host/HTTPS origin, resolving Model A or Model B,
    /// issuing PKCE + correlation cookie, and redirecting to the upstream authorization endpoint.
    /// </summary>
    /// <param name="httpContext">Current HTTP request context.</param>
    /// <param name="cancellationToken">Request cancellation token.</param>
    /// <returns>HTTP result (redirect or fail-closed 403).</returns>
    public async Task<IResult> StartAsync(HttpContext httpContext, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(httpContext);

        var effective = this.ResolveEffectiveSettings();
        var pathBase = AdminRequestOrigin.EffectivePathBase(httpContext);
        var flowQuery = httpContext.Request.Query["flow"].FirstOrDefault();
        var isLinkFlow = string.Equals(flowQuery, "link", StringComparison.OrdinalIgnoreCase);
        var failurePage = isLinkFlow ? AdminAuthenticationDefaults.SecurityPath : AdminAuthenticationDefaults.LoginPath;

        if (!AdminRequestOrigin.TryResolveCallbackOrigin(
                httpContext,
                effective.AllowedOrigins,
                effective.PublicAddress,
                effective.OpenBrowserUrl,
                effective.WebPort,
                out var origin,
                out var originFailure))
        {
            if (originFailure == AdminGoogleStartFailureKind.RequiresHttps)
            {
                return Results.Redirect(BuildPageErrorRedirect(pathBase, failurePage, "google-requires-https"));
            }

            this._logger.LogWarning("AdminPanel Google OAuth start rejected due to untrusted origin or Host header mismatch.");
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }

        if (effective.ActiveMode == AdminGoogleSignInMode.Disabled)
        {
            return Results.Redirect(BuildPageErrorRedirect(pathBase, failurePage, "google-unavailable"));
        }

        // Canonicalize local loopback sign-in starts to 127.0.0.1 (RFC 8252) before creating the transaction
        // or setting the host-only hnmo_admin_oauth cookie, so tray (localhost) and launcher (127.0.0.1) share one origin.
        // Skip for flow=link so an already-authenticated session cookie on localhost stays valid through the link flow.
        var rawLoopbackHost = httpContext.Request.Host.Host.Trim('[', ']');
        if (!isLinkFlow
            && HostComputerRequest.IsFromHostComputer(httpContext)
            && !string.Equals(rawLoopbackHost, "127.0.0.1", StringComparison.Ordinal))
        {
            var canonicalScheme = AdminRequestOrigin.IsEffectiveHttps(httpContext) ? Uri.UriSchemeHttps : Uri.UriSchemeHttp;
            var canonicalOrigin = FormatCanonicalLoopbackOrigin(canonicalScheme, httpContext.Request.Host.Port);
            var canonicalTarget = $"{canonicalOrigin}{pathBase}{AdminAuthenticationDefaults.GoogleStartEndpointPath}{httpContext.Request.QueryString.Value}";
            this._logger.LogInformation(
                "Redirecting AdminPanel Google OAuth start from loopback host {SourceHost} to canonical 127.0.0.1 origin.",
                SanitizeLogToken(rawLoopbackHost, 64));
            return Results.Redirect(canonicalTarget);
        }

        Guid? linkUserId = null;
        var flowKind = AdminGoogleFlowKind.SignIn;
        if (isLinkFlow)
        {
            flowKind = AdminGoogleFlowKind.Link;
            if (httpContext.User.Identity?.IsAuthenticated != true
                || !Guid.TryParse(httpContext.User.FindFirstValue(ClaimTypes.NameIdentifier), out var parsedUserId))
            {
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            }

            var challenge = httpContext.Request.Query["challenge"].FirstOrDefault();
            if (!this._stateStore.TryConsumeLinkChallenge(challenge, parsedUserId))
            {
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            }

            var targetUser = await this._users.GetByIdAsync(parsedUserId).ConfigureAwait(false);
            if (targetUser is null || targetUser.IsDisabled || BootstrapAdminUserProvider.IsBootstrapUser(targetUser))
            {
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            }

            linkUserId = parsedUserId;
        }

        var callbackUrl = $"{origin}{pathBase}{AdminAuthenticationDefaults.GoogleCallbackEndpointPath}";
        var panelBaseUri = $"{origin}{pathBase}/";
        var rawReturnUrl = httpContext.Request.Query["returnUrl"].FirstOrDefault();
        var safeReturnUrl = isLinkFlow
            ? string.Empty
            : ReturnUrlValidator.GetSafeReturnUrl(rawReturnUrl, panelBaseUri);

        var (tx, protectedCookie) = this._stateStore.CreateOAuthTransaction(
            effective.ActiveMode,
            callbackUrl,
            safeReturnUrl,
            flowKind,
            linkUserId);

        string? redirectUrl;
        if (effective.ActiveMode == AdminGoogleSignInMode.HubRelay)
        {
            redirectUrl = await this.TryStartHubRelayAsync(effective, tx, cancellationToken).ConfigureAwait(false);
            if (string.IsNullOrEmpty(redirectUrl))
            {
                this._stateStore.TryConsumeOAuthTransaction(tx.State, out _);
                await this.WriteAuditAsync(
                    linkUserId?.ToString() ?? "anonymous",
                    linkUserId is not null ? "link" : "login",
                    "admin_auth_google_failed",
                    new { mode = nameof(AdminGoogleSignInMode.HubRelay), flow = flowKind.ToString() },
                    "Failed",
                    new { reason = "hub_start_unavailable" },
                    cancellationToken).ConfigureAwait(false);
                return Results.Redirect(BuildPageErrorRedirect(pathBase, failurePage, "google-unavailable"));
            }
        }
        else
        {
            redirectUrl = BuildDirectAuthorizeUrl(effective, tx);
        }

        httpContext.Response.Cookies.Append(
            AdminAuthenticationDefaults.OAuthStateCookieName,
            protectedCookie,
            new CookieOptions
            {
                HttpOnly = true,
                Secure = AdminRequestOrigin.IsEffectiveHttps(httpContext),
                SameSite = SameSiteMode.Lax,
                IsEssential = true,
                Path = string.IsNullOrEmpty(pathBase) ? "/" : pathBase,
                Expires = DateTimeOffset.UtcNow + AdminGoogleAuthStateStore.OAuthTransactionLifetime,
            });

        return Results.Redirect(redirectUrl);
    }

    /// <summary>
    /// Handles <c>GET /auth/google/callback</c>, verifying state/CSRF correlation, PKCE exchange,
    /// JWKS ID token signatures, identity resolution, K3/2FA enforcement, and cookie issuance.
    /// </summary>
    /// <param name="httpContext">Current HTTP request context.</param>
    /// <param name="cancellationToken">Request cancellation token.</param>
    /// <returns>HTTP result (redirect on login/link outcome or 403 fail-closed on CSRF/signature/claim rejection).</returns>
    public async Task<IResult> HandleCallbackAsync(HttpContext httpContext, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(httpContext);

        var effective = this.ResolveEffectiveSettings();
        var pathBase = AdminRequestOrigin.EffectivePathBase(httpContext);
        var callbackPath = SanitizeLogToken(httpContext.Request.Path.Value, 128);

        if (!AdminRequestOrigin.TryResolveCallbackOrigin(
                httpContext,
                effective.AllowedOrigins,
                effective.PublicAddress,
                effective.OpenBrowserUrl,
                effective.WebPort,
                out var currentOrigin,
                out var originFailure))
        {
            var untrustedOrigin = SanitizeLogToken($"{httpContext.Request.Scheme}://{httpContext.Request.Host.Value}", 128);
            if (originFailure == AdminGoogleStartFailureKind.RequiresHttps)
            {
                this.LogCallbackRejection("google-requires-https", "requires_https", "unknown", untrustedOrigin, callbackPath);
                return Results.Redirect(BuildPageErrorRedirect(pathBase, AdminAuthenticationDefaults.LoginPath, "google-requires-https"));
            }

            this.LogCallbackRejection("google-origin-mismatch", originFailure.ToString(), "unknown", untrustedOrigin, callbackPath);
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }

        var oauthCookieRaw = httpContext.Request.Cookies[AdminAuthenticationDefaults.OAuthStateCookieName];
        ExpireCookie(httpContext, AdminAuthenticationDefaults.OAuthStateCookieName, pathBase);

        var queryState = httpContext.Request.Query["state"].FirstOrDefault();
        var queryCode = httpContext.Request.Query["code"].FirstOrDefault();
        var queryError = httpContext.Request.Query["error"].FirstOrDefault();

        if (string.IsNullOrWhiteSpace(oauthCookieRaw))
        {
            if (!string.IsNullOrEmpty(queryState))
            {
                this._stateStore.TryConsumeOAuthTransaction(queryState, out _);
            }

            this.LogCallbackRejection("google-cookie-missing", "cookie_missing", "unknown", currentOrigin, callbackPath);
            return Results.Redirect(BuildPageErrorRedirect(pathBase, AdminAuthenticationDefaults.LoginPath, "google-cookie-missing"));
        }

        if (!this._stateStore.TryUnprotectOAuthCookie(oauthCookieRaw, out var cookiePayload) || cookiePayload is null)
        {
            if (!string.IsNullOrEmpty(queryState))
            {
                this._stateStore.TryConsumeOAuthTransaction(queryState, out _);
            }

            this.LogCallbackRejection("google-session-expired", "cookie_unprotect_failed", "unknown", currentOrigin, callbackPath);
            return Results.Redirect(BuildPageErrorRedirect(pathBase, AdminAuthenticationDefaults.LoginPath, "google-session-expired"));
        }

        if (!FixedTimeEqualsUtf8(cookiePayload.State, queryState))
        {
            this._stateStore.TryConsumeOAuthTransaction(cookiePayload.State, out _);
            this.LogCallbackRejection("google-state-mismatch", "state_mismatch", "unknown", currentOrigin, callbackPath);
            return Results.Redirect(BuildPageErrorRedirect(pathBase, AdminAuthenticationDefaults.LoginPath, "google-state-mismatch"));
        }

        if (!this._stateStore.TryConsumeOAuthTransactionWithReason(queryState, out var tx, out var txFailureDetail) || tx is null)
        {
            this.LogCallbackRejection("google-session-expired", txFailureDetail, "unknown", currentOrigin, callbackPath);
            return Results.Redirect(BuildPageErrorRedirect(pathBase, AdminAuthenticationDefaults.LoginPath, "google-session-expired"));
        }

        if (!FixedTimeEqualsUtf8(cookiePayload.BrowserNonce, tx.BrowserNonce))
        {
            this.LogCallbackRejection("google-state-mismatch", "browser_nonce_mismatch", "unknown", currentOrigin, callbackPath);
            return Results.Redirect(BuildPageErrorRedirect(pathBase, AdminAuthenticationDefaults.LoginPath, "google-state-mismatch"));
        }

        var flowFailurePage = tx.FlowKind == AdminGoogleFlowKind.Link
            ? AdminAuthenticationDefaults.SecurityPath
            : AdminAuthenticationDefaults.LoginPath;
        var flowLabel = tx.FlowKind == AdminGoogleFlowKind.Link ? "link" : "signin";

        if (!string.Equals(cookiePayload.CallbackUrl, tx.CallbackUrl, StringComparison.Ordinal))
        {
            this.LogCallbackRejection("google-origin-mismatch", "cookie_tx_callback_mismatch", flowLabel, currentOrigin, callbackPath);
            return Results.Redirect(BuildPageErrorRedirect(pathBase, flowFailurePage, "google-origin-mismatch"));
        }

        if (!string.Equals($"{currentOrigin}{pathBase}{AdminAuthenticationDefaults.GoogleCallbackEndpointPath}", tx.CallbackUrl, StringComparison.Ordinal))
        {
            this.LogCallbackRejection("google-origin-mismatch", "callback_origin_mismatch", flowLabel, currentOrigin, callbackPath);
            return Results.Redirect(BuildPageErrorRedirect(pathBase, flowFailurePage, "google-origin-mismatch"));
        }

        if (!string.IsNullOrWhiteSpace(queryError))
        {
            this.LogCallbackRejection("google-cancelled", "provider_error", flowLabel, currentOrigin, callbackPath);
            return Results.Redirect(BuildPageErrorRedirect(pathBase, flowFailurePage, "google-cancelled"));
        }

        if (string.IsNullOrWhiteSpace(queryCode))
        {
            this.LogCallbackRejection("google-missing-code", "missing_code", flowLabel, currentOrigin, callbackPath);
            return Results.Redirect(BuildPageErrorRedirect(pathBase, flowFailurePage, "google-missing-code"));
        }

        if (effective.ActiveMode != tx.Mode)
        {
            this.LogCallbackRejection("google-unavailable", "mode_mismatch", flowLabel, currentOrigin, callbackPath);
            return Results.Redirect(BuildPageErrorRedirect(pathBase, flowFailurePage, "google-unavailable"));
        }

        if (tx.Mode != AdminGoogleSignInMode.Direct && tx.Mode != AdminGoogleSignInMode.HubRelay)
        {
            this.LogCallbackRejection("google-unavailable", "invalid_mode", flowLabel, currentOrigin, callbackPath);
            return Results.Redirect(BuildPageErrorRedirect(pathBase, flowFailurePage, "google-unavailable"));
        }

        var exchangeResult = tx.Mode == AdminGoogleSignInMode.HubRelay
            ? await this.ExchangeAndVerifyHubRelayAsync(effective, tx, queryCode, cancellationToken).ConfigureAwait(false)
            : await this.ExchangeAndVerifyDirectResultAsync(effective, tx, queryCode, cancellationToken).ConfigureAwait(false);

        if (exchangeResult.Outcome is not { } exchangeOutcome)
        {
            this.LogCallbackRejection(
                "google-exchange-failed",
                exchangeResult.FailureReason ?? "exchange_failed",
                flowLabel,
                currentOrigin,
                callbackPath);
            return Results.Redirect(BuildPageErrorRedirect(pathBase, flowFailurePage, "google-exchange-failed"));
        }

        if (tx.FlowKind == AdminGoogleFlowKind.Link)
        {
            return await this.CompleteLinkCallbackAsync(httpContext, tx, exchangeOutcome, pathBase, currentOrigin, callbackPath, cancellationToken).ConfigureAwait(false);
        }

        return await this.CompleteSignInCallbackAsync(httpContext, effective, tx, exchangeOutcome, pathBase, cancellationToken).ConfigureAwait(false);
    }

    private static string FormatCanonicalLoopbackOrigin(string scheme, int? port)
    {
        if (port is not { } p)
        {
            return $"{scheme}://127.0.0.1";
        }

        var isDefault = (scheme == Uri.UriSchemeHttps && p == 443) || (scheme == Uri.UriSchemeHttp && p == 80);
        return isDefault
            ? $"{scheme}://127.0.0.1"
            : $"{scheme}://127.0.0.1:{p.ToString(CultureInfo.InvariantCulture)}";
    }

    private static string SanitizeLogToken(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return "unknown";
        }

        var builder = new StringBuilder(Math.Min(value.Length, maxLength));
        foreach (var ch in value)
        {
            if (builder.Length >= maxLength)
            {
                break;
            }

            builder.Append(char.IsControl(ch) ? '_' : ch);
        }

        return builder.Length == 0 ? "unknown" : builder.ToString();
    }

    private void LogCallbackRejection(string reason, string subReason, string flow, string origin, string path)
    {
        this._logger.LogWarning(
            "AdminPanel Google OAuth callback rejected. Reason={Reason}, SubReason={SubReason}, Flow={Flow}, Origin={Origin}, Path={Path}.",
            reason,
            subReason,
            flow,
            origin,
            path);
    }

    private static string BuildPageErrorRedirect(string pathBase, string pagePath, string errorCode)
        => $"{pathBase}{pagePath}?error={Uri.EscapeDataString(errorCode)}";

    private static string BuildSuccessRedirect(string pathBase, string safeReturnUrl)
    {
        if (string.IsNullOrEmpty(safeReturnUrl))
        {
            return string.IsNullOrEmpty(pathBase) ? "/" : $"{pathBase}/";
        }

        var trimmed = safeReturnUrl.TrimStart('/');
        return $"{pathBase}/{trimmed}";
    }

    private static string BuildDirectAuthorizeUrl(EffectiveGoogleSettings settings, AdminGoogleAuthStateStore.OAuthTransaction tx)
    {
        var challenge = AdminGoogleAuthStateStore.ComputeBase64UrlSha256(tx.CodeVerifier);
        var query = new Dictionary<string, string?>
        {
            ["client_id"] = settings.DirectClientId,
            ["redirect_uri"] = tx.CallbackUrl,
            ["response_type"] = "code",
            ["scope"] = "openid email profile",
            ["state"] = tx.State,
            ["nonce"] = tx.Nonce,
            ["code_challenge"] = challenge,
            ["code_challenge_method"] = "S256",
            ["prompt"] = "select_account",
        };
        return QueryHelpers.AddQueryString(settings.DirectAuthorizeEndpoint, query);
    }

    private static void ExpireCookie(HttpContext httpContext, string cookieName, string pathBase)
    {
        httpContext.Response.Cookies.Delete(
            cookieName,
            new CookieOptions
            {
                HttpOnly = true,
                Secure = AdminRequestOrigin.IsEffectiveHttps(httpContext),
                SameSite = SameSiteMode.Lax,
                IsEssential = true,
                Path = string.IsNullOrEmpty(pathBase) ? "/" : pathBase,
            });
    }

    private static bool FixedTimeEqualsUtf8(string? a, string? b)
    {
        if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b))
        {
            return false;
        }

        return CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(a), Encoding.UTF8.GetBytes(b));
    }

    private static byte[] DecodeBase64Url(string input)
    {
        var normalized = input.Replace('-', '+').Replace('_', '/');
        switch (normalized.Length % 4)
        {
            case 2:
                normalized += "==";
                break;
            case 3:
                normalized += "=";
                break;
            case 1:
                throw new FormatException("Invalid base64url length.");
        }

        return Convert.FromBase64String(normalized);
    }

    private static bool TryGetJsonString(JsonElement root, string propertyName, out string value)
    {
        value = string.Empty;
        if (!root.TryGetProperty(propertyName, out var prop) || prop.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        value = prop.GetString() ?? string.Empty;
        return !string.IsNullOrWhiteSpace(value);
    }

    private static bool TryGetUnixTimestamp(JsonElement root, string propertyName, out long unixSeconds)
    {
        unixSeconds = 0;
        if (!root.TryGetProperty(propertyName, out var prop) || prop.ValueKind != JsonValueKind.Number)
        {
            return false;
        }

        return prop.TryGetInt64(out unixSeconds);
    }

    private static bool IsGoogleIssuer(string? issuer)
        => string.Equals(issuer?.TrimEnd('/'), "https://accounts.google.com", StringComparison.Ordinal)
           || string.Equals(issuer?.TrimEnd('/'), "accounts.google.com", StringComparison.Ordinal);

    private static bool VerifyJwtSignature(string signingInput, string signatureB64Url, string alg, AsymmetricAlgorithm key)
    {
        var data = Encoding.ASCII.GetBytes(signingInput);
        var signature = DecodeBase64Url(signatureB64Url);
        return alg switch
        {
            "RS256" when key is RSA rsa => rsa.VerifyData(data, signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1),
            "ES256" when key is ECDsa ecd => ecd.VerifyData(data, signature, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation),
            _ => false,
        };
    }

    private static Dictionary<string, AsymmetricAlgorithm> ParseJwks(string json)
    {
        var result = new Dictionary<string, AsymmetricAlgorithm>(StringComparer.Ordinal);
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("keys", out var keysProp) || keysProp.ValueKind != JsonValueKind.Array)
        {
            return result;
        }

        foreach (var item in keysProp.EnumerateArray())
        {
            if (!TryGetJsonString(item, "kid", out var kid) || !TryGetJsonString(item, "kty", out var kty))
            {
                continue;
            }

            if (item.TryGetProperty("use", out var useProp)
                && useProp.ValueKind == JsonValueKind.String
                && !string.Equals(useProp.GetString(), "sig", StringComparison.Ordinal))
            {
                continue;
            }

            try
            {
                if (string.Equals(kty, "RSA", StringComparison.Ordinal)
                    && TryGetJsonString(item, "n", out var n)
                    && TryGetJsonString(item, "e", out var e))
                {
                    var rsa = RSA.Create();
                    rsa.ImportParameters(new RSAParameters
                    {
                        Modulus = DecodeBase64Url(n),
                        Exponent = DecodeBase64Url(e),
                    });
                    result[kid] = rsa;
                }
                else if (string.Equals(kty, "EC", StringComparison.Ordinal)
                         && TryGetJsonString(item, "crv", out var crv)
                         && string.Equals(crv, "P-256", StringComparison.Ordinal)
                         && TryGetJsonString(item, "x", out var x)
                         && TryGetJsonString(item, "y", out var y))
                {
                    var ec = ECDsa.Create(new ECParameters
                    {
                        Curve = ECCurve.NamedCurves.nistP256,
                        Q = new ECPoint
                        {
                            X = DecodeBase64Url(x),
                            Y = DecodeBase64Url(y),
                        },
                    });
                    result[kid] = ec;
                }
            }
            catch (Exception ex) when (ex is FormatException or CryptographicException)
            {
                // Ignore malformed JWK entries and inspect remaining keys.
            }
        }

        return result;
    }

    private static string? FirstNonEmpty(params string?[] candidates)
    {
        foreach (var candidate in candidates)
        {
            if (!string.IsNullOrWhiteSpace(candidate))
            {
                return candidate.Trim();
            }
        }

        return null;
    }

    private static CancellationTokenSource CreateTimeoutCts(CancellationToken requestAborted)
    {
        var cts = CancellationTokenSource.CreateLinkedTokenSource(requestAborted);
        cts.CancelAfter(UpstreamTimeout);
        return cts;
    }

    private async Task<IResult> CompleteLinkCallbackAsync(
        HttpContext httpContext,
        AdminGoogleAuthStateStore.OAuthTransaction tx,
        VerifiedExchangeOutcome exchangeOutcome,
        string pathBase,
        string currentOrigin,
        string callbackPath,
        CancellationToken cancellationToken)
    {
        var identity = exchangeOutcome.Identity;
        if (tx.LinkUserId is not { } targetUserId
            || httpContext.User.Identity?.IsAuthenticated != true
            || !Guid.TryParse(httpContext.User.FindFirstValue(ClaimTypes.NameIdentifier), out var sessionUserId)
            || sessionUserId != targetUserId)
        {
            this.LogCallbackRejection("google-session-expired", "link_session_mismatch", "link", currentOrigin, callbackPath);
            return Results.Redirect(BuildPageErrorRedirect(pathBase, AdminAuthenticationDefaults.SecurityPath, "google-session-expired"));
        }

        var targetUser = await this._users.GetByIdAsync(targetUserId).ConfigureAwait(false);
        if (targetUser is null || targetUser.IsDisabled || BootstrapAdminUserProvider.IsBootstrapUser(targetUser))
        {
            this.LogCallbackRejection("google-account-disabled", "link_target_ineligible", "link", currentOrigin, callbackPath);
            return Results.Redirect(BuildPageErrorRedirect(pathBase, AdminAuthenticationDefaults.SecurityPath, "google-account-disabled"));
        }

        var bind = await this._externalLogins.BindDirectAsync(
            targetUserId,
            ExternalLoginProviders.Google,
            identity.Subject,
            identity.Email,
            targetUserId,
            cancellationToken).ConfigureAwait(false);

        if (bind.Status == AdminExternalLoginMutationStatus.Succeeded)
        {
            var hostSettings = this.LoadHostSettingsSafely();
            if (exchangeOutcome.PendingHostLink is { } hostLink && IsEligibleHostLinkAdmin(targetUser, hostSettings))
            {
                TryPersistPendingHostLink(hostLink, this._logger);
            }

            await this.WriteAuditAsync(
                targetUserId.ToString(),
                targetUser.LoginName,
                "admin_auth_google_linked",
                new { targetUserId, provider = ExternalLoginProviders.Google, email = MaskEmail(identity.Email) },
                "Succeeded",
                new { linked = true },
                cancellationToken).ConfigureAwait(false);
            return Results.Redirect($"{pathBase}{AdminAuthenticationDefaults.SecurityPath}?google=linked");
        }

        await this.WriteAuditAsync(
            targetUserId.ToString(),
            targetUser.LoginName,
            "admin_auth_google_linked",
            new { targetUserId, provider = ExternalLoginProviders.Google, email = MaskEmail(identity.Email) },
            "Failed",
            new { reason = bind.Status.ToString() },
            cancellationToken).ConfigureAwait(false);
        return Results.Redirect(BuildPageErrorRedirect(pathBase, AdminAuthenticationDefaults.SecurityPath, "google-conflict"));
    }

    private async Task<IResult> CompleteSignInCallbackAsync(
        HttpContext httpContext,
        EffectiveGoogleSettings effective,
        AdminGoogleAuthStateStore.OAuthTransaction tx,
        VerifiedExchangeOutcome exchangeOutcome,
        string pathBase,
        CancellationToken cancellationToken)
    {
        var identity = exchangeOutcome.Identity;
        var resolve = await this._externalLogins.ResolveOrClaimForLoginAsync(
            ExternalLoginProviders.Google,
            identity.Subject,
            identity.Email,
            cancellationToken).ConfigureAwait(false);

        switch (resolve.Status)
        {
            case AdminExternalLoginResolveStatus.NotLinked:
                await this.WriteAuditAsync(
                    HashSubject(identity.Subject),
                    MaskEmail(identity.Email),
                    "admin_auth_google_failed",
                    new { provider = ExternalLoginProviders.Google },
                    "Refused",
                    new { reason = "not_linked" },
                    cancellationToken).ConfigureAwait(false);
                return Results.Redirect(BuildPageErrorRedirect(pathBase, AdminAuthenticationDefaults.LoginPath, "google-not-linked"));

            case AdminExternalLoginResolveStatus.UserDisabled:
                await this.WriteAuditAsync(
                    resolve.User?.Id.ToString() ?? HashSubject(identity.Subject),
                    resolve.User?.LoginName ?? MaskEmail(identity.Email),
                    "admin_auth_google_failed",
                    new { provider = ExternalLoginProviders.Google },
                    "Refused",
                    new { reason = "user_disabled" },
                    cancellationToken).ConfigureAwait(false);
                return Results.Redirect(BuildPageErrorRedirect(pathBase, AdminAuthenticationDefaults.LoginPath, "google-account-disabled"));

            case AdminExternalLoginResolveStatus.UserLockedOut:
                await this.WriteAuditAsync(
                    resolve.User?.Id.ToString() ?? HashSubject(identity.Subject),
                    resolve.User?.LoginName ?? MaskEmail(identity.Email),
                    "admin_auth_google_failed",
                    new { provider = ExternalLoginProviders.Google },
                    "LockedOut",
                    new { reason = "user_locked_out" },
                    cancellationToken).ConfigureAwait(false);
                return Results.Redirect(BuildPageErrorRedirect(pathBase, AdminAuthenticationDefaults.LoginPath, "google-locked-out"));

            case AdminExternalLoginResolveStatus.StorageUnavailable:
                return Results.Redirect(BuildPageErrorRedirect(pathBase, AdminAuthenticationDefaults.LoginPath, "google-unavailable"));
        }

        if (resolve.User is not { } user || resolve.Login is not { } login || BootstrapAdminUserProvider.IsBootstrapUser(user) || user.IsDisabled)
        {
            return Results.Redirect(BuildPageErrorRedirect(pathBase, AdminAuthenticationDefaults.LoginPath, "google-not-linked"));
        }

        if (await this._userManager.IsLockedOutAsync(user).ConfigureAwait(false))
        {
            await this.WriteAuditAsync(
                user.Id.ToString(),
                user.LoginName,
                "admin_auth_google_failed",
                new { provider = ExternalLoginProviders.Google },
                "LockedOut",
                new { reason = "identity_lockout" },
                cancellationToken).ConfigureAwait(false);
            return Results.Redirect(BuildPageErrorRedirect(pathBase, AdminAuthenticationDefaults.LoginPath, "google-locked-out"));
        }

        if (resolve.Status == AdminExternalLoginResolveStatus.ClaimedInvite)
        {
            await this.WriteAuditAsync(
                user.Id.ToString(),
                user.LoginName,
                "admin_auth_google_invite_claimed",
                new { targetUserId = user.Id, email = MaskEmail(identity.Email) },
                "Succeeded",
                new { claimed = true },
                cancellationToken).ConfigureAwait(false);
        }

        var fromAfar = !HostComputerRequest.IsFromHostComputer(httpContext);
        var usedSecondFactor = false;

        var hostSettings = this.LoadHostSettingsSafely();
        var eligibleHostLink = exchangeOutcome.PendingHostLink is { } verifiedLink && IsEligibleHostLinkAdmin(user, hostSettings)
            ? verifiedLink
            : null;

        if (user.IsTwoFactorEnabled)
        {
            var trustedCookie = httpContext.Request.Cookies[TrustedBrowserService.CookieName];
            var isTrustedBrowser = this._trustedBrowsers?.Trusts(trustedCookie, user) == true;
            if (isTrustedBrowser)
            {
                usedSecondFactor = true;
            }
            else
            {
                var pendingCookie = this._stateStore.CreatePendingExternalTwoFactor(
                    user.Id,
                    ExternalLoginProviders.Google,
                    identity.Subject,
                    tx.ReturnUrl,
                    isPersistent: false,
                    pendingHostLink: eligibleHostLink);

                httpContext.Response.Cookies.Append(
                    AdminAuthenticationDefaults.PendingExternalTwoFactorCookieName,
                    pendingCookie,
                    new CookieOptions
                    {
                        HttpOnly = true,
                        Secure = AdminRequestOrigin.IsEffectiveHttps(httpContext),
                        SameSite = SameSiteMode.Lax,
                        IsEssential = true,
                        Path = string.IsNullOrEmpty(pathBase) ? "/" : pathBase,
                        Expires = DateTimeOffset.UtcNow + AdminGoogleAuthStateStore.PendingTwoFactorLifetime,
                    });

                await this.WriteAuditAsync(
                    user.Id.ToString(),
                    user.LoginName,
                    "admin_auth_google_login",
                    new { fromAfar, step = "2fa" },
                    "Pending2FA",
                    new { pendingTwoFactor = true },
                    cancellationToken).ConfigureAwait(false);

                var stepUrl = string.IsNullOrEmpty(tx.ReturnUrl)
                    ? $"{pathBase}{AdminAuthenticationDefaults.LoginPath}?step=2fa"
                    : $"{pathBase}{AdminAuthenticationDefaults.LoginPath}?step=2fa&returnUrl={Uri.EscapeDataString(tx.ReturnUrl)}";
                return Results.Redirect(stepUrl);
            }
        }
        else if (fromAfar)
        {
            await this.WriteAuditAsync(
                user.Id.ToString(),
                user.LoginName,
                "admin_auth_google_failed",
                new { fromAfar = true },
                "Refused",
                new { reason = "two_factor_setup_required" },
                cancellationToken).ConfigureAwait(false);
            return Results.Redirect(BuildPageErrorRedirect(pathBase, AdminAuthenticationDefaults.LoginPath, "google-2fa-setup-required"));
        }

        await this._userManager.ResetAccessFailedCountAsync(user).ConfigureAwait(false);
        user.LastLoginAt = DateTime.UtcNow;
        await this._userManager.UpdateAsync(user).ConfigureAwait(false);
        await this._externalLogins.RecordLoginTimestampAsync(login.Id, DateTime.UtcNow, cancellationToken).ConfigureAwait(false);

        var rbacState = this._rbacService is not null
            ? await this._rbacService.GetUserEffectiveStateAsync(user.Id, user.Roles, cancellationToken).ConfigureAwait(false)
            : null;
        var claims = AdminLoginService.CreateClaims(user, usedSecondFactor, rbacState, usedGoogle: true);
        var identityClaims = new ClaimsIdentity(
            claims,
            CookieAuthenticationDefaults.AuthenticationScheme,
            ClaimTypes.Name,
            ClaimTypes.Role);
        var authProperties = new AuthenticationProperties
        {
            IsPersistent = false,
            AllowRefresh = true,
        };
        await httpContext.SignInAsync(
                CookieAuthenticationDefaults.AuthenticationScheme,
                new ClaimsPrincipal(identityClaims),
                authProperties)
            .ConfigureAwait(false);

        if (eligibleHostLink is not null)
        {
            TryPersistPendingHostLink(eligibleHostLink, this._logger);
        }

        await this.WriteAuditAsync(
            user.Id.ToString(),
            user.LoginName,
            "admin_auth_google_login",
            new { fromAfar, usedSecondFactor, mode = tx.Mode.ToString() },
            "Succeeded",
            new { userId = user.Id },
            cancellationToken).ConfigureAwait(false);

        return Results.Redirect(BuildSuccessRedirect(pathBase, tx.ReturnUrl));
    }

    private async Task<ExchangeAttemptResult> ExchangeAndVerifyDirectResultAsync(
        EffectiveGoogleSettings settings,
        AdminGoogleAuthStateStore.OAuthTransaction tx,
        string code,
        CancellationToken cancellationToken)
    {
        var (identity, failureReason) = await this.ExchangeAndVerifyDirectOidcAsync(settings, tx, code, cancellationToken).ConfigureAwait(false);
        return identity is null
            ? new ExchangeAttemptResult(null, failureReason ?? "direct_exchange_failed")
            : new ExchangeAttemptResult(new VerifiedExchangeOutcome(identity, null), null);
    }

    private async Task<string?> TryStartHubRelayAsync(
        EffectiveGoogleSettings settings,
        AdminGoogleAuthStateStore.OAuthTransaction tx,
        CancellationToken cancellationToken)
    {
        if (settings.HubOrigin is null)
        {
            return null;
        }

        try
        {
            var hostIdentity = this.ResolveHostMachineAndFolderContext();
            using var timeoutCts = CreateTimeoutCts(cancellationToken);
            var client = this._httpClientFactory.CreateClient(HttpClientName);
            using var req = new HttpRequestMessage(HttpMethod.Post, new Uri(settings.HubOrigin, "/api/admin-auth/start"))
            {
                Content = JsonContent.Create(new
                {
                    challenge = AdminGoogleAuthStateStore.ComputeBase64UrlSha256(tx.CodeVerifier),
                    nonceHash = tx.NonceHash,
                    callbackUrl = tx.CallbackUrl,
                    state = tx.State,
                    machine = hostIdentity.MachineId,
                    legacyMachine = string.IsNullOrWhiteSpace(hostIdentity.LegacyMachineId) ? null : hostIdentity.LegacyMachineId,
                    folder = string.IsNullOrWhiteSpace(hostIdentity.FolderCode) ? null : hostIdentity.FolderCode,
                    legacyFolder = string.IsNullOrWhiteSpace(hostIdentity.LegacyFolderCode) ? null : hostIdentity.LegacyFolderCode,
                }),
            };

            using var resp = await client.SendAsync(req, timeoutCts.Token).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
            {
                this._logger.LogWarning("Hub admin-auth start returned HTTP {StatusCode}.", (int)resp.StatusCode);
                return null;
            }

            using var doc = await resp.Content.ReadFromJsonAsync<JsonDocument>(timeoutCts.Token).ConfigureAwait(false);
            if (doc is null || !TryGetJsonString(doc.RootElement, "relayStartUrl", out var rawStartUrl))
            {
                return null;
            }

            return TryValidateSameOriginHubUrl(settings.HubOrigin, rawStartUrl, settings.AllowTestOverrides, out var safeStartUrl)
                ? safeStartUrl
                : null;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or OperationCanceledException or InvalidOperationException)
        {
            this._logger.LogWarning(ex, "Hub admin-auth relay start failed.");
            return null;
        }
    }

    private async Task<ExchangeAttemptResult> ExchangeAndVerifyHubRelayAsync(
        EffectiveGoogleSettings settings,
        AdminGoogleAuthStateStore.OAuthTransaction tx,
        string code,
        CancellationToken cancellationToken)
    {
        if (settings.HubOrigin is null)
        {
            return new ExchangeAttemptResult(null, "hub_origin_missing");
        }

        try
        {
            var hostIdentity = this.ResolveHostMachineAndFolderContext();
            using var timeoutCts = CreateTimeoutCts(cancellationToken);
            var client = this._httpClientFactory.CreateClient(HttpClientName);
            using var req = new HttpRequestMessage(HttpMethod.Post, new Uri(settings.HubOrigin, "/api/admin-auth/exchange"))
            {
                Content = JsonContent.Create(new
                {
                    code,
                    code_verifier = tx.CodeVerifier,
                    callbackUrl = tx.CallbackUrl,
                    machine = hostIdentity.MachineId,
                    legacyMachine = string.IsNullOrWhiteSpace(hostIdentity.LegacyMachineId) ? null : hostIdentity.LegacyMachineId,
                    folder = string.IsNullOrWhiteSpace(hostIdentity.FolderCode) ? null : hostIdentity.FolderCode,
                    legacyFolder = string.IsNullOrWhiteSpace(hostIdentity.LegacyFolderCode) ? null : hostIdentity.LegacyFolderCode,
                }),
            };

            using var resp = await client.SendAsync(req, timeoutCts.Token).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
            {
                this._logger.LogWarning("Hub admin-auth exchange returned HTTP {StatusCode}.", (int)resp.StatusCode);
                return new ExchangeAttemptResult(null, $"hub_http_error_{(int)resp.StatusCode}");
            }

            var rawBody = await resp.Content.ReadAsStringAsync(timeoutCts.Token).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(rawBody);
            var root = doc.RootElement;
            var assertionElem = root.TryGetProperty("assertion", out var nestedAssertion) && nestedAssertion.ValueKind == JsonValueKind.Object
                ? nestedAssertion
                : root;

            if (!TryGetJsonString(assertionElem, "payload", out var payloadB64)
                || !TryGetJsonString(assertionElem, "signature", out var signatureB64))
            {
                return new ExchangeAttemptResult(null, "hub_assertion_fields_missing");
            }

            var envelopeKeyId = TryGetJsonString(assertionElem, "keyId", out var kId) ? kId : null;
            var payloadBytes = DecodeFlexibleBase64(payloadB64);
            var signatureBytes = DecodeFlexibleBase64(signatureB64);
            if (signatureBytes.Length != Ed25519Verifier.SignatureSize)
            {
                return new ExchangeAttemptResult(null, "hub_signature_length_invalid");
            }

            using var claimsDoc = JsonDocument.Parse(payloadBytes);
            var claims = claimsDoc.RootElement;
            var claimsKeyId = TryGetJsonString(claims, "keyId", out var ckId) ? ckId : null;
            if (envelopeKeyId is not null && claimsKeyId is not null
                && !string.Equals(envelopeKeyId, claimsKeyId, StringComparison.OrdinalIgnoreCase))
            {
                return new ExchangeAttemptResult(null, "hub_key_id_mismatch");
            }

            var requiredKeyId = claimsKeyId ?? envelopeKeyId;
            var adminAuthKey = await this.ResolveHubAdminAuthKeyAsync(settings, requiredKeyId, timeoutCts.Token).ConfigureAwait(false);
            if (adminAuthKey is null)
            {
                return new ExchangeAttemptResult(null, "hub_admin_key_unavailable");
            }

            if (requiredKeyId is not null
                && !string.Equals(requiredKeyId, adminAuthKey.KeyId, StringComparison.OrdinalIgnoreCase))
            {
                return new ExchangeAttemptResult(null, "hub_key_id_mismatch");
            }

            // Hub admin-auth OIDC relay assertions require exact HNMO-ADMIN-AUTH-V1 domain-separated Ed25519 signatures.
            if (!Ed25519Verifier.VerifyDomainSeparatedPem(AdminAuthDomainPrefixBytes, payloadBytes, signatureBytes, adminAuthKey.PublicKeyPem))
            {
                return new ExchangeAttemptResult(null, "hub_signature_invalid");
            }

            if (!TryVerifyHubRelayClaims(claims, settings.HubOrigin, tx, hostIdentity, out var identity, out var claimFailureReason))
            {
                return new ExchangeAttemptResult(null, claimFailureReason);
            }

            if (!TryGetJsonString(claims, "jti", out var jti)
                || !TryGetUnixTimestamp(claims, "exp", out var expSec)
                || !this._stateStore.TryRecordJti(jti, DateTimeOffset.FromUnixTimeSeconds(expSec)))
            {
                return new ExchangeAttemptResult(null, "hub_jti_missing_or_replayed");
            }

            var accountToken = TryGetJsonString(root, "accountToken", out var tok) ? tok : null;
            var pendingHostLink = await this.TryVerifyReturnedHostLinkAsync(
                settings,
                root,
                accountToken,
                hostIdentity,
                timeoutCts.Token).ConfigureAwait(false);

            return new ExchangeAttemptResult(new VerifiedExchangeOutcome(identity!, pendingHostLink), null);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or FormatException or CryptographicException or OperationCanceledException)
        {
            this._logger.LogWarning(ex, "Hub admin-auth relay exchange failed.");
            return new ExchangeAttemptResult(null, $"hub_exchange_exception_{ex.GetType().Name}");
        }
    }

    private delegate bool TryValidateFetchedHubKeyDelegate(
        string? publicPem,
        string? expectedKeyId,
        string? purpose,
        string? algorithm,
        out byte[] pemBytes,
        out string? computedKeyId,
        out string reason);

    private Task<AdminGoogleAuthStateStore.CachedHubKey?> ResolveHubAdminAuthKeyAsync(
        EffectiveGoogleSettings settings,
        string? requiredKeyId,
        CancellationToken cancellationToken)
    {
        byte[]? explicitPem = null;
        if (settings.AllowTestOverrides && !string.IsNullOrWhiteSpace(settings.HubEd25519PublicKeyPem))
        {
            explicitPem = Encoding.UTF8.GetBytes(settings.HubEd25519PublicKeyPem.Trim() + "\n");
        }
        else if (!settings.AllowTestOverrides && IntegrityVerifier.LoadEmbeddedAdminAuthKeyPem() is { Length: > 0 } embeddedAdminPem)
        {
            explicitPem = embeddedAdminPem;
        }
#if DEBUG
        else if (!string.IsNullOrWhiteSpace(settings.HubEd25519PublicKeyPem))
        {
            explicitPem = Encoding.UTF8.GetBytes(settings.HubEd25519PublicKeyPem.Trim() + "\n");
        }
#endif

        if (explicitPem is { Length: > 0 })
        {
            if (IntegrityVerifier.IsAdminAuthKeyColliding(explicitPem))
            {
                return Task.FromResult<AdminGoogleAuthStateStore.CachedHubKey?>(null);
            }

            Span<byte> rawKey = stackalloc byte[Ed25519Verifier.PublicKeySize];
            if (!Ed25519Verifier.TryParsePemPublicKey(explicitPem, rawKey, out var computedId) || string.IsNullOrEmpty(computedId))
            {
                return Task.FromResult<AdminGoogleAuthStateStore.CachedHubKey?>(null);
            }

            if (!string.IsNullOrWhiteSpace(requiredKeyId)
                && !string.Equals(requiredKeyId.Trim(), computedId, StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult<AdminGoogleAuthStateStore.CachedHubKey?>(null);
            }

            return Task.FromResult<AdminGoogleAuthStateStore.CachedHubKey?>(
                new AdminGoogleAuthStateStore.CachedHubKey(computedId, explicitPem, "admin"));
        }

        if (settings.HubOrigin is null)
        {
            return Task.FromResult<AdminGoogleAuthStateStore.CachedHubKey?>(null);
        }

        if (!settings.AllowTestOverrides)
        {
#if !DEBUG
            // Release production paths strictly use the unconditionally embedded admin-auth-pub.pem.
            _ = requiredKeyId;
            _ = cancellationToken;
            return Task.FromResult<AdminGoogleAuthStateStore.CachedHubKey?>(null);
#endif
        }

        return this.FetchAndCacheHubPublicKeyAsync(
            settings.HubOrigin,
            "/api/admin-auth/public-key",
            "/api/hub-link/key",
            "admin",
            HostLinkVerifier.TryValidateFetchedAdminAuthPublicKey,
            requiredKeyId,
            cancellationToken);
    }

    private async Task<AdminGoogleAuthStateStore.PendingHostLinkReceipt?> TryVerifyReturnedHostLinkAsync(
        EffectiveGoogleSettings settings,
        JsonElement exchangeRoot,
        string? accountToken,
        HostMachineFolderContext hostIdentity,
        CancellationToken cancellationToken)
    {
        if (!exchangeRoot.TryGetProperty("hostLink", out var hostLinkObj)
            || hostLinkObj.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        if (!TryGetJsonString(hostLinkObj, "payload", out var payloadB64)
            || !TryGetJsonString(hostLinkObj, "signature", out var signatureB64))
        {
            return null;
        }

        var keyId = TryGetJsonString(hostLinkObj, "keyId", out var kId) ? kId : null;
        var resolvedKey = await this.ResolveHubLinkPublicKeyAsync(settings, keyId, cancellationToken).ConfigureAwait(false);
        if (resolvedKey is null)
        {
            this._logger.LogWarning("Unable to obtain dedicated hnmo-host-link public key; ignoring hostLink receipt.");
            return null;
        }

        var verification = settings.AllowTestOverrides && settings.VerifyHostLinkWithTestKey is { } testVerify
            ? testVerify(
                payloadB64,
                signatureB64,
                keyId,
                hostIdentity.MachineId,
                hostIdentity.LegacyMachineId,
                hostIdentity.FolderCode,
                DateTimeOffset.UtcNow,
                resolvedKey.KeyPemBytes)
            : HostLinkVerifier.Verify(
                payloadB64,
                signatureB64,
                keyId,
                hostIdentity.MachineId,
                hostIdentity.LegacyMachineId,
                hostIdentity.FolderCode,
                DateTimeOffset.UtcNow,
                overridePublicKeyPem: null);

        if (!verification.IsValid)
        {
            this._logger.LogWarning("Rejected hostLink receipt returned by Hub admin-auth exchange: {Status}", verification.Status);
            return null;
        }

        var overrideForCommit = settings.AllowTestOverrides ? resolvedKey.KeyPemBytes : null;

        return new AdminGoogleAuthStateStore.PendingHostLinkReceipt(
            payloadB64.Trim(),
            signatureB64.Trim(),
            keyId,
            accountToken,
            hostIdentity.MachineId,
            hostIdentity.LegacyMachineId,
            hostIdentity.FolderCode,
            overrideForCommit,
            null,
            hostIdentity.ExplicitStateFilePath,
            AllowTestOverrides: settings.AllowTestOverrides,
            SaveHostLinkWithTestKey: settings.SaveHostLinkWithTestKey);
    }

    private async Task<ResolvedHubLinkKey?> ResolveHubLinkPublicKeyAsync(
        EffectiveGoogleSettings settings,
        string? requiredKeyId,
        CancellationToken cancellationToken)
    {
        if (!settings.AllowTestOverrides)
        {
#if !DEBUG
            // Release production paths strictly verify against the unconditionally embedded hub-link-pub.pem.
            _ = requiredKeyId;
            _ = cancellationToken;
            var embeddedProd = IntegrityVerifier.LoadEmbeddedHubLinkKeyPem();
            return embeddedProd is { Length: > 0 } && !IntegrityVerifier.IsHubLinkKeyColliding(embeddedProd)
                ? new ResolvedHubLinkKey(embeddedProd, null)
                : null;
#endif
        }

        if (!string.IsNullOrWhiteSpace(settings.HubLinkEd25519PublicKeyPem))
        {
            var overrideBytes = Encoding.UTF8.GetBytes(settings.HubLinkEd25519PublicKeyPem.Trim() + "\n");
            return IntegrityVerifier.IsHubLinkKeyColliding(overrideBytes) ? null : new ResolvedHubLinkKey(overrideBytes, null);
        }

        if (settings.AllowTestOverrides && settings.HubOrigin is not null)
        {
            var fetched = await this.FetchAndCacheHubPublicKeyAsync(
                settings.HubOrigin,
                "/api/hub-link/key",
                "/api/admin-auth/public-key",
                "hnmo-host-link",
                HostLinkVerifier.TryValidateFetchedPublicKey,
                requiredKeyId,
                cancellationToken).ConfigureAwait(false);
            return fetched is null ? null : new ResolvedHubLinkKey(fetched.PublicKeyPem, null);
        }

        if (IntegrityVerifier.LoadEmbeddedHubLinkKeyPem() is { Length: > 0 } embedded)
        {
            return IntegrityVerifier.IsHubLinkKeyColliding(embedded) ? null : new ResolvedHubLinkKey(embedded, null);
        }

        return null;
    }

    private async Task<AdminGoogleAuthStateStore.CachedHubKey?> FetchAndCacheHubPublicKeyAsync(
        Uri hubOrigin,
        string endpointPath,
        string otherEndpointPath,
        string expectedPurpose,
        TryValidateFetchedHubKeyDelegate validateKey,
        string? requiredKeyId,
        CancellationToken cancellationToken)
    {
        if (hubOrigin.Scheme != Uri.UriSchemeHttps)
        {
            return null;
        }

        var endpoint = new Uri(hubOrigin, endpointPath).ToString();
        var cached = this._stateStore.TryGetCachedHubKey(endpoint, requiredKeyId, out var shouldRefresh);
        if (cached is not null)
        {
            return cached;
        }

        if (!shouldRefresh)
        {
            return null;
        }

        var client = this._httpClientFactory.CreateClient(HttpClientName);
        using var req = new HttpRequestMessage(HttpMethod.Get, endpoint);
        req.Headers.CacheControl = new CacheControlHeaderValue { NoStore = true };
        using var resp = await client.SendAsync(req, cancellationToken).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode)
        {
            return null;
        }

        using var keyDoc = await resp.Content.ReadFromJsonAsync<JsonDocument>(cancellationToken).ConfigureAwait(false);
        if (keyDoc is null)
        {
            return null;
        }

        var keyRoot = keyDoc.RootElement;
        var publicPem = TryGetJsonString(keyRoot, "publicPem", out var p) ? p : null;
        var fetchedKeyId = TryGetJsonString(keyRoot, "keyId", out var fid) ? fid : null;
        var purpose = TryGetJsonString(keyRoot, "purpose", out var purp) ? purp : null;
        var algorithm = TryGetJsonString(keyRoot, "algorithm", out var alg) ? alg : null;

        if (!validateKey(
                publicPem,
                fetchedKeyId,
                purpose,
                algorithm,
                out var pemBytes,
                out var computedKeyId,
                out var reason)
            || string.IsNullOrEmpty(computedKeyId))
        {
            this._logger.LogWarning("Rejected Hub {ExpectedPurpose} public key: {Reason}", expectedPurpose, reason);
            return null;
        }

        var otherEndpoint = new Uri(hubOrigin, otherEndpointPath).ToString();
        if (this._stateStore.IsCachedUnderOtherEndpoint(otherEndpoint, computedKeyId, pemBytes))
        {
            this._logger.LogWarning("Rejected Hub {ExpectedPurpose} public key because it collides with {OtherEndpoint}.", expectedPurpose, otherEndpointPath);
            return null;
        }

        var entry = new AdminGoogleAuthStateStore.CachedHubKey(computedKeyId, pemBytes, expectedPurpose);
        this._stateStore.StoreHubKey(endpoint, entry, triggeredByUnknownKeyId: !string.IsNullOrWhiteSpace(requiredKeyId));
        if (!string.IsNullOrWhiteSpace(requiredKeyId)
            && !string.Equals(requiredKeyId.Trim(), computedKeyId, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return entry;
    }

    private static bool TryVerifyHubRelayClaims(
        JsonElement claims,
        Uri canonicalHubOrigin,
        AdminGoogleAuthStateStore.OAuthTransaction tx,
        HostMachineFolderContext hostIdentity,
        out VerifiedExternalIdentity? identity,
        out string failureReason)
    {
        identity = null;
        failureReason = string.Empty;

        if (!TryGetJsonString(claims, "typ", out var typ) || !string.Equals(typ, "hnmo-admin-oidc-v1", StringComparison.Ordinal))
        {
            failureReason = "hub_claim_typ_invalid";
            return false;
        }

        if (!TryGetJsonString(claims, "purpose", out var purpose) || !string.Equals(purpose, "admin", StringComparison.Ordinal))
        {
            failureReason = "hub_claim_purpose_invalid";
            return false;
        }

        if (!TryGetJsonString(claims, "provider", out var provider) || !string.Equals(provider, ExternalLoginProviders.Google, StringComparison.OrdinalIgnoreCase))
        {
            failureReason = "hub_claim_provider_invalid";
            return false;
        }

        if (!TryGetJsonString(claims, "iss", out var issuer) || !MatchesCanonicalHubIssuer(issuer, canonicalHubOrigin))
        {
            failureReason = "hub_claim_iss_mismatch";
            return false;
        }

        if (!TryGetJsonString(claims, "aud", out var aud) || !FixedTimeEqualsUtf8(aud, tx.CallbackUrl))
        {
            failureReason = "hub_claim_aud_mismatch";
            return false;
        }

        var hasValidNonceHash = TryGetJsonString(claims, "nonceHash", out var nonceHash) && FixedTimeEqualsUtf8(nonceHash, tx.NonceHash);
        var hasValidRawNonce = TryGetJsonString(claims, "nonce", out var rawNonce) && FixedTimeEqualsUtf8(rawNonce, tx.Nonce);
        if (!hasValidNonceHash && !hasValidRawNonce)
        {
            failureReason = "hub_claim_nonce_mismatch";
            return false;
        }

        if (TryGetJsonString(claims, "nonce", out var explicitNonce) && !FixedTimeEqualsUtf8(explicitNonce, tx.Nonce))
        {
            failureReason = "hub_claim_nonce_mismatch";
            return false;
        }

        if (!TryGetUnixTimestamp(claims, "exp", out var expSec))
        {
            failureReason = "hub_claim_exp_missing";
            return false;
        }

        var nowSec = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        if (nowSec > expSec + (long)ClockSkewTolerance.TotalSeconds)
        {
            failureReason = "hub_claim_expired";
            return false;
        }

        if (TryGetUnixTimestamp(claims, "iat", out var iatSec)
            && iatSec > nowSec + (long)ClockSkewTolerance.TotalSeconds)
        {
            failureReason = "hub_claim_iat_future";
            return false;
        }

        if (TryGetUnixTimestamp(claims, "nbf", out var nbfSec)
            && nbfSec > nowSec + (long)ClockSkewTolerance.TotalSeconds)
        {
            failureReason = "hub_claim_nbf_future";
            return false;
        }

        if (!claims.TryGetProperty("emailVerified", out var verifiedProp)
            || verifiedProp.ValueKind != JsonValueKind.True)
        {
            failureReason = "hub_claim_email_unverified";
            return false;
        }

        if (TryGetJsonString(claims, "machine", out var claimMachine)
            && !string.Equals(claimMachine, hostIdentity.MachineId, StringComparison.OrdinalIgnoreCase)
            && (string.IsNullOrEmpty(hostIdentity.LegacyMachineId)
                || !string.Equals(claimMachine, hostIdentity.LegacyMachineId, StringComparison.OrdinalIgnoreCase)))
        {
            failureReason = "hub_claim_machine_mismatch";
            return false;
        }

        if (TryGetJsonString(claims, "folder", out var claimFolder)
            && !string.IsNullOrEmpty(hostIdentity.FolderCode)
            && !string.Equals(claimFolder, hostIdentity.FolderCode, StringComparison.OrdinalIgnoreCase)
            && (string.IsNullOrEmpty(hostIdentity.LegacyFolderCode)
                || !string.Equals(claimFolder, hostIdentity.LegacyFolderCode, StringComparison.OrdinalIgnoreCase)))
        {
            failureReason = "hub_claim_folder_mismatch";
            return false;
        }

        if (!TryGetJsonString(claims, "sub", out var subject) || !TryGetJsonString(claims, "email", out var email))
        {
            failureReason = "hub_claim_identity_missing";
            return false;
        }

        identity = new VerifiedExternalIdentity(subject, email);
        return true;
    }

    internal static void TryPersistPendingHostLink(AdminGoogleAuthStateStore.PendingHostLinkReceipt receipt, ILogger? logger = null)
    {
        if (GrandfatherSealStore.DisableForDemo)
        {
            logger?.LogDebug("Host-link receipt persistence skipped in demo mode.");
            return;
        }

        try
        {
            HostLinkValidationResult result;
            if (receipt.AllowTestOverrides && receipt.SaveHostLinkWithTestKey is { } testSave)
            {
                result = testSave(receipt);
            }
            else if (!string.IsNullOrWhiteSpace(DeveloperHub.StateFile) || string.IsNullOrWhiteSpace(receipt.TargetStateFilePath))
            {
                result = DeveloperHub.TrySaveHostAccountLink(
                    receipt.PayloadBase64,
                    receipt.SignatureBase64,
                    receipt.KeyId,
                    receipt.AccountToken,
                    receipt.MachineId,
                    receipt.FolderCode,
                    DateTimeOffset.UtcNow,
                    overridePublicKeyPem: null,
                    pinnedPublicKeyPem: null);
            }
            else
            {
                HostAccountLinkStore.TrySaveVerifiedLink(
                    receipt.TargetStateFilePath,
                    receipt.PayloadBase64,
                    receipt.SignatureBase64,
                    receipt.KeyId,
                    receipt.AccountToken,
                    receipt.MachineId,
                    receipt.LegacyMachineId,
                    receipt.FolderCode,
                    DateTimeOffset.UtcNow,
                    overridePublicKeyPem: null,
                    out result,
                    pinnedPublicKeyPem: null);
            }

            if (!result.IsValid)
            {
                logger?.LogWarning("Host-link receipt persistence skipped or rejected: {Status}", result.Status);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or CryptographicException)
        {
            logger?.LogWarning(ex, "Failed to persist Hub host-link receipt.");
        }
    }

    private HostMachineFolderContext ResolveHostMachineAndFolderContext()
    {
        var machineId = FirstNonEmpty(DeveloperHub.MachineId, HostMachineIdentity.MachineId) ?? HostMachineIdentity.LegacyMachineId;
        var legacyMachineId = FirstNonEmpty(DeveloperHub.LegacyMachineId, HostMachineIdentity.LegacyMachineId);

        string? explicitStateFilePath = null;
        string? saveDir = null;
        if (!string.IsNullOrWhiteSpace(DeveloperHub.StateFile))
        {
            saveDir = Path.GetDirectoryName(DeveloperHub.StateFile);
        }
        else if (!GrandfatherSealStore.DisableForDemo
                 && this._hostSettingsService is { SettingsFilePath: { Length: > 0 } settingsPath }
                 && Path.IsPathRooted(settingsPath))
        {
            saveDir = Path.GetDirectoryName(settingsPath);
            if (!string.IsNullOrEmpty(saveDir))
            {
                explicitStateFilePath = Path.Combine(saveDir, HubFolderLimits.StateFileName);
            }
        }
        else if (!GrandfatherSealStore.DisableForDemo)
        {
            saveDir = HnmoSaveFolder.Default.Directory;
        }

        var folderCode = FirstNonEmpty(DeveloperHub.FolderCode);
        var legacyFolderCode = FirstNonEmpty(DeveloperHub.LegacyFolderCode);
        if (string.IsNullOrEmpty(folderCode) && !string.IsNullOrEmpty(saveDir))
        {
            if (FolderIdentity.TryReadCodesForSaveDirectory(saveDir) is { } codes)
            {
                folderCode = codes.Code;
                legacyFolderCode ??= codes.LegacyCode;
            }
        }

        return new HostMachineFolderContext(machineId, legacyMachineId, folderCode, legacyFolderCode, explicitStateFilePath);
    }

    private static bool IsEligibleHostLinkAdmin(AdminUser user, HostSettings? hostSettings)
    {
        if (user.IsDisabled || BootstrapAdminUserProvider.IsBootstrapUser(user))
        {
            return false;
        }

        var isAdministrator = user.Roles
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Any(r => string.Equals(r, AdminRoles.Administrator, StringComparison.OrdinalIgnoreCase));
        if (!isAdministrator)
        {
            return false;
        }

        if (hostSettings is not null
            && Guid.TryParse(hostSettings.HostAdminUserId, out var pinnedHostId)
            && pinnedHostId != Guid.Empty)
        {
            return user.Id == pinnedHostId;
        }

        return true;
    }

    private static bool TryParseSafeHubOrigin(string? rawHubUrl, bool allowNonProductionOrigins, out Uri? origin)
    {
        origin = null;
        if (string.IsNullOrWhiteSpace(rawHubUrl)
            || rawHubUrl.Trim().Equals("off", StringComparison.OrdinalIgnoreCase)
            || rawHubUrl.Trim().Equals("none", StringComparison.OrdinalIgnoreCase)
            || !Uri.TryCreate(rawHubUrl.Trim(), UriKind.Absolute, out var parsed)
            || !string.IsNullOrEmpty(parsed.UserInfo))
        {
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
                return true;
            }

            return false;
#endif
        }

        if (parsed.Scheme == Uri.UriSchemeHttps || (parsed.Scheme == Uri.UriSchemeHttp && parsed.IsLoopback))
        {
            origin = new Uri(parsed.GetLeftPart(UriPartial.Authority), UriKind.Absolute);
            return true;
        }

        return false;
    }

    private static bool TryValidateSameOriginHubUrl(Uri hubOrigin, string rawUrl, bool allowNonProductionOrigins, out string? safeUrl)
    {
        safeUrl = null;
        if (rawUrl.StartsWith("//", StringComparison.Ordinal)
            || !Uri.TryCreate(rawUrl, UriKind.RelativeOrAbsolute, out var parsed))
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

        if (resolved.Scheme != Uri.UriSchemeHttps && !(resolved.Scheme == Uri.UriSchemeHttp && hubOrigin.IsLoopback))
        {
            return false;
        }

        if (!string.Equals(resolved.GetLeftPart(UriPartial.Authority), hubOrigin.GetLeftPart(UriPartial.Authority), StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        safeUrl = resolved.ToString();
        return true;
    }

    private static bool MatchesCanonicalHubIssuer(string issuer, Uri canonicalHubOrigin)
    {
        if (!Uri.TryCreate(issuer.Trim(), UriKind.Absolute, out var parsed)
            || !string.IsNullOrEmpty(parsed.UserInfo))
        {
            return false;
        }

        var issuerPath = parsed.AbsolutePath;
        if (issuerPath.Length > 0 && issuerPath != "/")
        {
            return false;
        }

        return string.Equals(parsed.GetLeftPart(UriPartial.Authority), canonicalHubOrigin.GetLeftPart(UriPartial.Authority), StringComparison.OrdinalIgnoreCase);
    }

    private static byte[] DecodeFlexibleBase64(string input)
    {
        var trimmed = input.Trim();
        if (trimmed.Contains('-', StringComparison.Ordinal) || trimmed.Contains('_', StringComparison.Ordinal))
        {
            return DecodeBase64Url(trimmed);
        }

        return Convert.FromBase64String(trimmed);
    }

    private async Task<(VerifiedExternalIdentity? Identity, string? FailureReason)> ExchangeAndVerifyDirectOidcAsync(
        EffectiveGoogleSettings settings,
        AdminGoogleAuthStateStore.OAuthTransaction tx,
        string code,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(settings.DirectClientId) || string.IsNullOrEmpty(settings.DirectClientSecret))
        {
            return (null, "direct_credentials_missing");
        }

        try
        {
            using var timeoutCts = CreateTimeoutCts(cancellationToken);
            var client = this._httpClientFactory.CreateClient(HttpClientName);
            using var formContent = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "authorization_code",
                ["code"] = code,
                ["code_verifier"] = tx.CodeVerifier,
                ["redirect_uri"] = tx.CallbackUrl,
                ["client_id"] = settings.DirectClientId,
                ["client_secret"] = settings.DirectClientSecret,
            });

            using var tokenResponse = await client.PostAsync(settings.DirectTokenEndpoint, formContent, timeoutCts.Token).ConfigureAwait(false);
            if (!tokenResponse.IsSuccessStatusCode)
            {
                return (null, $"direct_token_http_error_{(int)tokenResponse.StatusCode}");
            }

            using var tokenDoc = await tokenResponse.Content.ReadFromJsonAsync<JsonDocument>(timeoutCts.Token).ConfigureAwait(false);
            if (tokenDoc is null || !TryGetJsonString(tokenDoc.RootElement, "id_token", out var idToken))
            {
                return (null, "direct_id_token_missing");
            }

            return await this.VerifyDirectIdTokenAsync(settings, tx, idToken, timeoutCts.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or FormatException or CryptographicException or OperationCanceledException)
        {
            this._logger.LogWarning(ex, "Direct Google OIDC token exchange failed.");
            return (null, $"direct_exchange_exception_{ex.GetType().Name}");
        }
    }

    private async Task<(VerifiedExternalIdentity? Identity, string? FailureReason)> VerifyDirectIdTokenAsync(
        EffectiveGoogleSettings settings,
        AdminGoogleAuthStateStore.OAuthTransaction tx,
        string idToken,
        CancellationToken cancellationToken)
    {
        var parts = idToken.Split('.');
        if (parts.Length != 3 || string.IsNullOrEmpty(parts[0]) || string.IsNullOrEmpty(parts[1]) || string.IsNullOrEmpty(parts[2]))
        {
            return (null, "direct_jwt_format_invalid");
        }

        using var headerDoc = JsonDocument.Parse(DecodeBase64Url(parts[0]));
        if (!TryGetJsonString(headerDoc.RootElement, "alg", out var alg)
            || (alg != "RS256" && alg != "ES256")
            || !TryGetJsonString(headerDoc.RootElement, "kid", out var kid))
        {
            return (null, "direct_jwt_header_invalid");
        }

        var key = await this.ResolveJwksKeyAsync(settings.DirectJwksEndpoint, kid, cancellationToken).ConfigureAwait(false);
        if (key is null)
        {
            return (null, "direct_jwks_key_unavailable");
        }

        if (!VerifyJwtSignature($"{parts[0]}.{parts[1]}", parts[2], alg, key))
        {
            return (null, "direct_jwt_signature_invalid");
        }

        using var claimsDoc = JsonDocument.Parse(DecodeBase64Url(parts[1]));
        var root = claimsDoc.RootElement;

        if (!TryGetJsonString(root, "iss", out var iss) || !IsGoogleIssuer(iss))
        {
            return (null, "direct_claim_iss_invalid");
        }

        if (!TryGetJsonString(root, "aud", out var aud)
            || !FixedTimeEqualsUtf8(aud, settings.DirectClientId))
        {
            return (null, "direct_claim_aud_mismatch");
        }

        if (!TryGetUnixTimestamp(root, "exp", out var expSec))
        {
            return (null, "direct_claim_exp_missing");
        }

        var nowSec = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        if (nowSec > expSec + (long)ClockSkewTolerance.TotalSeconds)
        {
            return (null, "direct_claim_expired");
        }

        if (TryGetUnixTimestamp(root, "iat", out var iatSec)
            && iatSec > nowSec + (long)ClockSkewTolerance.TotalSeconds)
        {
            return (null, "direct_claim_iat_future");
        }

        if (TryGetUnixTimestamp(root, "nbf", out var nbfSec)
            && nbfSec > nowSec + (long)ClockSkewTolerance.TotalSeconds)
        {
            return (null, "direct_claim_nbf_future");
        }

        if (!TryGetJsonString(root, "nonce", out var nonce) || !FixedTimeEqualsUtf8(nonce, tx.Nonce))
        {
            return (null, "direct_claim_nonce_mismatch");
        }

        if (!root.TryGetProperty("email_verified", out var verifiedProp)
            || verifiedProp.ValueKind != JsonValueKind.True)
        {
            return (null, "direct_claim_email_unverified");
        }

        if (TryGetJsonString(root, "jti", out var jti)
            && !this._stateStore.TryRecordJti(jti, DateTimeOffset.FromUnixTimeSeconds(expSec)))
        {
            return (null, "direct_jti_replayed");
        }

        if (!TryGetJsonString(root, "sub", out var subject)
            || !TryGetJsonString(root, "email", out var email))
        {
            return (null, "direct_claim_identity_missing");
        }

        return (new VerifiedExternalIdentity(subject, email), null);
    }

    private async Task<AsymmetricAlgorithm?> ResolveJwksKeyAsync(string jwksEndpoint, string kid, CancellationToken cancellationToken)
    {
        var cached = this._stateStore.TryGetCachedJwks(jwksEndpoint, kid, out var shouldRefresh);
        if (cached is not null && cached.TryGetValue(kid, out var found))
        {
            return found;
        }

        if (!shouldRefresh)
        {
            return null;
        }

        var client = this._httpClientFactory.CreateClient(HttpClientName);
        using var response = await client.GetAsync(jwksEndpoint, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            return null;
        }

        var json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        var parsed = ParseJwks(json);
        this._stateStore.StoreJwks(jwksEndpoint, parsed, triggeredByUnknownKid: true);
        return parsed.TryGetValue(kid, out var refreshedKey) ? refreshedKey : null;
    }

    private EffectiveGoogleSettings ResolveEffectiveSettings()
    {
        var googleOptions = this._options.Value.Google;
        var hostSettings = this.LoadHostSettingsSafely();

        var configuredMode = googleOptions.Mode;
        if (hostSettings is not null && !string.IsNullOrWhiteSpace(hostSettings.AdminGoogleSignInMode))
        {
            configuredMode = TryParseMode(hostSettings.AdminGoogleSignInMode, out var parsedMode)
                ? parsedMode
                : AdminGoogleSignInMode.Disabled;
        }

        var allowTestOverrides = googleOptions.AllowTestOverrides;
#if DEBUG
        var hubBaseUrl = FirstNonEmpty(googleOptions.HubBaseUrlOverride, DeveloperHubAddress.Url);
        var hubAdminKeyPem = googleOptions.HubEd25519PublicKeyPem;
        var hubLinkKeyPem = googleOptions.HubLinkEd25519PublicKeyPem;
#else
        var hubBaseUrl = allowTestOverrides
            ? FirstNonEmpty(googleOptions.HubBaseUrlOverride, DeveloperHubAddress.Url)
            : DeveloperHubAddress.Url;
        var hubAdminKeyPem = allowTestOverrides ? googleOptions.HubEd25519PublicKeyPem : null;
        var hubLinkKeyPem = allowTestOverrides ? googleOptions.HubLinkEd25519PublicKeyPem : null;
#endif
        var hasHubRelay = TryParseSafeHubOrigin(hubBaseUrl, allowTestOverrides, out var canonicalHubOrigin);

        var clientId = FirstNonEmpty(hostSettings?.AdminGoogleClientId, googleOptions.ClientId);
        var clientSecret = FirstNonEmpty(
            this.TryUnprotect(hostSettings?.AdminGoogleProtectedClientSecret),
            googleOptions.ClientSecret,
            this.TryUnprotect(googleOptions.ProtectedClientSecret));

        var hasDirectCredentials = !string.IsNullOrEmpty(clientId) && !string.IsNullOrEmpty(clientSecret);
        var activeMode = configuredMode switch
        {
            AdminGoogleSignInMode.Disabled => AdminGoogleSignInMode.Disabled,
            AdminGoogleSignInMode.HubRelay => hasHubRelay ? AdminGoogleSignInMode.HubRelay : AdminGoogleSignInMode.Disabled,
            AdminGoogleSignInMode.Direct => hasDirectCredentials ? AdminGoogleSignInMode.Direct : AdminGoogleSignInMode.Disabled,
            AdminGoogleSignInMode.Auto => hasHubRelay
                ? AdminGoogleSignInMode.HubRelay
                : (hasDirectCredentials ? AdminGoogleSignInMode.Direct : AdminGoogleSignInMode.Disabled),
            _ => AdminGoogleSignInMode.Disabled,
        };

        var allowedOrigins = new List<string>();
        if (!string.IsNullOrWhiteSpace(googleOptions.AllowedPublicOrigin))
        {
            allowedOrigins.Add(googleOptions.AllowedPublicOrigin);
        }

        allowedOrigins.AddRange(googleOptions.AllowedOrigins);
        if (!string.IsNullOrWhiteSpace(hostSettings?.AdminGoogleAllowedOrigin))
        {
            allowedOrigins.Add(hostSettings.AdminGoogleAllowedOrigin);
        }

        return new EffectiveGoogleSettings(
            activeMode,
            canonicalHubOrigin,
            hubAdminKeyPem,
            hubLinkKeyPem,
            allowTestOverrides,
            allowTestOverrides ? googleOptions.VerifyHostLinkWithTestKey : null,
            allowTestOverrides ? googleOptions.SaveHostLinkWithTestKey : null,
            clientId ?? string.Empty,
            clientSecret ?? string.Empty,
            allowedOrigins,
            hostSettings?.PublicAddress,
            hostSettings?.OpenBrowserUrl,
            hostSettings?.WebPort ?? 8080,
            googleOptions.DirectAuthorizeEndpoint,
            googleOptions.DirectTokenEndpoint,
            googleOptions.DirectJwksEndpoint);
    }

    private HostSettings? LoadHostSettingsSafely()
    {
        if (this._hostSettingsService is HostSettingsService svc)
        {
            return File.Exists(svc.SettingsFilePath) ? HostSettingsStore.TryLoad(svc.SettingsFilePath) : null;
        }

        if (this._hostSettingsService is not null)
        {
            return this._hostSettingsService.Load();
        }

        var defaultPath = HostSettingsStore.ResolveDefaultPath(AppContext.BaseDirectory);
        return File.Exists(defaultPath) ? HostSettingsStore.TryLoad(defaultPath) : null;
    }

    private string? TryUnprotect(string? protectedValue)
    {
        if (string.IsNullOrWhiteSpace(protectedValue))
        {
            return null;
        }

        try
        {
            return this._secretProtector.Unprotect(protectedValue);
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException)
        {
            return null;
        }
    }

    private async Task WriteAuditAsync(
        string principalId,
        string principalName,
        string operation,
        object arguments,
        string outcome,
        object result,
        CancellationToken cancellationToken)
    {
        if (this._auditRepository is null)
        {
            return;
        }

        try
        {
            var id = Guid.NewGuid();
            var entry = new AdminAuditEntry
            {
                Id = id,
                StartedAt = DateTime.UtcNow,
                PrincipalId = principalId,
                PrincipalName = principalName,
                Frontend = ExpectedAuditFrontend,
                Operation = operation,
                ArgumentsJson = JsonSerializer.Serialize(arguments),
                Outcome = "Pending",
            };
            await this._auditRepository.AddAsync(entry, cancellationToken).ConfigureAwait(false);
            await this._auditRepository.CompleteAsync(id, outcome, JsonSerializer.Serialize(result), cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            this._logger.LogWarning(ex, "Failed to persist Google auth audit entry for {Operation}.", operation);
        }
    }

    private sealed record VerifiedExternalIdentity(string Subject, string Email);

    private sealed record ResolvedHubLinkKey(byte[] KeyPemBytes, string? PinnedPublicKeyPem);

    private sealed record VerifiedExchangeOutcome(
        VerifiedExternalIdentity Identity,
        AdminGoogleAuthStateStore.PendingHostLinkReceipt? PendingHostLink);

    private sealed record ExchangeAttemptResult(
        VerifiedExchangeOutcome? Outcome,
        string? FailureReason);

    private sealed record HostMachineFolderContext(
        string MachineId,
        string? LegacyMachineId,
        string? FolderCode,
        string? LegacyFolderCode,
        string? ExplicitStateFilePath);

    private sealed record EffectiveGoogleSettings(
        AdminGoogleSignInMode ActiveMode,
        Uri? HubOrigin,
        string? HubEd25519PublicKeyPem,
        string? HubLinkEd25519PublicKeyPem,
        bool AllowTestOverrides,
        Func<string?, string?, string?, string?, string?, string?, DateTimeOffset, byte[]?, HostLinkValidationResult>? VerifyHostLinkWithTestKey,
        Func<AdminGoogleAuthStateStore.PendingHostLinkReceipt, HostLinkValidationResult>? SaveHostLinkWithTestKey,
        string DirectClientId,
        string DirectClientSecret,
        IReadOnlyList<string> AllowedOrigins,
        string? PublicAddress,
        string? OpenBrowserUrl,
        int WebPort,
        string DirectAuthorizeEndpoint,
        string DirectTokenEndpoint,
        string DirectJwksEndpoint);
}
