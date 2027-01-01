// <copyright file="AdminLoginService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Auth;

using System.Security.Claims;
using HNMO.Persistence.AdminAuth;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;

    /// <summary>
    /// Validates the credentials of an admin panel user.
/// </summary>
/// <remarks>
/// This service runs inside the blazor circuit, so the whole login - including the second factor -
/// happens without leaving the page. Only when everything checked out, a sign in ticket is issued
/// which the browser exchanges for the authentication cookie.
/// </remarks>
public class AdminLoginService
{
    private readonly UserManager<AdminUser> _userManager;
    private readonly AdminUserStore _userStore;
    private readonly SignInTicketService _ticketService;
    private readonly ILogger<AdminLoginService> _logger;

    private readonly TrustedBrowserService? _trustedBrowsers;
    private readonly IAdminRbacService? _rbacService;
    private readonly AdminGoogleAuthStateStore? _googleStateStore;
    private readonly IAdminUserExternalLoginRepository? _externalLogins;
    private readonly IAdminAuditRepository? _auditRepository;

    private AdminUser? _pendingTwoFactorUser;
    private bool _pendingIsPersistent;

    /// <summary>
    /// Initializes a new instance of the <see cref="AdminLoginService"/> class.
    /// </summary>
    /// <param name="userManager">The user manager.</param>
    /// <param name="userStore">The user store, which consumes authenticator time steps atomically.</param>
    /// <param name="ticketService">The sign in ticket service.</param>
    /// <param name="logger">The logger.</param>
    /// <param name="trustedBrowsers">The trusted browsers (none: the code is always asked).</param>
    /// <param name="rbacService">Optional RBAC service for DB-backed permissions.</param>
    /// <param name="googleStateStore">Optional Google OAuth state store for external 2FA step-up completion.</param>
    /// <param name="externalLogins">Optional external login repository.</param>
    /// <param name="auditRepository">Optional admin audit repository.</param>
    public AdminLoginService(
        UserManager<AdminUser> userManager,
        AdminUserStore userStore,
        SignInTicketService ticketService,
        ILogger<AdminLoginService> logger,
        TrustedBrowserService? trustedBrowsers = null,
        IAdminRbacService? rbacService = null,
        AdminGoogleAuthStateStore? googleStateStore = null,
        IAdminUserExternalLoginRepository? externalLogins = null,
        IAdminAuditRepository? auditRepository = null)
    {
        this._trustedBrowsers = trustedBrowsers;
        this._rbacService = rbacService;
        this._googleStateStore = googleStateStore;
        this._externalLogins = externalLogins;
        this._auditRepository = auditRepository;
        this._userManager = userManager;
        this._userStore = userStore;
        this._ticketService = ticketService;
        this._logger = logger;
    }

    /// <summary>Gets the login name of the user which has to provide its second factor now.</summary>
    public string? PendingTwoFactorLoginName => this._pendingTwoFactorUser?.LoginName;

    /// <summary>
    /// Returns <see langword="true"/> only when <paramref name="principal"/> proved a password in this session
    /// within the last 10 minutes (a persistent Remember-Me cookie alone or Google-only sign-in is not proof).
    /// </summary>
    public static bool HasRecentPasswordProof(ClaimsPrincipal? principal, DateTimeOffset? nowUtc = null)
    {
        if (principal?.Identity?.IsAuthenticated is not true)
        {
            return false;
        }

        if (principal.HasClaim(AdminAuthenticationDefaults.AuthenticationMethodClaimType, AdminAuthenticationDefaults.GoogleAuthenticationMethod))
        {
            return false;
        }

        var raw = principal.FindFirstValue(AdminAuthenticationDefaults.PasswordVerifiedAtClaimType);
        if (!long.TryParse(raw, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var unixSeconds))
        {
            return false;
        }

        var verifiedAt = DateTimeOffset.FromUnixTimeSeconds(unixSeconds);
        var now = nowUtc ?? DateTimeOffset.UtcNow;
        var elapsed = now - verifiedAt;
        return elapsed >= TimeSpan.FromSeconds(-5) && elapsed <= TimeSpan.FromMinutes(10);
    }

    /// <summary>
    /// Builds the claims which describe the specified authenticated user.
    /// </summary>
    /// <param name="user">The user.</param>
    /// <param name="usedSecondFactor">If set to <c>true</c>, the user authenticated with a second factor.</param>
    /// <param name="rbacState">Optional DB-resolved RBAC roles and permissions.</param>
    /// <param name="usedGoogle">Whether Google OAuth was used to authenticate the primary factor.</param>
    /// <returns>The claims of the user.</returns>
    public static IReadOnlyList<Claim> CreateClaims(AdminUser user, bool usedSecondFactor, EffectiveRbacState? rbacState = null, bool usedGoogle = false)
    {
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new(ClaimTypes.Name, user.LoginName),
            new(AdminAuthenticationDefaults.SecurityStampClaimType, user.SecurityStamp),
        };
        if (usedSecondFactor)
        {
            claims.Add(new(AdminAuthenticationDefaults.AuthenticationMethodClaimType, AdminAuthenticationDefaults.MultiFactorAuthenticationMethod));
            if (usedGoogle)
            {
                claims.Add(new(AdminAuthenticationDefaults.AuthenticationMethodClaimType, AdminAuthenticationDefaults.GoogleAuthenticationMethod));
            }
        }
        else if (usedGoogle)
        {
            claims.Add(new(AdminAuthenticationDefaults.AuthenticationMethodClaimType, AdminAuthenticationDefaults.GoogleAuthenticationMethod));
        }
        else
        {
            claims.Add(new(AdminAuthenticationDefaults.AuthenticationMethodClaimType, AdminAuthenticationDefaults.PasswordAuthenticationMethod));
        }

        if (!usedGoogle)
        {
            claims.Add(new(
                AdminAuthenticationDefaults.PasswordVerifiedAtClaimType,
                DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString(System.Globalization.CultureInfo.InvariantCulture)));
        }

        var effectiveRoles = new HashSet<string>(
            rbacState?.Roles ?? (user.Roles ?? string.Empty)
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .SelectMany(AdminRoles.GetEffectiveRoles),
            StringComparer.OrdinalIgnoreCase);
        var permissions = rbacState?.Permissions ?? AdminPermissionRegistry.FromCsvRoles(user.Roles);
        if (AdminPermissionRegistry.HasPermission(permissions, AdminPermissionRegistry.CashShop, AdminPermissionLevel.Change))
        {
            effectiveRoles.Add(AdminRoles.CashShop);
        }

        if (AdminPermissionRegistry.HasPermission(permissions, AdminPermissionRegistry.Server, AdminPermissionLevel.Change)
            && AdminPermissionRegistry.HasPermission(permissions, AdminPermissionRegistry.Players, AdminPermissionLevel.Change))
        {
            effectiveRoles.Add(AdminRoles.Operator);
            effectiveRoles.Add(AdminRoles.Viewer);
        }

        claims.AddRange(effectiveRoles.Select(role => new Claim(ClaimTypes.Role, role)));
        var permClaims = AdminPermissionRegistry.CreatePermissionClaims(permissions).ToList();
        if (permClaims.Count == 0)
        {
            claims.Add(new Claim(AdminPermissionRegistry.PermissionClaimType + ":empty", "1"));
        }
        else
        {
            claims.AddRange(permClaims);
        }

        return claims;
    }

    /// <summary>
    /// Checks the specified password and either finishes the login or asks for the second factor.
    /// </summary>
    /// <param name="loginName">The login name.</param>
    /// <param name="password">The password.</param>
    /// <param name="isPersistent">If set to <c>true</c>, the session survives a browser restart.</param>
    /// <param name="fromAfar">Whether the login comes from afar (through the website): then the 6-digit code is required.</param>
    /// <param name="trustedBrowser">The browser's trusted-browser cookie, if any: a trusted browser isn't asked for the code.</param>
    /// <returns>The result of the attempt.</returns>
    public async Task<AdminLoginResult> CheckPasswordAsync(string loginName, string password, bool isPersistent, bool fromAfar = false, string? trustedBrowser = null)
    {
        this._pendingTwoFactorUser = null;

        var user = await this._userManager.FindByNameAsync(loginName).ConfigureAwait(false);
        if (user is null || user.IsDisabled)
        {
            this._logger.LogWarning("Failed admin panel login attempt for unknown or disabled user '{LoginName}'.", loginName);
            return new AdminLoginResult(AdminLoginStatus.Failed);
        }

        if (await this._userManager.IsLockedOutAsync(user).ConfigureAwait(false))
        {
            this._logger.LogWarning("Admin panel login attempt for locked out user '{LoginName}'.", user.LoginName);
            return new AdminLoginResult(AdminLoginStatus.LockedOut);
        }

        if (!await this._userManager.CheckPasswordAsync(user, password).ConfigureAwait(false))
        {
            await this._userManager.AccessFailedAsync(user).ConfigureAwait(false);
            this._logger.LogWarning("Failed admin panel login attempt for user '{LoginName}' (wrong password).", user.LoginName);
            return await this.GetFailedResultAsync(user).ConfigureAwait(false);
        }

        if (fromAfar && !user.IsTwoFactorEnabled)
        {
            // From afar, the 6-digit code is required (owner, 2026-11-21); it is set up on the host computer first.
            this._logger.LogWarning("Admin panel login from afar for user '{LoginName}' refused: no authenticator set up.", user.LoginName);
            return new AdminLoginResult(AdminLoginStatus.TwoFactorSetupRequired);
        }

        if (user.IsTwoFactorEnabled && this._trustedBrowsers?.Trusts(trustedBrowser, user) == true)
        {
            // A browser where the code was right before (30 days): the password is enough (owner, 2026-11-21).
            this._logger.LogInformation("Admin panel user '{LoginName}' signs in on a trusted browser.", user.LoginName);
            return await this.CompleteLoginAsync(user, usedSecondFactor: true, isPersistent).ConfigureAwait(false);
        }

        if (user.IsTwoFactorEnabled)
        {
            this._pendingTwoFactorUser = user;
            this._pendingIsPersistent = isPersistent;
            return new AdminLoginResult(AdminLoginStatus.TwoFactorRequired);
        }

        return await this.CompleteLoginAsync(user, usedSecondFactor: false, isPersistent).ConfigureAwait(false);
    }

    /// <summary>
    /// Checks the second factor of the user which passed the password check before.
    /// </summary>
    /// <param name="code">The authenticator code or recovery code.</param>
    /// <param name="isRecoveryCode">If set to <c>true</c>, the code is treated as a recovery code.</param>
    /// <param name="trustBrowser">Whether this browser is to be trusted for 30 days after a right code.</param>
    /// <returns>The result of the attempt.</returns>
    public async Task<AdminLoginResult> CheckTwoFactorAsync(string code, bool isRecoveryCode, bool trustBrowser = false)
    {
        if (this._pendingTwoFactorUser is not { } user)
        {
            return new AdminLoginResult(AdminLoginStatus.Failed);
        }

        if (await this._userManager.IsLockedOutAsync(user).ConfigureAwait(false))
        {
            return new AdminLoginResult(AdminLoginStatus.LockedOut);
        }

        var normalizedCode = code.Replace(" ", string.Empty).Replace("-", string.Empty);
        bool isValid;
        if (isRecoveryCode)
        {
            var result = await this._userManager.RedeemTwoFactorRecoveryCodeAsync(user, normalizedCode).ConfigureAwait(false);
            isValid = result.Succeeded;
        }
        else
        {
            isValid = await this._userManager
                .VerifyTwoFactorTokenAsync(user, TokenOptions.DefaultAuthenticatorProvider, normalizedCode)
                .ConfigureAwait(false)
                && await this.TryConsumeTimeStepAsync(user, normalizedCode).ConfigureAwait(false);
        }

        if (!isValid)
        {
            await this._userManager.AccessFailedAsync(user).ConfigureAwait(false);
            this._logger.LogWarning("Failed second factor for admin panel user '{LoginName}'.", user.LoginName);
            return await this.GetFailedResultAsync(user).ConfigureAwait(false);
        }

        this._pendingTwoFactorUser = null;
        return await this.CompleteLoginAsync(user, usedSecondFactor: true, this._pendingIsPersistent, trustBrowser).ConfigureAwait(false);
    }

    /// <summary>
    /// Inspects a pending external 2FA cookie and returns the linked admin login name if still valid and unrevoked.
    /// </summary>
    /// <param name="protectedCookieValue">Value of <see cref="AdminAuthenticationDefaults.PendingExternalTwoFactorCookieName"/>.</param>
    /// <returns>Availability status, login name, and sanitized return URL.</returns>
    public async Task<(bool Valid, string? LoginName, string ReturnUrl)> TryLoadPendingExternalTwoFactorAsync(string? protectedCookieValue)
    {
        if (this._googleStateStore is null
            || !this._googleStateStore.TryPeekPendingExternalTwoFactor(protectedCookieValue, out var pending)
            || pending is null)
        {
            return (false, null, string.Empty);
        }

        var user = await this._userManager.FindByIdAsync(pending.UserId.ToString()).ConfigureAwait(false);
        if (user is null || user.IsDisabled || !user.IsTwoFactorEnabled || BootstrapAdminUserProvider.IsBootstrapUser(user))
        {
            this._googleStateStore.TryConsumePendingExternalTwoFactor(protectedCookieValue, out _);
            return (false, null, string.Empty);
        }

        if (this._externalLogins is not null)
        {
            var login = await this._externalLogins.GetByUserIdAsync(user.Id, pending.Provider).ConfigureAwait(false);
            if (login is null || login.InvitePending || !string.Equals(login.ProviderSubject, pending.ProviderSubject, StringComparison.Ordinal))
            {
                this._googleStateStore.TryConsumePendingExternalTwoFactor(protectedCookieValue, out _);
                return (false, null, string.Empty);
            }
        }

        return (true, user.LoginName, pending.ReturnUrl);
    }

    /// <summary>
    /// Completes a remote Google Sign-In after verifying the local authenticator TOTP or recovery code.
    /// </summary>
    /// <param name="protectedCookieValue">Value of <see cref="AdminAuthenticationDefaults.PendingExternalTwoFactorCookieName"/>.</param>
    /// <param name="code">The authenticator or recovery code.</param>
    /// <param name="isRecoveryCode">Whether <paramref name="code"/> is a single-use recovery code.</param>
    /// <param name="trustBrowser">Whether to mark this browser as trusted for 30 days.</param>
    /// <returns>The login attempt result carrying an <c>amr == "mfa"</c> ticket when succeeded.</returns>
    public async Task<AdminLoginResult> CheckExternalTwoFactorAsync(string? protectedCookieValue, string code, bool isRecoveryCode, bool trustBrowser = false)
    {
        if (this._googleStateStore is null
            || !this._googleStateStore.TryPeekPendingExternalTwoFactor(protectedCookieValue, out var pending)
            || pending is null)
        {
            return new AdminLoginResult(AdminLoginStatus.Failed);
        }

        var user = await this._userManager.FindByIdAsync(pending.UserId.ToString()).ConfigureAwait(false);
        if (user is null || user.IsDisabled || !user.IsTwoFactorEnabled || BootstrapAdminUserProvider.IsBootstrapUser(user))
        {
            this._googleStateStore.TryConsumePendingExternalTwoFactor(protectedCookieValue, out _);
            return new AdminLoginResult(AdminLoginStatus.Failed);
        }

        AdminUserExternalLogin? activeLink = null;
        if (this._externalLogins is not null)
        {
            activeLink = await this._externalLogins.GetByUserIdAsync(user.Id, pending.Provider).ConfigureAwait(false);
            if (activeLink is null || activeLink.InvitePending || !string.Equals(activeLink.ProviderSubject, pending.ProviderSubject, StringComparison.Ordinal))
            {
                this._googleStateStore.TryConsumePendingExternalTwoFactor(protectedCookieValue, out _);
                return new AdminLoginResult(AdminLoginStatus.Failed);
            }
        }

        if (await this._userManager.IsLockedOutAsync(user).ConfigureAwait(false))
        {
            this._googleStateStore.TryConsumePendingExternalTwoFactor(protectedCookieValue, out _);
            return new AdminLoginResult(AdminLoginStatus.LockedOut);
        }

        var normalizedCode = code.Replace(" ", string.Empty).Replace("-", string.Empty);
        bool isValid;
        if (isRecoveryCode)
        {
            var result = await this._userManager.RedeemTwoFactorRecoveryCodeAsync(user, normalizedCode).ConfigureAwait(false);
            isValid = result.Succeeded;
        }
        else
        {
            isValid = await this._userManager
                .VerifyTwoFactorTokenAsync(user, TokenOptions.DefaultAuthenticatorProvider, normalizedCode)
                .ConfigureAwait(false)
                && await this.TryConsumeTimeStepAsync(user, normalizedCode).ConfigureAwait(false);
        }

        if (!isValid)
        {
            this._googleStateStore.RecordPendingExternalTwoFactorFailure(protectedCookieValue);
            await this._userManager.AccessFailedAsync(user).ConfigureAwait(false);
            this._logger.LogWarning("Failed second factor after Google sign-in for admin panel user '{LoginName}'.", user.LoginName);
            return await this.GetFailedResultAsync(user).ConfigureAwait(false);
        }

        if (!this._googleStateStore.TryConsumePendingExternalTwoFactor(protectedCookieValue, out pending) || pending is null)
        {
            return new AdminLoginResult(AdminLoginStatus.Failed);
        }

        if (this._externalLogins is not null && activeLink is not null)
        {
            await this._externalLogins.RecordLoginTimestampAsync(activeLink.Id, DateTime.UtcNow).ConfigureAwait(false);
        }

        if (pending.PendingHostLink is { } pendingHostLink)
        {
            AdminGoogleAuthService.TryPersistPendingHostLink(pendingHostLink, this._logger);
        }

        if (this._auditRepository is not null)
        {
            var auditId = Guid.NewGuid();
            await this._auditRepository.AddAsync(new AdminAuditEntry
            {
                Id = auditId,
                StartedAt = DateTime.UtcNow,
                PrincipalId = user.Id.ToString(),
                PrincipalName = user.LoginName,
                Frontend = "panel",
                Operation = "admin_auth_google_login",
                ArgumentsJson = "{\"fromAfar\":true,\"step\":\"2fa\"}",
                Outcome = "Pending",
            }).ConfigureAwait(false);
            await this._auditRepository.CompleteAsync(auditId, "Succeeded", "{\"usedSecondFactor\":true}").ConfigureAwait(false);
        }

        return await this.CompleteLoginAsync(user, usedSecondFactor: true, pending.IsPersistent, trustBrowser, usedGoogle: true).ConfigureAwait(false);
    }

    /// <summary>
    /// Verifies the current password or 6-digit authenticator code of an authenticated <paramref name="user"/>
    /// before high-privilege self-service actions such as linking or unlinking Google Sign-In.
    /// </summary>
    /// <param name="user">The authenticated user.</param>
    /// <param name="secret">Entered password or 6-digit TOTP code.</param>
    /// <returns><see langword="true"/> when verified; otherwise <see langword="false"/>.</returns>
    public async Task<bool> VerifyUserSecretAsync(AdminUser user, string? secret)
    {
        ArgumentNullException.ThrowIfNull(user);
        if (string.IsNullOrWhiteSpace(secret) || user.IsDisabled || BootstrapAdminUserProvider.IsBootstrapUser(user))
        {
            return false;
        }

        if (await this._userManager.IsLockedOutAsync(user).ConfigureAwait(false))
        {
            this._logger.LogWarning("Rejected high-privilege re-auth check for locked out admin user '{LoginName}'.", user.LoginName);
            return false;
        }

        if (await this._userManager.CheckPasswordAsync(user, secret).ConfigureAwait(false))
        {
            await this._userManager.ResetAccessFailedCountAsync(user).ConfigureAwait(false);
            return true;
        }

        var normalizedCode = secret.Replace(" ", string.Empty).Replace("-", string.Empty);
        var validTotp = user.IsTwoFactorEnabled
            && await this._userManager.VerifyTwoFactorTokenAsync(user, TokenOptions.DefaultAuthenticatorProvider, normalizedCode).ConfigureAwait(false)
            && await this.TryConsumeTimeStepAsync(user, normalizedCode).ConfigureAwait(false);
        if (validTotp)
        {
            await this._userManager.ResetAccessFailedCountAsync(user).ConfigureAwait(false);
            return true;
        }

        await this._userManager.AccessFailedAsync(user).ConfigureAwait(false);
        this._logger.LogWarning("Failed high-privilege re-auth check for admin user '{LoginName}'.", user.LoginName);
        return false;
    }

    /// <summary>
    /// Cancels a pending remote external 2FA session so it cannot be redeemed afterward.
    /// </summary>
    /// <param name="protectedCookieValue">Value of <see cref="AdminAuthenticationDefaults.PendingExternalTwoFactorCookieName"/>.</param>
    public void CancelPendingExternalTwoFactor(string? protectedCookieValue)
        => this._googleStateStore?.TryConsumePendingExternalTwoFactor(protectedCookieValue, out _);

    /// <summary>
    /// Issues a new sign in ticket for an already authenticated user.
    /// </summary>
    /// <param name="user">The user.</param>
    /// <param name="usedSecondFactor">If set to <c>true</c>, the user authenticated with a second factor.</param>
    /// <param name="usedGoogle">If set to <c>true</c>, the user signed in with Google, so the session keeps its longer time.</param>
    /// <returns>The ticket and the claims it carries.</returns>
    /// <remarks>
    /// This is needed after a security relevant change of the own user: such a change rotates the
    /// security stamp, which would invalidate the running session. Re-issuing the cookie keeps the
    /// user signed in without a reload.
    /// </remarks>
    public (string Ticket, IReadOnlyList<Claim> Claims) IssueSessionTicket(AdminUser user, bool usedSecondFactor, bool usedGoogle = false)
    {
        var claims = CreateClaims(user, usedSecondFactor, usedGoogle: usedGoogle);
        return (this._ticketService.Issue(claims, usedGoogle), claims);
    }

    private async Task<AdminLoginResult> GetFailedResultAsync(AdminUser user)
    {
        return await this._userManager.IsLockedOutAsync(user).ConfigureAwait(false)
            ? new AdminLoginResult(AdminLoginStatus.LockedOut)
            : new AdminLoginResult(AdminLoginStatus.Failed);
    }

    private async Task<AdminLoginResult> CompleteLoginAsync(AdminUser user, bool usedSecondFactor, bool isPersistent, bool trustBrowser = false, bool usedGoogle = false)
    {
        await this._userManager.ResetAccessFailedCountAsync(user).ConfigureAwait(false);
        user.LastLoginAt = DateTime.UtcNow;
        await this._userManager.UpdateAsync(user).ConfigureAwait(false);

        this._logger.LogInformation(
            "Admin panel user '{LoginName}' logged in (second factor: {UsedSecondFactor}).",
            user.LoginName,
            usedSecondFactor);

        var rbacState = this._rbacService is not null && !BootstrapAdminUserProvider.IsBootstrapUser(user)
            ? await this._rbacService.GetUserEffectiveStateAsync(user.Id, user.Roles).ConfigureAwait(false)
            : null;
        var claims = CreateClaims(user, usedSecondFactor, rbacState, usedGoogle);
        var trustToken = trustBrowser && usedSecondFactor ? this._trustedBrowsers?.Issue(user) : null;
        var ticket = this._ticketService.Issue(claims, isPersistent, trustToken);
        return new AdminLoginResult(AdminLoginStatus.Succeeded, ticket, claims);
    }

    /// <summary>
    /// Makes sure that an observed authenticator code can't be used a second time within its validation window.
    /// </summary>
    /// <remarks>
    /// The token provider of ASP.NET Core Identity accepts codes of several adjacent time steps, but it
    /// doesn't tell which step matched and it doesn't remember used codes. Remembering the time step
    /// of the accepted code itself - not the current one, which may change while the code is still
    /// accepted - rejects a replayed code as well as any older code.
    /// </remarks>
    /// <param name="user">The user.</param>
    /// <param name="code">The code which the token provider accepted.</param>
    /// <returns><c>true</c>, if the code wasn't used before.</returns>
    private async Task<bool> TryConsumeTimeStepAsync(AdminUser user, string code)
    {
        var key = await this._userManager.GetAuthenticatorKeyAsync(user).ConfigureAwait(false);
        var codeStep = key is null ? null : AuthenticatorTimeStep.FindStep(key, code, AuthenticatorTimeStep.GetStep(DateTimeOffset.UtcNow));

        // The check and the update are one atomic operation, so concurrent logins can't both use the same code.
        if (codeStep is not { } step || !await this._userStore.TryAdvanceTotpStepAsync(user, step, default).ConfigureAwait(false))
        {
            this._logger.LogWarning(
                "Rejected an authenticator code of admin panel user '{LoginName}', because it or a newer code was already used.",
                user.LoginName);
            return false;
        }

        return true;
    }
}
