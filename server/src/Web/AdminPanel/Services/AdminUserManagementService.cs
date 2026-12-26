// <copyright file="AdminUserManagementService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System.ComponentModel.DataAnnotations;
using System.Diagnostics.CodeAnalysis;
using System.Security.Claims;
using System.Text.Json;
using System.Threading;
using HNMO.GameLogic;
using HNMO.Integrity;
using HNMO.Persistence.AdminAuth;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Components.EasyForm;
using HNMO.Web.AdminPanel.Properties;
using HNMO.Web.Shared.Components.Form.Modal;
using HNMO.Web.Shared.Components.Modal;
using HNMO.Web.Shared.Components.Toast;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;

/// <summary>
/// Manages the users which are allowed to log into the admin panel.
/// </summary>
public class AdminUserManagementService
{
    private readonly UserManager<AdminUser> _userManager;
    private readonly IAdminUserRepository _repository;
    private readonly AuthenticatorSetupService _authenticatorSetupService;
    private readonly AdminUserAvailabilityService _userAvailability;
    private readonly IModalService _modalService;
    private readonly IToastService _toastService;
    private readonly AdminPanelSetupMode _setupMode;
    private readonly IHttpContextAccessor? _httpContextAccessor;
    private readonly IAdminUserExternalLoginRepository? _externalLogins;
    private readonly IAdminAuditRepository? _auditRepository;

    /// <summary>
    /// Initializes a new instance of the <see cref="AdminUserManagementService"/> class.
    /// </summary>
    /// <param name="userManager">The user manager.</param>
    /// <param name="repository">The repository of the stored users.</param>
    /// <param name="authenticatorSetupService">The authenticator setup service.</param>
    /// <param name="userAvailability">The service which knows whether any user exists.</param>
    /// <param name="modalService">The modal service.</param>
    /// <param name="toastService">The toast service.</param>
    /// <param name="setupMode">The setup mode, whose API keys the first user disables.</param>
    /// <param name="httpContextAccessor">Optional HTTP context accessor to identify the acting user.</param>
    /// <param name="externalLogins">Optional repository for isolated Google external login links and invites.</param>
    /// <param name="auditRepository">Optional append-only admin audit repository.</param>
    public AdminUserManagementService(
        UserManager<AdminUser> userManager,
        IAdminUserRepository repository,
        AuthenticatorSetupService authenticatorSetupService,
        AdminUserAvailabilityService userAvailability,
        IModalService modalService,
        IToastService toastService,
        AdminPanelSetupMode setupMode,
        IHttpContextAccessor? httpContextAccessor = null,
        IAdminUserExternalLoginRepository? externalLogins = null,
        IAdminAuditRepository? auditRepository = null)
    {
        this._userManager = userManager;
        this._repository = repository;
        this._authenticatorSetupService = authenticatorSetupService;
        this._userAvailability = userAvailability;
        this._modalService = modalService;
        this._toastService = toastService;
        this._setupMode = setupMode;
        this._httpContextAccessor = httpContextAccessor;
        this._externalLogins = externalLogins;
        this._auditRepository = auditRepository;
    }

    /// <summary>
    /// Gets all stored users.
    /// </summary>
    /// <returns>All stored users.</returns>
    public async Task<IList<AdminUser>> GetUsersAsync()
    {
        return await this._repository.GetAllAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// Gets external Google login and invitation records keyed by <see cref="AdminUser.Id"/>.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Lookup dictionary of external login records.</returns>
    public async Task<IReadOnlyDictionary<Guid, AdminUserExternalLogin>> GetExternalLoginsAsync(CancellationToken cancellationToken = default)
    {
        if (this._externalLogins is null || this._externalLogins is UnavailableAdminUserExternalLoginRepository)
        {
            return new Dictionary<Guid, AdminUserExternalLogin>();
        }

        var items = await this._externalLogins.GetAllAsync(ExternalLoginProviders.Google, cancellationToken).ConfigureAwait(false);
        return items.ToDictionary(item => item.AdminUserId);
    }

    /// <summary>
    /// Creates or updates an explicit pending Google Sign-In invitation for <paramref name="user"/>.
    /// Always requires the acting administrator's password or 6-digit TOTP code.
    /// </summary>
    /// <param name="user">Target admin user.</param>
    /// <param name="email">Exact Google email address allowed to claim the invite.</param>
    /// <param name="actorReauthSecret">Actor's password or 6-digit TOTP code.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><see langword="true"/> when the invite succeeded; otherwise <see langword="false"/>.</returns>
    public async Task<bool> InviteGoogleAsync(
        AdminUser user,
        string email,
        string? actorReauthSecret = null,
        CancellationToken cancellationToken = default)
    {
        if (!this.EnsureIsEditable(user) || !await this.EnsureMayChangeHostAsync(user).ConfigureAwait(false))
        {
            return false;
        }

        if (this._externalLogins is null || this._externalLogins is UnavailableAdminUserExternalLoginRepository)
        {
            this._toastService.ShowError(Resources.GoogleInviteStorageUnavailable);
            return false;
        }

        if (!await this.VerifyActingAdminSecretAsync(actorReauthSecret).ConfigureAwait(false))
        {
            this._toastService.ShowError(Resources.AdminUsersReauthRequired);
            return false;
        }

        Guid.TryParse(this._httpContextAccessor?.HttpContext?.User?.FindFirstValue(ClaimTypes.NameIdentifier), out var actorId);
        var result = await this._externalLogins.CreateInviteAsync(
            user.Id,
            ExternalLoginProviders.Google,
            email,
            actorId,
            cancellationToken).ConfigureAwait(false);

        switch (result.Status)
        {
            case AdminExternalLoginMutationStatus.Succeeded:
                await this.WriteExternalAuthAuditAsync(
                    "admin_auth_google_invited",
                    new { targetUserId = user.Id, email = AdminGoogleAuthService.MaskEmail(email) },
                    "Succeeded",
                    new { invited = true },
                    cancellationToken).ConfigureAwait(false);
                this._toastService.ShowSuccess(Resources.GoogleInviteCreated);
                return true;
            case AdminExternalLoginMutationStatus.InvalidEmail:
                this._toastService.ShowError(Resources.GoogleInviteInvalidEmail);
                return false;
            case AdminExternalLoginMutationStatus.EmailInUse:
            case AdminExternalLoginMutationStatus.AlreadyLinked:
                this._toastService.ShowError(Resources.GoogleInviteEmailInUse);
                return false;
            default:
                this._toastService.ShowError(Resources.GoogleInviteStorageUnavailable);
                return false;
        }
    }

    /// <summary>
    /// Unlinks any Google login or pending invitation from <paramref name="user"/> and rotates its security stamp.
    /// Always requires the acting administrator's password or 6-digit TOTP code.
    /// </summary>
    /// <param name="user">Target admin user.</param>
    /// <param name="actorReauthSecret">Actor's password or 6-digit TOTP code.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><see langword="true"/> when a link or invite was removed; otherwise <see langword="false"/>.</returns>
    public async Task<bool> UnlinkGoogleAsync(
        AdminUser user,
        string? actorReauthSecret = null,
        CancellationToken cancellationToken = default)
    {
        if (!this.EnsureIsEditable(user) || !await this.EnsureMayChangeHostAsync(user).ConfigureAwait(false))
        {
            return false;
        }

        if (this._externalLogins is null || this._externalLogins is UnavailableAdminUserExternalLoginRepository)
        {
            this._toastService.ShowError(Resources.GoogleInviteStorageUnavailable);
            return false;
        }

        if (!await this.VerifyActingAdminSecretAsync(actorReauthSecret).ConfigureAwait(false))
        {
            this._toastService.ShowError(Resources.AdminUsersReauthRequired);
            return false;
        }

        var actorName = await this.ResolveActorLoginNameAsync(cancellationToken).ConfigureAwait(false);
        var removed = await this._externalLogins.UnlinkAsync(
            user.Id,
            ExternalLoginProviders.Google,
            actorName,
            cancellationToken).ConfigureAwait(false);
        if (!removed)
        {
            return false;
        }

        await this.WriteExternalAuthAuditAsync(
            "admin_auth_google_unlinked",
            new { targetUserId = user.Id },
            "Succeeded",
            new { unlinked = true },
            cancellationToken).ConfigureAwait(false);
        this._toastService.ShowSuccess(Resources.GoogleUnlinkedSuccess);
        return true;
    }

    /// <summary>
    /// Creates a new user, asking for its data in a modal dialog.
    /// </summary>
    /// <returns><c>true</c>, if a user has been created; otherwise, <c>false</c>.</returns>
    /// <remarks>
    /// The first user ends the setup mode, in which anybody who reached the admin panel could
    /// create API keys. So it disables the keys which exist at that time.
    /// </remarks>
    public async Task<bool> CreateNewInModalDialogAsync()
    {
        if (!HostFeatureSource.IsAllowed(HostFeatureKeys.AdminTeam) && !await this._setupMode.IsActiveAsync().ConfigureAwait(false))
        {
            // The first admin can always be made, and the ones who are there can always be changed and removed.
            this._toastService.ShowError(EventText.L("More admins are switched off for this server.", "Thêm admin đang tắt cho máy chủ này."));
            return false;
        }

        var input = new UserCreationParameters();
        var parameters = new ModalParameters();
        parameters.Add(nameof(ModalCreateNew<UserCreationParameters>.Item), input);
        var modal = this._modalService.Show<ModalCreateNew<UserCreationParameters>>(Resources.CreateUser, parameters, new ModalOptions { DisableBackgroundCancel = true });
        var result = await modal.Result.ConfigureAwait(false);
        if (result.Cancelled)
        {
            return false;
        }

        var user = new AdminUser
        {
            LoginName = input.LoginName,
            Roles = input.Role.ToString(),
        };

        var endsSetupMode = await this._setupMode.IsActiveAsync().ConfigureAwait(false);
        var identityResult = await this._userManager.CreateAsync(user, input.Password).ConfigureAwait(false);
        if (!identityResult.Succeeded)
        {
            this._toastService.ShowError(string.Join(' ', identityResult.Errors.Select(e => e.Description)));
            return false;
        }

        this._userAvailability.NotifyUserCreated();
        this._toastService.ShowSuccess(Resources.UserCreated);
        if (endsSetupMode && await this._setupMode.DisableApiKeysAsync().ConfigureAwait(false) is var disabledKeys and > 0)
        {
            this._toastService.ShowWarning(string.Format(Resources.ApiKeysOfSetupModeDisabled, disabledKeys));
        }

        return true;
    }

    /// <summary>
    /// Changes the password of the specified user, asking for the new one in a modal dialog.
    /// </summary>
    /// <param name="user">The user.</param>
    /// <returns><c>true</c>, if the password has been changed; otherwise, <c>false</c>.</returns>
    public async Task<bool> ChangePasswordInModalDialogAsync(AdminUser user)
    {
        if (!this.EnsureIsEditable(user))
        {
            return false;
        }

        var input = new PasswordChangeParameters();
        var parameters = new ModalParameters();
        parameters.Add(nameof(ModalCreateNew<PasswordChangeParameters>.Item), input);
        var modal = this._modalService.Show<ModalCreateNew<PasswordChangeParameters>>(Resources.ChangePassword, parameters, new ModalOptions { DisableBackgroundCancel = true });
        var result = await modal.Result.ConfigureAwait(false);
        if (result.Cancelled)
        {
            return false;
        }

        // K3: checked right before the change, so nothing between the dialog and the save can skip it.
        if (!await this.EnsureMayChangeHostAsync(user).ConfigureAwait(false))
        {
            return false;
        }

        var token = await this._userManager.GeneratePasswordResetTokenAsync(user).ConfigureAwait(false);
        var identityResult = await this._userManager.ResetPasswordAsync(user, token, input.Password).ConfigureAwait(false);
        if (!identityResult.Succeeded)
        {
            this._toastService.ShowError(string.Join(' ', identityResult.Errors.Select(e => e.Description)));
            return false;
        }

        this._toastService.ShowSuccess(Resources.PasswordChanged);
        return true;
    }

    /// <summary>
    /// Assigns the specified role to the specified user.
    /// </summary>
    /// <param name="user">The user.</param>
    /// <param name="role">The role.</param>
    /// <param name="actorReauthSecret">Actor's password or 6-digit TOTP when changing Administrator access.</param>
    public async Task SetRoleAsync(AdminUser user, string role, string? actorReauthSecret = null)
    {
        if (!this.EnsureIsEditable(user) || !await this.EnsureMayChangeHostAsync(user).ConfigureAwait(false))
        {
            return;
        }

        var wasAdmin = AdminRoles.HasAdministrator(user.Roles);
        var willBeAdmin = AdminRoles.HasAdministrator(role);
        if (wasAdmin != willBeAdmin && !await this.VerifyActingAdminSecretAsync(actorReauthSecret).ConfigureAwait(false))
        {
            this._toastService.ShowError(Resources.AdminUsersReauthRequired);
            return;
        }

        var outcome = await this._repository.TrySetRoleAsync(user.Id, role).ConfigureAwait(false);
        switch (outcome)
        {
            case AdminUserMutationResult.Succeeded:
                user.Roles = role;
                break;
            case AdminUserMutationResult.LastAdministrator:
                this._toastService.ShowError(Resources.AdminUsersLastAdministrator);
                break;
            case AdminUserMutationResult.NotFound:
                this._toastService.ShowError(Resources.AdminUsersNoLongerExists);
                break;
        }
    }

    /// <summary>
    /// Removes the second factor of the specified user, e.g. when it lost its authenticator app.
    /// </summary>
    /// <param name="user">The user.</param>
    public async Task ResetTwoFactorAsync(AdminUser user)
    {
        if (!this.EnsureIsEditable(user) || !await this.EnsureMayChangeHostAsync(user).ConfigureAwait(false))
        {
            return;
        }

        await this._authenticatorSetupService.DisableAsync(user).ConfigureAwait(false);
        this._toastService.ShowSuccess(Resources.TwoFactorResetForUser);
    }

    /// <summary>
    /// Deletes the specified user.
    /// </summary>
    /// <param name="user">The user.</param>
    /// <returns><c>true</c>, if the user has been deleted; otherwise, <c>false</c>.</returns>
    public async Task<bool> DeleteAsync(AdminUser user)
    {
        if (!this.EnsureIsEditable(user) || !await this.EnsureMayChangeHostAsync(user).ConfigureAwait(false))
        {
            return false;
        }

        Guid? actingUserId = Guid.TryParse(this._httpContextAccessor?.HttpContext?.User?.FindFirstValue(ClaimTypes.NameIdentifier), out var parsedId)
            ? parsedId
            : null;
        var outcome = await this._repository.TryDeleteAsync(user.Id, actingUserId).ConfigureAwait(false);
        switch (outcome)
        {
            case AdminUserMutationResult.LastAdministrator:
                this._toastService.ShowError(Resources.CannotDeleteLastUser);
                return false;
            case AdminUserMutationResult.CannotDeleteSelf:
                this._toastService.ShowError(Resources.AdminUsersCannotDeleteSelf);
                return false;
            case AdminUserMutationResult.NotFound:
                this._toastService.ShowError(Resources.AdminUsersNoLongerExists);
                return false;
        }

        this._userAvailability.Invalidate();
        this._toastService.ShowSuccess(Resources.UserDeleted);
        return true;
    }

    /// <summary>Verifies the acting user's own password or valid 2FA code for high-privilege changes.</summary>
    /// <param name="secret">Password or 6-digit TOTP code.</param>
    /// <returns><c>true</c> if verified.</returns>
    public ValueTask<bool> VerifyActorReauthAsync(string? secret) => this.VerifyActingAdminSecretAsync(secret);

    private async ValueTask<bool> VerifyActingAdminSecretAsync(string? secret)
    {
        if (string.IsNullOrWhiteSpace(secret))
        {
            return false;
        }

        var actorId = this._httpContextAccessor?.HttpContext?.User?.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!Guid.TryParse(actorId, out var id))
        {
            return false;
        }

        var actor = await this._userManager.FindByIdAsync(id.ToString()).ConfigureAwait(false);
        if (actor is null || actor.IsDisabled)
        {
            return false;
        }

        if (await this._userManager.IsLockedOutAsync(actor).ConfigureAwait(false))
        {
            return false;
        }

        if (await this._userManager.CheckPasswordAsync(actor, secret).ConfigureAwait(false))
        {
            await this._userManager.ResetAccessFailedCountAsync(actor).ConfigureAwait(false);
            return true;
        }

        var normalizedCode = secret.Replace(" ", string.Empty).Replace("-", string.Empty);
        if (actor.IsTwoFactorEnabled
            && await this._userManager.VerifyTwoFactorTokenAsync(actor, this._userManager.Options.Tokens.AuthenticatorTokenProvider, normalizedCode).ConfigureAwait(false))
        {
            var key = await this._userManager.GetAuthenticatorKeyAsync(actor).ConfigureAwait(false);
            var step = key is null ? null : AuthenticatorTimeStep.FindStep(key, normalizedCode, AuthenticatorTimeStep.GetStep(DateTimeOffset.UtcNow));
            if (step is { } validStep && await this._repository.TryAdvanceTotpStepAsync(actor.Id, validStep).ConfigureAwait(false))
            {
                await this._userManager.ResetAccessFailedCountAsync(actor).ConfigureAwait(false);
                return true;
            }
        }

        await this._userManager.AccessFailedAsync(actor).ConfigureAwait(false);
        return false;
    }

    private async ValueTask<string> ResolveActorLoginNameAsync(CancellationToken cancellationToken)
    {
        var identityName = this._httpContextAccessor?.HttpContext?.User?.Identity?.Name;
        if (!string.IsNullOrWhiteSpace(identityName))
        {
            return identityName.Trim();
        }

        var actorId = this._httpContextAccessor?.HttpContext?.User?.FindFirstValue(ClaimTypes.NameIdentifier);
        if (Guid.TryParse(actorId, out var id))
        {
            var actor = await this._repository.GetByIdAsync(id, cancellationToken).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(actor?.LoginName))
            {
                return actor.LoginName;
            }
        }

        return "admin";
    }

    /// <summary>
    /// K3: the host account (bound by its id) can only be changed by the host: another Administrator can't reset its
    /// password or second factor, change its role, or delete it to create the login again.
    /// </summary>
    /// <param name="user">The admin user to change.</param>
    /// <returns><see langword="true"/> when the change may go ahead; otherwise an error toast was shown.</returns>
    public async ValueTask<bool> EnsureMayChangeHostAsync(AdminUser user)
    {
        Guid? actingUserId = Guid.TryParse(this._httpContextAccessor?.HttpContext?.User?.FindFirstValue(ClaimTypes.NameIdentifier), out var parsedId)
            ? parsedId
            : null;
        if (await HNMO.Web.AdminPanel.Operations.AdminGiftAuthorityService.MayChangeAdminUserAsync(user.Id, actingUserId, this._repository).ConfigureAwait(false))
        {
            return true;
        }

        this._toastService.ShowError(Resources.AdminUsersHostOnly);
        return false;
    }

    private bool EnsureIsEditable(AdminUser user)
    {
        if (BootstrapAdminUserProvider.IsBootstrapUser(user))
        {
            this._toastService.ShowError(Resources.CannotModifyBootstrapUser);
            return false;
        }

        return true;
    }

    private async Task WriteExternalAuthAuditAsync(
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

        var actorId = this._httpContextAccessor?.HttpContext?.User?.FindFirstValue(ClaimTypes.NameIdentifier) ?? "admin";
        var actorName = this._httpContextAccessor?.HttpContext?.User?.Identity?.Name ?? actorId;
        var entryId = Guid.NewGuid();
        await this._auditRepository.AddAsync(
            new AdminAuditEntry
            {
                Id = entryId,
                StartedAt = DateTime.UtcNow,
                PrincipalId = actorId,
                PrincipalName = actorName,
                Frontend = "panel",
                Operation = operation,
                ArgumentsJson = JsonSerializer.Serialize(arguments),
                Outcome = "Pending",
            },
            cancellationToken).ConfigureAwait(false);
        await this._auditRepository.CompleteAsync(entryId, outcome, JsonSerializer.Serialize(result), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The parameters to create a new user.
    /// </summary>
    [SuppressMessage("ReSharper", "UnusedAutoPropertyAccessor.Local", Justification = "Used by data binding.")]
    private class UserCreationParameters
    {
        [Display(ResourceType = typeof(Web.Shared.Properties.Resources), Name = nameof(Web.Shared.Properties.Resources.UserCreationParameters_LoginName_Name))]
        [MaxLength(100)]
        [MinLength(3)]
        [Required]
        public string LoginName { get; set; } = string.Empty;

        [Display(ResourceType = typeof(Web.Shared.Properties.Resources), Name = nameof(Web.Shared.Properties.Resources.UserCreationParameters_Password_Name))]
        [MaxLength(100)]
        [MinLength(12)]
        [Required]
        [Secret]
        public string Password { get; set; } = string.Empty;

        [Display(ResourceType = typeof(Resources), Name = nameof(Resources.Role))]
        [Required]
        public AdminRole Role { get; set; } = AdminRole.Administrator;
    }

    /// <summary>
    /// The parameters to change the password of a user.
    /// </summary>
    [SuppressMessage("ReSharper", "UnusedAutoPropertyAccessor.Local", Justification = "Used by data binding.")]
    private class PasswordChangeParameters
    {
        [Display(ResourceType = typeof(Web.Shared.Properties.Resources), Name = nameof(Web.Shared.Properties.Resources.UserCreationParameters_Password_Name))]
        [MaxLength(100)]
        [MinLength(12)]
        [Required]
        [Secret]
        public string Password { get; set; } = string.Empty;
    }
}
