// <copyright file="TeamPermissions.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Pages;

using System.Globalization;
using System.Security.Claims;
using HNMO.Persistence.AdminAuth;
using HNMO.Web.AdminPanel.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;

/// <summary>
/// Code-behind for <see cref="TeamPermissions"/> (<c>/team</c>): Members, Roles &amp; permissions, and API keys.
/// </summary>
public partial class TeamPermissions : ComponentBase
{
    private readonly bool _isVi = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase);
    private string _tab = "members";
    private string _reauthSecret = string.Empty;
    private string _statusMessage = string.Empty;
    private bool _statusError;
    private string? _newSecretKey;
    private IList<AdminUser> _users = [];
    private IReadOnlyList<AdminRbacRoleSummary> _roles = [];
    private IList<AdminUserRole> _userRoles = [];
    private IList<ApiKey> _keys = [];

    /// <summary>Gets or sets the RBAC service.</summary>
    [Inject]
    public IAdminRbacService RbacService { get; set; } = null!;

    /// <summary>Gets or sets the user management service.</summary>
    [Inject]
    public AdminUserManagementService UserManagementService { get; set; } = null!;

    /// <summary>Gets or sets the API key management service.</summary>
    [Inject]
    public ApiKeyManagementService ApiKeyManagementService { get; set; } = null!;

    /// <summary>Gets or sets the authentication state provider.</summary>
    [Inject]
    public AuthenticationStateProvider AuthStateProvider { get; set; } = null!;

    /// <inheritdoc />
    protected override async Task OnInitializedAsync()
    {
        await this.ReloadAsync().ConfigureAwait(true);
    }

    private string L(string en, string vi) => this._isVi ? vi : en;

    private async Task ReloadAsync()
    {
        this._users = await this.UserManagementService.GetUsersAsync().ConfigureAwait(true);
        this._roles = await this.RbacService.GetRolesAsync().ConfigureAwait(true);
        this._userRoles = (await this.RbacService.GetUserRolesAsync().ConfigureAwait(true)).ToList();
        this._keys = await this.ApiKeyManagementService.GetKeysAsync().ConfigureAwait(true);
    }

    private bool UserHasRole(Guid userId, Guid roleId, string csvRoles, string roleName)
    {
        if (this._userRoles.Any(ur => ur.UserId == userId))
        {
            return this._userRoles.Any(ur => ur.UserId == userId && ur.RoleId == roleId);
        }

        return csvRoles.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Any(r => string.Equals(r, roleName, StringComparison.OrdinalIgnoreCase));
    }

    private async Task<(string Id, string Name, bool IsAdmin, IReadOnlyDictionary<string, AdminPermissionLevel> Perms)> GetActorAsync()
    {
        var state = await this.AuthStateProvider.GetAuthenticationStateAsync().ConfigureAwait(false);
        var user = state.User;
        var id = user.FindFirstValue(ClaimTypes.NameIdentifier) ?? string.Empty;
        var name = user.Identity?.Name ?? "admin";
        var isAdmin = user.IsInRole(AdminRoles.Administrator);
        if (Guid.TryParse(id, out var userId))
        {
            var rbacState = await this.RbacService.GetUserEffectiveStateAsync(userId).ConfigureAwait(true);
            var isAdminFromDb = rbacState.Roles.Any(r => r.Equals(AdminRoles.Administrator, StringComparison.OrdinalIgnoreCase)) || isAdmin;
            if (rbacState.Permissions.Count > 0 || rbacState.Roles.Count > 0)
            {
                return (id, name, isAdminFromDb, rbacState.Permissions);
            }
        }

        return (id, name, isAdmin, AdminPermissionRegistry.GetPermissions(user));
    }

    private async Task CreateUserAsync()
    {
        if (await this.UserManagementService.CreateNewInModalDialogAsync().ConfigureAwait(true))
        {
            await this.ReloadAsync().ConfigureAwait(true);
        }
    }

    private async Task DeleteUserAsync(AdminUser user)
    {
        if (await this.UserManagementService.DeleteAsync(user).ConfigureAwait(true))
        {
            await this.ReloadAsync().ConfigureAwait(true);
        }
    }

    private async Task ToggleUserRoleAsync(AdminUser user, AdminRbacRole role)
    {
        var currentIds = this._userRoles.Where(ur => ur.UserId == user.Id).Select(ur => ur.RoleId).ToHashSet();
        var hadRole = currentIds.Contains(role.Id);
        if (!currentIds.Remove(role.Id))
        {
            currentIds.Add(role.Id);
        }

        var adminChangeAuthorized = true;
        if (string.Equals(role.Name, AdminRoles.Administrator, StringComparison.OrdinalIgnoreCase) || (hadRole && AdminRoles.HasAdministrator(user.Roles)))
        {
            if (string.IsNullOrWhiteSpace(this._reauthSecret)
                || !await this.UserManagementService.VerifyActorReauthAsync(this._reauthSecret).ConfigureAwait(true))
            {
                this._statusError = true;
                this._statusMessage = this.L("Invalid or missing password / 2FA code for Administrator change.", "Mật khẩu hoặc mã 2FA không đúng hoặc bị thiếu khi đổi quyền Quản trị viên.");
                return;
            }
        }

        var (actorId, actorName, isAdmin, perms) = await this.GetActorAsync().ConfigureAwait(true);
        var res = await this.RbacService.AssignUserRolesAsync(user.Id, currentIds.ToList(), actorId, actorName, isAdmin, perms, adminChangeAuthorized).ConfigureAwait(true);
        this.ApplyResult(res);
        await this.ReloadAsync().ConfigureAwait(true);
    }

    private async Task CopyTemplateAsync(AdminRoleTemplate template)
    {
        var (actorId, actorName, isAdmin, perms) = await this.GetActorAsync().ConfigureAwait(true);
        var uniqueName = $"{template.NameEn} ({DateTime.UtcNow:HHmmss})";
        var res = await this.RbacService.CreateRoleAsync(uniqueName, $"Copied from {template.NameEn}", template.Grants, actorId, actorName, isAdmin, perms).ConfigureAwait(true);
        this.ApplyResult(res);
        await this.ReloadAsync().ConfigureAwait(true);
    }

    private async Task SetRolePermissionAsync(AdminRbacRoleSummary summary, string permId, AdminPermissionLevel level)
    {
        var updated = new Dictionary<string, AdminPermissionLevel>(summary.Grants, StringComparer.Ordinal) { [permId] = level };
        var (actorId, actorName, isAdmin, perms) = await this.GetActorAsync().ConfigureAwait(true);
        var res = await this.RbacService.UpdateRoleGrantsAsync(summary.Role.Id, updated, actorId, actorName, isAdmin, perms).ConfigureAwait(true);
        this.ApplyResult(res);
        await this.ReloadAsync().ConfigureAwait(true);
    }

    private async Task DeleteRoleAsync(Guid roleId)
    {
        var (actorId, actorName, _, _) = await this.GetActorAsync().ConfigureAwait(true);
        var res = await this.RbacService.DeleteRoleAsync(roleId, actorId, actorName).ConfigureAwait(true);
        this.ApplyResult(res);
        await this.ReloadAsync().ConfigureAwait(true);
    }

    private async Task CreateApiKeyAsync()
    {
        this._newSecretKey = await this.ApiKeyManagementService.CreateNewInModalDialogAsync().ConfigureAwait(true);
        await this.ReloadAsync().ConfigureAwait(true);
    }

    private async Task EditKeyToolsAsync(ApiKey key)
    {
        if (await this.ApiKeyManagementService.EditToolGroupsAsync(key).ConfigureAwait(true))
        {
            await this.ReloadAsync().ConfigureAwait(true);
        }
    }

    private async Task RotateKeyAsync(ApiKey key)
    {
        this._newSecretKey = await this.ApiKeyManagementService.RotateAsync(key).ConfigureAwait(true);
        await this.ReloadAsync().ConfigureAwait(true);
    }

    private async Task RevokeKeyAsync(ApiKey key)
    {
        if (await this.ApiKeyManagementService.DeleteAsync(key).ConfigureAwait(true))
        {
            await this.ReloadAsync().ConfigureAwait(true);
        }
    }

    private void ApplyResult(RbacMutationResult res)
    {
        this._statusError = res.Status != RbacMutationStatus.Succeeded;
        this._statusMessage = res.Status == RbacMutationStatus.Succeeded
            ? this.L("Saved.", "Đã lưu.")
            : (res.Error ?? res.Status.ToString());
    }
}
