// <copyright file="AdminUsers.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Pages;

using System.Globalization;
using HNMO.Persistence.AdminAuth;
using HNMO.Web.AdminPanel.Services;
using Microsoft.AspNetCore.Components;

/// <summary>
/// The page which manages the users of the admin panel.
/// </summary>
public partial class AdminUsers
{
    private IList<AdminUser> _users = new List<AdminUser>();
    private IReadOnlyDictionary<Guid, AdminUserExternalLogin> _externalLogins = new Dictionary<Guid, AdminUserExternalLogin>();
    private string _reauthSecret = string.Empty;
    private string? _invitingGoogleUser;
    private string _inviteGoogleEmail = string.Empty;
    private bool _isLoading = true;
    private bool _isCreationRequestHandled;

    /// <summary>
    /// Gets the relative url of this page which directly opens the dialog to create a user.
    /// </summary>
    public static string CreateUserUrl => "users?create=true";

    /// <summary>
    /// Gets or sets a value indicating whether the dialog to create a user should be opened right away.
    /// </summary>
    [Parameter]
    [SupplyParameterFromQuery(Name = "create")]
    public bool OpenCreationDialog { get; set; }

    [Inject]
    private AdminUserManagementService UserManagementService { get; set; } = null!;

    [Inject]
    private NavigationManager NavigationManager { get; set; } = null!;

    /// <inheritdoc />
    protected override async Task OnInitializedAsync()
    {
        await base.OnInitializedAsync().ConfigureAwait(true);
        await this.ReloadAsync().ConfigureAwait(true);
    }

    /// <inheritdoc />
    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        await base.OnAfterRenderAsync(firstRender).ConfigureAwait(true);
        if (!firstRender || !this.OpenCreationDialog || this._isCreationRequestHandled)
        {
            return;
        }

        this._isCreationRequestHandled = true;

        // Remove the parameter again, so a reload of the page doesn't open the dialog a second time.
        this.NavigationManager.NavigateTo(
            this.NavigationManager.GetUriWithQueryParameter("create", (bool?)null),
            replace: true);
        await this.OnCreateNewAsync().ConfigureAwait(true);
    }

    private static string L(string en, string vi)
        => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase) ? vi : en;

    private async Task ReloadAsync()
    {
        this._isLoading = true;
        try
        {
            this._users = await this.UserManagementService.GetUsersAsync().ConfigureAwait(true);
            this._externalLogins = await this.UserManagementService.GetExternalLoginsAsync().ConfigureAwait(true);
        }
        finally
        {
            this._isLoading = false;
        }
    }

    private async Task OnInviteGoogleAsync(AdminUser user)
    {
        if (await this.UserManagementService.InviteGoogleAsync(user, this._inviteGoogleEmail, this._reauthSecret).ConfigureAwait(true))
        {
            this._invitingGoogleUser = null;
            this._inviteGoogleEmail = string.Empty;
            this._reauthSecret = string.Empty;
            await this.ReloadAsync().ConfigureAwait(true);
        }
    }

    private async Task OnUnlinkGoogleAsync(AdminUser user)
    {
        if (await this.UserManagementService.UnlinkGoogleAsync(user, this._reauthSecret).ConfigureAwait(true))
        {
            this._reauthSecret = string.Empty;
            await this.ReloadAsync().ConfigureAwait(true);
        }
    }

    private async Task OnCreateNewAsync()
    {
        if (await this.UserManagementService.CreateNewInModalDialogAsync().ConfigureAwait(true))
        {
            await this.ReloadAsync().ConfigureAwait(true);
        }
    }

    private async Task OnChangePasswordAsync(AdminUser user)
    {
        await this.UserManagementService.ChangePasswordInModalDialogAsync(user).ConfigureAwait(true);
    }

    private async Task OnResetTwoFactorAsync(AdminUser user)
    {
        await this.UserManagementService.ResetTwoFactorAsync(user).ConfigureAwait(true);
        await this.ReloadAsync().ConfigureAwait(true);
    }

    private async Task OnDeleteAsync(AdminUser user)
    {
        if (await this.UserManagementService.DeleteAsync(user).ConfigureAwait(true))
        {
            await this.ReloadAsync().ConfigureAwait(true);
        }
    }

    private async Task OnRoleChangedAsync(AdminUser user, string? role)
    {
        if (string.IsNullOrEmpty(role) || role == user.Roles)
        {
            return;
        }

        await this.UserManagementService.SetRoleAsync(user, role).ConfigureAwait(true);
        await this.ReloadAsync().ConfigureAwait(true);
    }
}
