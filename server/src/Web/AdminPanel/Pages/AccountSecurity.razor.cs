// <copyright file="AccountSecurity.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Pages;

using System.Globalization;
using System.Security.Claims;
using System.Text.Json;
using HNMO.Persistence.AdminAuth;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Properties;
using HNMO.Web.Shared.Components.Toast;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.JSInterop;

/// <summary>
/// The page at which a user manages the second factor of its own account.
/// </summary>
public partial class AccountSecurity : IAsyncDisposable
{
    private AdminUser? _user;
    private AuthenticatorSetup? _setup;
    private IReadOnlyList<string>? _recoveryCodes;
    private string _confirmationCode = string.Empty;
    private string? _errorMessage;
    private AdminUserExternalLogin? _externalLogin;
    private string _googleReauthSecret = string.Empty;
    private string? _googleErrorMessage;
    private string? _googleStatusMessage;
    private bool _isBusy;
    private bool _isLoading = true;
    private bool _isTwoFactorRequired;
    private int _remainingRecoveryCodes;
    private bool _hasSessionPasswordProof;
    private DateTimeOffset? _sessionPasswordVerifiedAtUtc;
    private IJSObjectReference? _authModule;

    /// <summary>Gets or sets the post-OAuth Google status query parameter.</summary>
    [Parameter]
    [SupplyParameterFromQuery(Name = "google")]
    public string? GoogleStatusQuery { get; set; }

    /// <summary>Gets or sets an error query parameter from Google link redirects.</summary>
    [Parameter]
    [SupplyParameterFromQuery(Name = "error")]
    public string? ErrorQuery { get; set; }

    /// <summary>Gets or sets an optional masked email for <c>google-machine-owned</c> refusals.</summary>
    [Parameter]
    [SupplyParameterFromQuery(Name = "owner")]
    public string? OwnerQuery { get; set; }

    /// <summary>Gets or sets optional comma-separated sign-in methods for <c>google-machine-owned</c> refusals.</summary>
    [Parameter]
    [SupplyParameterFromQuery(Name = "methods")]
    public string? MethodsQuery { get; set; }

    [Inject]
    private CurrentAdminUserService CurrentUserService { get; set; } = null!;

    [Inject]
    private AuthenticatorSetupService SetupService { get; set; } = null!;

    [Inject]
    private AdminLoginService LoginService { get; set; } = null!;

    [Inject]
    private AdminAuthenticationStateProvider AuthenticationStateProvider { get; set; } = null!;

    [Inject]
    private IOptions<AdminPanelAuthOptions> AuthOptions { get; set; } = null!;

    [Inject]
    private IToastService ToastService { get; set; } = null!;

    [Inject]
    private IJSRuntime JsRuntime { get; set; } = null!;

    [Inject]
    private ILogger<AccountSecurity> Logger { get; set; } = null!;

    [Inject]
    private NavigationManager NavigationManager { get; set; } = null!;

    [CascadingParameter]
    private Task<Microsoft.AspNetCore.Components.Authorization.AuthenticationState>? AuthenticationStateTask { get; set; }

    [Inject]
    private IServiceProvider ServiceProvider { get; set; } = null!;

    private AdminGoogleAuthService? GoogleAuth => this.ServiceProvider.GetService<AdminGoogleAuthService>();

    private IAdminUserExternalLoginRepository? ExternalLogins => this.ServiceProvider.GetService<IAdminUserExternalLoginRepository>();

    private IAdminAuditRepository? AuditRepository => this.ServiceProvider.GetService<IAdminAuditRepository>();

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (this._authModule is { } module)
        {
            this._authModule = null;
            try
            {
                await module.DisposeAsync().ConfigureAwait(false);
            }
            catch (JSDisconnectedException)
            {
                // The circuit is already gone.
            }
        }

        GC.SuppressFinalize(this);
    }

    /// <inheritdoc />
    protected override async Task OnInitializedAsync()
    {
        await base.OnInitializedAsync().ConfigureAwait(true);
        var currentUser = this.AuthenticationStateTask is { } authTask
            ? (await authTask.ConfigureAwait(true)).User
            : this.ServiceProvider.GetService<Microsoft.AspNetCore.Http.IHttpContextAccessor>()?.HttpContext?.User;
        this._hasSessionPasswordProof = AdminLoginService.HasRecentPasswordProof(currentUser);
        this._isTwoFactorRequired = this.AuthOptions.Value.RequireTwoFactor;
        if (string.Equals(this.GoogleStatusQuery, "linked", StringComparison.OrdinalIgnoreCase))
        {
            this._googleStatusMessage = Resources.GoogleAccountLinkedStatus;
        }

        this._googleErrorMessage = this.ErrorQuery switch
        {
            "google-conflict" => Resources.GoogleSignInErrorConflict,
            "google-hub-account-disabled" => Resources.GoogleSignInErrorHubAccountDisabled,
            "google-machine-owned" => AdminGoogleAuthService.NormalizeSafeMaskedEmail(this.OwnerQuery) is { } maskedEmail
                ? AdminGoogleAuthService.FormatMachineOwnedMessage(
                    CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase),
                    maskedEmail,
                    AdminGoogleAuthService.ParseSignInMethodsQuery(this.MethodsQuery))
                : Resources.GoogleSignInErrorMachineOwned,
            "google-cancelled" => Resources.GoogleSignInErrorCancelled,
            "google-requires-https" => Resources.GoogleSignInErrorRequiresHttps,
            "google-unavailable" => Resources.GoogleSignInErrorUnavailable,
            "google-cookie-missing" => Resources.GoogleSignInErrorCookieMissing,
            "google-session-expired" => Resources.GoogleSignInErrorSessionExpired,
            "google-state-mismatch" => Resources.GoogleSignInErrorStateMismatch,
            "google-origin-mismatch" => Resources.GoogleSignInErrorOriginMismatch,
            "google-missing-code" => Resources.GoogleSignInErrorMissingCode,
            "google-exchange-failed" => Resources.GoogleSignInErrorExchangeFailed,
            "google-account-disabled" => Resources.GoogleSignInErrorAccountDisabled,
            _ => null,
        };
        await this.LoadUserAsync().ConfigureAwait(true);
    }

    private static string L(string en, string vi)
        => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase) ? vi : en;

    /// <inheritdoc />
    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        await base.OnAfterRenderAsync(firstRender).ConfigureAwait(true);
        if (firstRender)
        {
            this._authModule = await this.JsRuntime
                .InvokeAsync<IJSObjectReference>("import", AdminAuthenticationDefaults.AuthScriptPath)
                .ConfigureAwait(true);
        }
    }

    private async Task LoadUserAsync()
    {
        try
        {
            this._user = await this.CurrentUserService.GetCurrentUserAsync().ConfigureAwait(true);
            if (this._user is { IsTwoFactorEnabled: true })
            {
                this._remainingRecoveryCodes = await this.SetupService
                    .GetRemainingRecoveryCodeCountAsync(this._user)
                    .ConfigureAwait(true);
            }

            if (this._user is { } user && !BootstrapAdminUserProvider.IsBootstrapUser(user) && this.ExternalLogins is { } externalLogins)
            {
                this._externalLogin = await externalLogins.GetByUserIdAsync(user.Id, ExternalLoginProviders.Google).ConfigureAwait(true);
            }
            else
            {
                this._externalLogin = null;
            }
        }
        finally
        {
            this._isLoading = false;
        }
    }

    private bool HasRecentPasswordProof
        => this._hasSessionPasswordProof
        || (this._sessionPasswordVerifiedAtUtc is { } verifiedAt && (DateTimeOffset.UtcNow - verifiedAt) <= TimeSpan.FromMinutes(10));

    private async Task BeginGoogleLinkAsync()
    {
        if (this._user is not { } user)
        {
            return;
        }

        this._isBusy = true;
        this._googleErrorMessage = null;
        this._googleStatusMessage = null;
        try
        {
            if (!this.HasRecentPasswordProof)
            {
                if (string.IsNullOrWhiteSpace(this._googleReauthSecret))
                {
                    this._googleErrorMessage = L(
                        "Type the password you sign in to this panel with.",
                        "Hãy nhập mật khẩu bạn dùng để đăng nhập vào trang quản trị này.");
                    return;
                }

                if (!await this.LoginService.VerifyUserSecretAsync(user, this._googleReauthSecret).ConfigureAwait(true))
                {
                    this._googleErrorMessage = L(
                        "Incorrect password. Type the password you sign in to this panel with.",
                        "Mật khẩu không đúng. Hãy nhập mật khẩu bạn dùng để đăng nhập vào trang quản trị này.");
                    return;
                }

                this._sessionPasswordVerifiedAtUtc = DateTimeOffset.UtcNow;
            }

            var challenge = this.GoogleAuth?.TryCreateLinkChallenge(user.Id);
            if (string.IsNullOrEmpty(challenge))
            {
                this._googleErrorMessage = Resources.GoogleSignInErrorUnavailable;
                return;
            }

            this._googleReauthSecret = string.Empty;
            var startUrl = $"{AdminAuthenticationDefaults.GoogleStartEndpointPath.TrimStart('/')}?flow=link&challenge={Uri.EscapeDataString(challenge)}";
            this.NavigationManager.NavigateTo(startUrl, forceLoad: true);
        }
        finally
        {
            this._isBusy = false;
        }
    }

    private async Task ConfirmGoogleUnlinkAsync()
    {
        if (this._user is not { } user)
        {
            return;
        }

        this._isBusy = true;
        this._googleErrorMessage = null;
        this._googleStatusMessage = null;
        try
        {
            var userManager = this.ServiceProvider.GetService<Microsoft.AspNetCore.Identity.UserManager<AdminUser>>();
            var hasPassword = userManager is not null
                ? await userManager.HasPasswordAsync(user).ConfigureAwait(true)
                : !string.IsNullOrEmpty(user.PasswordHash);
            if (!hasPassword)
            {
                this._confirmUnlinkGoogle = false;
                this._googleReauthSecret = string.Empty;
                this._googleErrorMessage = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase)
                    ? "Hãy đặt mật khẩu trước khi hủy liên kết Google để không bị mất quyền truy cập tài khoản."
                    : "Set a password before unlinking Google so you do not lose access to your account.";
                return;
            }

            if (string.IsNullOrWhiteSpace(this._googleReauthSecret))
            {
                this._confirmUnlinkGoogle = false;
                this._googleErrorMessage = L(
                    "Type the password you sign in to this panel with.",
                    "Hãy nhập mật khẩu bạn dùng để đăng nhập vào trang quản trị này.");
                return;
            }

            if (!await this.LoginService.VerifyUserSecretAsync(user, this._googleReauthSecret).ConfigureAwait(true))
            {
                this._confirmUnlinkGoogle = false;
                this._googleErrorMessage = L(
                    "Incorrect password. Type the password you sign in to this panel with.",
                    "Mật khẩu không đúng. Hãy nhập mật khẩu bạn dùng để đăng nhập vào trang quản trị này.");
                return;
            }

            if (this.ExternalLogins is null)
            {
                this._confirmUnlinkGoogle = false;
                this._googleErrorMessage = Resources.GoogleInviteStorageUnavailable;
                return;
            }

            var removed = await this.ExternalLogins.UnlinkAsync(user.Id, ExternalLoginProviders.Google).ConfigureAwait(true);
            this._confirmUnlinkGoogle = false;
            this._googleReauthSecret = string.Empty;
            if (!removed)
            {
                return;
            }

            if (this.AuditRepository is { } audit)
            {
                var auditId = Guid.NewGuid();
                await audit.AddAsync(new AdminAuditEntry
                {
                    Id = auditId,
                    StartedAt = DateTime.UtcNow,
                    PrincipalId = user.Id.ToString(),
                    PrincipalName = user.LoginName,
                    Frontend = "panel",
                    Operation = "admin_auth_google_unlinked",
                    ArgumentsJson = JsonSerializer.Serialize(new { targetUserId = user.Id, self = true }),
                    Outcome = "Pending",
                }).ConfigureAwait(true);
                await audit.CompleteAsync(auditId, "Succeeded", "{\"unlinked\":true}").ConfigureAwait(true);
            }

            this._externalLogin = null;
            this._user = await this.CurrentUserService.GetCurrentUserAsync().ConfigureAwait(true) ?? user;
            var authProvider = this.ServiceProvider.GetService<Microsoft.AspNetCore.Components.Authorization.AuthenticationStateProvider>()
                ?? this.AuthenticationStateProvider;
            ClaimsPrincipal? activePrincipal = null;
            try
            {
                activePrincipal = (await authProvider.GetAuthenticationStateAsync().ConfigureAwait(true)).User;
            }
            catch (InvalidOperationException)
            {
                activePrincipal = this.ServiceProvider.GetService<Microsoft.AspNetCore.Http.IHttpContextAccessor>()?.HttpContext?.User;
            }

            var usedSecondFactor = activePrincipal?.HasClaim(
                c => c.Type == AdminAuthenticationDefaults.AuthenticationMethodClaimType
                     && c.Value == AdminAuthenticationDefaults.MultiFactorAuthenticationMethod) == true;
            await this.RefreshSessionAsync(this._user, usedSecondFactor).ConfigureAwait(true);
            this._googleStatusMessage = Resources.GoogleUnlinkedSuccess;
            this.ToastService.ShowSuccess(Resources.GoogleUnlinkedSuccess);
        }
        finally
        {
            this._isBusy = false;
        }
    }

    private async Task BeginSetupAsync()
    {
        if (this._user is not { } user)
        {
            return;
        }

        this._isBusy = true;
        this._errorMessage = null;
        this._recoveryCodes = null;
        try
        {
            this._setup = await this.SetupService.BeginSetupAsync(user).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "The authenticator setup could not be started.");
            this._errorMessage = Resources.UnhandledErrorOccurred;
        }
        finally
        {
            this._isBusy = false;
        }
    }

    private void CancelSetup()
    {
        this._setup = null;
        this._confirmationCode = string.Empty;
        this._errorMessage = null;
    }

    private async Task ConfirmSetupAsync()
    {
        if (this._user is not { } user || this._setup is null)
        {
            return;
        }

        this._isBusy = true;
        this._errorMessage = null;
        try
        {
            var codes = await this.SetupService.ConfirmSetupAsync(user, this._confirmationCode).ConfigureAwait(true);
            if (codes is null)
            {
                this._errorMessage = Resources.InvalidTwoFactorCode;
                return;
            }

            this._setup = null;
            this._confirmationCode = string.Empty;
            this._recoveryCodes = codes;
            this._remainingRecoveryCodes = codes.Count;

            // Enabling the second factor rotated the security stamp, so the running session needs a fresh cookie.
            await this.RefreshSessionAsync(user, usedSecondFactor: true).ConfigureAwait(true);
            this.ToastService.ShowSuccess(Resources.TwoFactorEnabled);
        }
        finally
        {
            this._isBusy = false;
        }
    }

    private async Task DisableTwoFactorAsync()
    {
        if (this._user is not { } user)
        {
            return;
        }

        this._isBusy = true;
        try
        {
            await this.SetupService.DisableAsync(user).ConfigureAwait(true);
            this._recoveryCodes = null;
            this._remainingRecoveryCodes = 0;
            await this.RefreshSessionAsync(user, usedSecondFactor: false).ConfigureAwait(true);
            this.ToastService.ShowSuccess(Resources.TwoFactorDisabled);
        }
        finally
        {
            this._isBusy = false;
        }
    }

    private async Task ForgetTrustedBrowsersAsync()
    {
        if (this._user is not { } user)
        {
            return;
        }

        this._isBusy = true;
        try
        {
            await this.SetupService.ForgetTrustedBrowsersAsync(user).ConfigureAwait(true);
            await this.RefreshSessionAsync(user, usedSecondFactor: true).ConfigureAwait(true);
            this.ToastService.ShowSuccess(System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "vi"
                ? "Đã quên mọi trình duyệt tin cậy: lần đăng nhập sau sẽ hỏi lại mã 6 số."
                : "Every trusted browser was forgotten: the next sign-in asks for the 6-digit code again.");
        }
        finally
        {
            this._isBusy = false;
        }
    }

    private async Task GenerateRecoveryCodesAsync()
    {
        if (this._user is not { } user)
        {
            return;
        }

        this._isBusy = true;
        try
        {
            this._recoveryCodes = await this.SetupService.GenerateRecoveryCodesAsync(user).ConfigureAwait(true);
            this._remainingRecoveryCodes = this._recoveryCodes.Count;
        }
        finally
        {
            this._isBusy = false;
        }
    }

    /// <summary>
    /// Exchanges the authentication cookie for one which carries the updated claims.
    /// </summary>
    private async Task RefreshSessionAsync(AdminUser user, bool usedSecondFactor)
    {
        if (this._authModule is not { } module)
        {
            return;
        }

        // A session that began with Google keeps its 30 days.
        var usedGoogle = false;
        try
        {
            var provider = this.ServiceProvider.GetService<Microsoft.AspNetCore.Components.Authorization.AuthenticationStateProvider>() ?? this.AuthenticationStateProvider;
            usedGoogle = (await provider.GetAuthenticationStateAsync().ConfigureAwait(true)).User.HasClaim(
                AdminAuthenticationDefaults.AuthenticationMethodClaimType,
                AdminAuthenticationDefaults.GoogleAuthenticationMethod);
        }
        catch (InvalidOperationException)
        {
            // Nobody is known as signed in yet: the shorter time applies.
        }

        var (ticket, claims) = this.LoginService.IssueSessionTicket(user, usedSecondFactor, usedGoogle);
        if (await module.InvokeAsync<bool>("signIn", ticket).ConfigureAwait(true))
        {
            this.AuthenticationStateProvider.NotifySignedIn(claims);
        }
        else
        {
            this.Logger.LogWarning("The session of user '{LoginName}' could not be refreshed after a security change.", user.LoginName);
        }
    }
}
