// <copyright file="Login.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Pages;

using System.ComponentModel.DataAnnotations;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Properties;
using HNMO.Web.AdminPanel.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;

/// <summary>
/// The login page of the admin panel.
/// </summary>
/// <remarks>
/// The whole login - including the second factor - runs inside the blazor circuit. Only when the
/// credentials checked out, the browser exchanges a single use ticket for the authentication cookie
/// in the background. That's why neither entering the second factor nor the successful login
/// requires a page reload.
/// </remarks>
public partial class Login : IAsyncDisposable
{
    /// <summary>Persistent component state key carrying external 2FA context from SSR into interactive SignalR circuits.</summary>
    public const string ExternalTwoFactorStateKey = "hnmo:ext-2fa";

    /// <summary>Persistent component state key preserving non-secret Google Sign-In UI availability across interactive rerenders.</summary>
    public const string GoogleAvailableStateKey = "hnmo:google-avail";

    /// <summary>Persistent component state key preserving non-secret Hub relay mode indicator across interactive rerenders.</summary>
    public const string GoogleHubRelayStateKey = "hnmo:google-hub";

    private readonly PasswordInput _passwordInput = new();
    private readonly TwoFactorInput _twoFactorInput = new();

    private LoginStep _step = LoginStep.Password;
    private string? _errorMessage;
    private string? _googleErrorMessage;
    private bool _isBusy;
    private bool _isExternalTwoFactor;
    private string? _externalTwoFactorCookie;
    private bool _isFromAfar;
    private string? _trustedBrowserCookie;
    private bool _canUseGoogle;
    private bool _isHubRelayGoogle;
    private bool _needsHostAccount;
    private bool _hasPendingGoogleLink;
    private string? _pendingGoogleLinkMaskedEmail;
    private string? _pendingGoogleLinkCookie;
    private string? _sharedHostLoginNote;
    private string _createAccountUrl = "create-host-account";
    private string _localCreateAccountUrl = "http://127.0.0.1:8095/create-host-account";
    private PersistingComponentStateSubscription? _persistingSubscription;
    private IJSObjectReference? _authModule;

    /// <summary>
    /// The steps of the login.
    /// </summary>
    private enum LoginStep
    {
        /// <summary>
        /// The user enters its login name and password.
        /// </summary>
        Password,

        /// <summary>
        /// The user enters the code of its second factor.
        /// </summary>
        TwoFactor,
    }

    /// <summary>
    /// Gets or sets the relative url to which the user is sent after a successful login.
    /// </summary>
    [Parameter]
    [SupplyParameterFromQuery(Name = "returnUrl")]
    public string? ReturnUrl { get; set; }

    /// <summary>
    /// Gets or sets the login name to fill in (the host's control page sends the name of the account it just made).
    /// </summary>
    [Parameter]
    [SupplyParameterFromQuery(Name = "user")]
    public string? UserName { get; set; }

    /// <summary>
    /// Gets or sets the optional requested login step query parameter (<c>2fa</c> for external Google step-up).
    /// </summary>
    [Parameter]
    [SupplyParameterFromQuery(Name = "step")]
    public string? StepQuery { get; set; }

    /// <summary>
    /// Gets or sets an error code mapped from Google OAuth redirects.
    /// </summary>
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
    private AdminLoginService LoginService { get; set; } = null!;

    [Inject]
    private IServiceProvider ServiceProvider { get; set; } = null!;

    private AdminGoogleAuthService? GoogleAuth => this.ServiceProvider.GetService<AdminGoogleAuthService>();

    private AdminGoogleAuthStateStore? GoogleStateStore => this.ServiceProvider.GetService<AdminGoogleAuthStateStore>();

    [Inject]
    private Microsoft.AspNetCore.Http.IHttpContextAccessor HttpContextAccessor { get; set; } = null!;

    private PersistentComponentState? ApplicationState => this.ServiceProvider.GetService<PersistentComponentState>();

    /// <summary>Gets a value indicating whether the page was opened from afar (through the website), not on the host computer.</summary>
    private bool IsFromAfar => this._isFromAfar;

    /// <summary>Gets this browser's trusted-browser cookie, if it has one (owner, 2026-11-21).</summary>
    private string? TrustedBrowserCookie => this._trustedBrowserCookie;

    [Inject]
    private AdminAuthenticationStateProvider AuthenticationStateProvider { get; set; } = null!;

    [Inject]
    private NavigationManager NavigationManager { get; set; } = null!;

    [Inject]
    private IJSRuntime JsRuntime { get; set; } = null!;

    [Inject]
    private ILogger<Login> Logger { get; set; } = null!;

    [Inject]
    private AdminUserAvailabilityService UserAvailability { get; set; } = null!;

    private Operations.AdminAuditSettings? AuditSettings => this.ServiceProvider.GetService<Operations.AdminAuditSettings>();

    /// <inheritdoc />
    protected override async Task OnInitializedAsync()
    {
        await base.OnInitializedAsync().ConfigureAwait(true);

        var currentHttp = this.HttpContextAccessor.HttpContext;
        var appState = this.ApplicationState;
        var persistedCanUseGoogle = false;
        var hasPersistedGoogleAvail = appState is not null
            && appState.TryTakeFromJson<bool>(GoogleAvailableStateKey, out persistedCanUseGoogle);
        var persistedHubRelay = false;
        var hasPersistedHubRelay = appState is not null
            && appState.TryTakeFromJson<bool>(GoogleHubRelayStateKey, out persistedHubRelay);
        if (appState is not null
            && appState.TryTakeFromJson<string>(ExternalTwoFactorStateKey, out var handoffId)
            && !string.IsNullOrEmpty(handoffId)
            && this.GoogleStateStore?.TryTakeLoginCircuitHandoff(handoffId, out var restored) == true
            && restored is not null)
        {
            this._isFromAfar = restored.IsFromAfar;
            this._trustedBrowserCookie = restored.TrustedBrowserCookie;
            this._canUseGoogle = restored.CanUseGoogleOnThisRequest;
            this._isHubRelayGoogle = this.GoogleAuth?.GetActiveMode() == AdminGoogleSignInMode.HubRelay;
            this._externalTwoFactorCookie = restored.ExternalTwoFactorCookie;
            this._pendingGoogleLinkCookie = restored.PendingGoogleLinkCookie;
        }
        else
        {
            this._isFromAfar = !Services.HostComputerRequest.IsFromHostComputer(currentHttp);
            this._trustedBrowserCookie = currentHttp?.Request.Cookies[TrustedBrowserService.CookieName];
            this._externalTwoFactorCookie = currentHttp?.Request.Cookies[AdminAuthenticationDefaults.PendingExternalTwoFactorCookieName];
            this._pendingGoogleLinkCookie = currentHttp?.Request.Cookies[AdminAuthenticationDefaults.PendingGoogleLinkCookieName];
            this._canUseGoogle = currentHttp is null && hasPersistedGoogleAvail
                ? persistedCanUseGoogle
                : this.GoogleAuth?.IsAvailableForRequest(currentHttp) == true;
            this._isHubRelayGoogle = currentHttp is null && hasPersistedHubRelay
                ? persistedHubRelay
                : this.GoogleAuth?.GetActiveMode() == AdminGoogleSignInMode.HubRelay;
        }

        AdminGoogleAuthStateStore.PendingGoogleLink? pendingLink = null;
        this._hasPendingGoogleLink = this.GoogleStateStore?.TryPeekPendingGoogleLink(this._pendingGoogleLinkCookie, out pendingLink) == true
            && pendingLink is not null;
        this._pendingGoogleLinkMaskedEmail = this._hasPendingGoogleLink && pendingLink is not null
            ? AdminGoogleAuthService.MaskEmail(pendingLink.Email)
            : null;

        if (appState is not null && currentHttp is not null)
        {
            var stateStore = this.GoogleStateStore;
            this._persistingSubscription = appState.RegisterOnPersisting(() =>
            {
                // Only allocate a server-side handoff when sensitive cookies exist; never persist cookie secrets client-side.
                var id = stateStore?.TryCreateLoginCircuitHandoff(
                    this._externalTwoFactorCookie,
                    this._isFromAfar,
                    this._trustedBrowserCookie,
                    this._canUseGoogle,
                    this._pendingGoogleLinkCookie);
                if (!string.IsNullOrEmpty(id))
                {
                    appState.PersistAsJson(ExternalTwoFactorStateKey, id);
                }
                else
                {
                    appState.PersistAsJson(GoogleAvailableStateKey, this._canUseGoogle);
                    appState.PersistAsJson(GoogleHubRelayStateKey, this._isHubRelayGoogle);
                }

                return Task.CompletedTask;
            });
        }

        if (this.AuditSettings?.IsDemo is not true)
        {
            var saveDir = HostAccountReadyMarker.ResolveSaveDir(this.ServiceProvider);
            var needsHostAccount = false;
            var firstHostService = this.ServiceProvider.GetService<FirstHostAccountService>();
            if (firstHostService is not null)
            {
                var state = await firstHostService.GetStateAsync().ConfigureAwait(true);
                if (state.DatabaseReady && !state.NeedsFirstAccount)
                {
                    // 1.0.7 -> 1.0.8 upgrade: only persist marker after authoritative DB confirmation.
                    HostAccountReadyMarker.EnsureWrittenIfMissing(saveDir, this.Logger);
                }
                else if (state.DatabaseReady && state.NeedsFirstAccount && !HostAccountReadyMarker.IsReady(saveDir))
                {
                    needsHostAccount = true;
                }
            }
            else if (!HostAccountReadyMarker.IsReady(saveDir)
                && !await this.UserAvailability.AnyUserExistsAsync().ConfigureAwait(true))
            {
                needsHostAccount = true;
            }

            if (needsHostAccount)
            {
                this._needsHostAccount = true;
                var adminPort = HNMO.Interfaces.HostSettingsStore.TryLoad(
                    HostAccountReadyMarker.ResolveSettingsPath(this.ServiceProvider))?.GetPrimaryAdminPort() ?? 8095;
                this._createAccountUrl = "create-host-account";
                this._localCreateAccountUrl = $"http://127.0.0.1:{adminPort}/create-host-account";
                return;
            }
        }

        this._sharedHostLoginNote = this.GetSharedHostLoginNote();
        this._googleErrorMessage = MapGoogleError(this.ErrorQuery, this.OwnerQuery, this.MethodsQuery);
        if (string.Equals(this.StepQuery, "2fa", StringComparison.OrdinalIgnoreCase))
        {
            var (valid, _, extReturnUrl) = await this.LoginService
                .TryLoadPendingExternalTwoFactorAsync(this._externalTwoFactorCookie)
                .ConfigureAwait(true);
            if (valid)
            {
                this._isExternalTwoFactor = true;
                this._step = LoginStep.TwoFactor;
                if (string.IsNullOrEmpty(this.ReturnUrl) && !string.IsNullOrEmpty(extReturnUrl))
                {
                    this.ReturnUrl = extReturnUrl;
                }
            }
        }
    }

    /// <summary>Which panel this is and which account opens it, on a host with a Shared Host.</summary>
    /// <returns>The note; <see langword="null"/> on a host without a Shared Host.</returns>
    private string? GetSharedHostLoginNote()
    {
        var panels = SeasonPanels.ForServices(this.ServiceProvider, this.NavigationManager.BaseUri, this.NavigationManager.Uri);
        if (!panels.Any(p => p.Season == SeasonPanels.SharedHost))
        {
            return null;
        }

        var isVi = System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "vi";
        var current = AdminPanelSeason.PanelOf(this.ServiceProvider);
        if (current == SeasonPanels.SharedHost)
        {
            return isVi
                ? "Trang quản trị của Server dùng chung: tài khoản, website và cài đặt của mọi season."
                : "The Shared Host's panel: accounts, website and settings of all seasons.";
        }

        var season = HNMO.Interfaces.HnmoSeasonInstance.Describe(current);
        return isVi
            ? $"Trang quản trị của {season.DisplayNameVi}. Đăng nhập bằng chính tài khoản chủ máy của Server dùng chung."
            : $"The panel of {season.DisplayName}. Sign in with the same host account as on the Shared Host.";
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        this._persistingSubscription?.Dispose();
        this._persistingSubscription = null;
        if (this._authModule is { } module)
        {
            this._authModule = null;
            try
            {
                await module.DisposeAsync().ConfigureAwait(false);
            }
            catch (JSDisconnectedException)
            {
                // The circuit is already gone - nothing to clean up on the client anymore.
            }
        }

        GC.SuppressFinalize(this);
    }

    /// <inheritdoc />
    protected override void OnParametersSet()
    {
        if (this._passwordInput.LoginName.Length == 0 && this.UserName is { Length: > 0 and <= 100 } user)
        {
            this._passwordInput.LoginName = user;
        }
    }

    /// <inheritdoc />
    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        await base.OnAfterRenderAsync(firstRender).ConfigureAwait(true);
        if (firstRender)
        {
            this._authModule = await this.JsRuntime
                .InvokeAsync<IJSObjectReference>("import", AdminAuthenticationDefaults.AuthScriptPath)
                .ConfigureAwait(true);
            await this._authModule.InvokeVoidAsync("restoreTyped").ConfigureAwait(true);
        }
    }

    private async Task OnPasswordSubmittedAsync()
    {
        if (this._isBusy)
        {
            return;
        }

        this._isBusy = true;
        this._errorMessage = null;
        try
        {
            var result = await this.LoginService
                .CheckPasswordAsync(this._passwordInput.LoginName, this._passwordInput.Password, this._passwordInput.RememberMe, this.IsFromAfar, this.TrustedBrowserCookie)
                .ConfigureAwait(true);
            this._passwordInput.Password = string.Empty;

            switch (result.Status)
            {
                case AdminLoginStatus.TwoFactorRequired:
                    this._step = LoginStep.TwoFactor;
                    break;
                case AdminLoginStatus.LockedOut:
                    this._errorMessage = Resources.AccountLockedOut;
                    break;
                case AdminLoginStatus.TwoFactorSetupRequired:
                    this._errorMessage = System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "vi"
                        ? "Đăng nhập từ xa cần mã 6 số. Hãy bật mã xác thực cho tài khoản này trên máy trước (Bảo mật tài khoản), rồi đăng nhập lại."
                        : "Signing in from afar needs the 6-digit code. Set up the authenticator for this user on the host computer first (Account security), then sign in again.";
                    break;
                case AdminLoginStatus.Succeeded:
                    await this.CompleteLoginAsync(result).ConfigureAwait(true);
                    break;
                default:
                    this._errorMessage = Resources.InvalidCredentials;
                    break;
            }
        }
        finally
        {
            this._isBusy = false;
        }
    }

    private async Task OnTwoFactorSubmittedAsync()
    {
        if (this._isBusy)
        {
            return;
        }

        this._isBusy = true;
        this._errorMessage = null;
        try
        {
            var result = this._isExternalTwoFactor
                ? await this.LoginService
                    .CheckExternalTwoFactorAsync(this._externalTwoFactorCookie, this._twoFactorInput.Code, this._twoFactorInput.UseRecoveryCode, this._twoFactorInput.TrustBrowser)
                    .ConfigureAwait(true)
                : await this.LoginService
                    .CheckTwoFactorAsync(this._twoFactorInput.Code, this._twoFactorInput.UseRecoveryCode, this._twoFactorInput.TrustBrowser)
                    .ConfigureAwait(true);
            this._twoFactorInput.Code = string.Empty;

            switch (result.Status)
            {
                case AdminLoginStatus.Succeeded:
                    this._isExternalTwoFactor = false;
                    this._externalTwoFactorCookie = null;
                    await this.CompleteLoginAsync(result).ConfigureAwait(true);
                    break;
                case AdminLoginStatus.LockedOut:
                    this._isExternalTwoFactor = false;
                    this._externalTwoFactorCookie = null;
                    this._step = LoginStep.Password;
                    this._errorMessage = Resources.AccountLockedOut;
                    break;
                default:
                    this._errorMessage = Resources.InvalidTwoFactorCode;
                    break;
            }
        }
        finally
        {
            this._isBusy = false;
        }
    }

    private async Task CompleteLoginAsync(AdminLoginResult result)
    {
        if (result.Ticket is not { } ticket || result.Claims is not { } claims)
        {
            this._errorMessage = Resources.InvalidCredentials;
            return;
        }

        if (this._authModule is not { } module)
        {
            this.Logger.LogError("The authentication script module is not loaded, so the login can't be completed.");
            this._errorMessage = Resources.UnhandledErrorOccurred;
            return;
        }

        var isSignedIn = await module.InvokeAsync<bool>("signIn", ticket).ConfigureAwait(true);
        if (!isSignedIn)
        {
            this.Logger.LogError("The sign in endpoint rejected the ticket.");
            this._errorMessage = Resources.UnhandledErrorOccurred;
            return;
        }

        // The cookie is set now, so the circuit can switch to the authenticated state without a reload.
        this.AuthenticationStateProvider.NotifySignedIn(claims);

        // The return url may belong to another application behind the same reverse proxy, e.g. Grafana.
        // When the admin panel is hosted at the root path, the router would handle it as one of its own pages,
        // so it has to be loaded from the server.
        var returnUrl = ReturnUrlValidator.GetSafeReturnUrl(this.ReturnUrl, this.NavigationManager.BaseUri);

        if (this._hasPendingGoogleLink
            && this.GoogleAuth is { } googleAuth
            && Guid.TryParse(
                claims.FirstOrDefault(c => c.Type == System.Security.Claims.ClaimTypes.NameIdentifier)?.Value,
                out var signedInUserId))
        {
            // AuthEndpoints.SignInEndpointPath already deleted PendingGoogleLinkCookieName on the browser's HTTP
            // response during signIn; CompleteLoginPageGoogleLinkAsync also cancels/consumes the single-use
            // server-side proof on every outcome (including ineligible and already_linked) since this interactive
            // Blazor circuit has no HTTP response.
            var linkOutcome = await googleAuth
                .CompleteLoginPageGoogleLinkAsync(signedInUserId, this._pendingGoogleLinkCookie)
                .ConfigureAwait(true);
            this._pendingGoogleLinkCookie = null;
            this._hasPendingGoogleLink = false;
            if (linkOutcome.Succeeded)
            {
                var target = string.IsNullOrEmpty(returnUrl) ? "/" : returnUrl;
                var sep = target.Contains('?', StringComparison.Ordinal) ? "&" : "?";
                this.NavigationManager.NavigateTo($"{target}{sep}google=linked", forceLoad: true);
                return;
            }

            if (linkOutcome.StatusCode is "already_linked" or "conflict")
            {
                this.NavigationManager.NavigateTo($"{AdminAuthenticationDefaults.SecurityPath}?error=google-conflict", forceLoad: true);
                return;
            }
        }

        // Without a page to return to everyone starts on the Dashboard; an Administrator sees the host section on it
        // at the top (the Host page was merged into the Dashboard, #506 Phase 2, i045).
        // Per owner rule K1 (11 Dec), /finish-setup is never forced on login — it opens only from the Dashboard checklist.
        this.NavigationManager.NavigateTo(returnUrl, forceLoad: returnUrl.Length > 0);
    }

    private void ToggleRecoveryCode()
    {
        this._twoFactorInput.UseRecoveryCode = !this._twoFactorInput.UseRecoveryCode;
        this._twoFactorInput.Code = string.Empty;
        this._errorMessage = null;
    }

    private static string? MapGoogleError(string? errorCode, string? ownerQuery = null, string? methodsQuery = null)
        => errorCode switch
        {
            "google-not-linked" => Resources.GoogleSignInErrorNotLinked,
            "google-unavailable" => Resources.GoogleSignInErrorUnavailable,
            "google-requires-https" => Resources.GoogleSignInErrorRequiresHttps,
            "google-2fa-setup-required" => Resources.GoogleSignInErrorTwoFactorSetup,
            "google-account-disabled" => Resources.GoogleSignInErrorAccountDisabled,
            "google-hub-account-disabled" => Resources.GoogleSignInErrorHubAccountDisabled,
            "google-machine-owned" => AdminGoogleAuthService.NormalizeSafeMaskedEmail(ownerQuery) is { } maskedEmail
                ? AdminGoogleAuthService.FormatMachineOwnedMessage(
                    System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase),
                    maskedEmail,
                    AdminGoogleAuthService.ParseSignInMethodsQuery(methodsQuery))
                : Resources.GoogleSignInErrorMachineOwned,
            "google-locked-out" => Resources.GoogleSignInErrorLockedOut,
            "google-cancelled" => Resources.GoogleSignInErrorCancelled,
            "google-cookie-missing" => Resources.GoogleSignInErrorCookieMissing,
            "google-session-expired" => Resources.GoogleSignInErrorSessionExpired,
            "google-state-mismatch" => Resources.GoogleSignInErrorStateMismatch,
            "google-origin-mismatch" => Resources.GoogleSignInErrorOriginMismatch,
            "google-missing-code" => Resources.GoogleSignInErrorMissingCode,
            "google-exchange-failed" => Resources.GoogleSignInErrorExchangeFailed,
            _ => null,
        };

    private string GetGoogleSignInHref(bool chooseAccount = false)
    {
        var startPath = AdminAuthenticationDefaults.GoogleStartEndpointPath.TrimStart('/');
        var returnUrl = ReturnUrlValidator.GetSafeReturnUrl(this.ReturnUrl, this.NavigationManager.BaseUri);
        var query = new List<string>();
        if (!string.IsNullOrEmpty(returnUrl))
        {
            query.Add($"returnUrl={Uri.EscapeDataString(returnUrl)}");
        }

        if (chooseAccount)
        {
            query.Add("chooseAccount=1");
        }

        return query.Count == 0 ? startPath : $"{startPath}?{string.Join("&", query)}";
    }

    private void BackToPasswordStep()
    {
        if (this._isExternalTwoFactor)
        {
            this.LoginService.CancelPendingExternalTwoFactor(this._externalTwoFactorCookie);
            this._isExternalTwoFactor = false;
            this._externalTwoFactorCookie = null;
        }

        this._step = LoginStep.Password;
        this._twoFactorInput.Code = string.Empty;
        this._twoFactorInput.UseRecoveryCode = false;
        this._errorMessage = null;
    }

    /// <summary>
    /// The input of the first login step.
    /// </summary>
    private class PasswordInput
    {
        [Required]
        public string LoginName { get; set; } = string.Empty;

        [Required]
        public string Password { get; set; } = string.Empty;

        public bool RememberMe { get; set; } = true;
    }

    /// <summary>
    /// The input of the second login step.
    /// </summary>
    private class TwoFactorInput
    {
        [Required]
        public string Code { get; set; } = string.Empty;

        public bool UseRecoveryCode { get; set; }

        public bool TrustBrowser { get; set; } = true;
    }
}
