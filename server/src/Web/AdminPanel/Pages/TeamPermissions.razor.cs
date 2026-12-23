// <copyright file="TeamPermissions.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Pages;

using Microsoft.Extensions.Logging;

using System.Globalization;
using System.Security.Claims;
using System.Text.Json;
using HNMO.Interfaces;
using HNMO.Persistence.AdminAuth;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Properties;
using HNMO.Web.AdminPanel.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.DependencyInjection;

/// <summary>
/// Code-behind for <see cref="TeamPermissions"/> (<c>/team</c>): Members, Roles &amp; permissions, and API keys.
/// </summary>
public partial class TeamPermissions : ComponentBase
{
    [Inject]
    private ILogger<TeamPermissions> Logger { get; set; } = null!;

    private string _tab = "members";
    private string _reauthSecret = string.Empty;
    private bool _isLoading = true;
    private bool _loadStarted;
    private bool _teamUnavailable;
    private string _statusMessage = string.Empty;
    private bool _statusError;
    private string? _newSecretKey;
    private IList<AdminUser> _users = [];
    private IReadOnlyDictionary<Guid, AdminUserExternalLogin> _externalLogins = new Dictionary<Guid, AdminUserExternalLogin>();
    private string? _invitingGoogleUser;
    private string _inviteGoogleEmail = string.Empty;
    private IReadOnlyList<AdminRbacRoleSummary> _roles = [];
    private IList<AdminUserRole> _userRoles = [];
    private IList<ApiKey> _keys = [];
    private bool _isCurrentHost;
    private string _currentLoginName = string.Empty;
    private bool _giftBoundByDefault = true;
    private bool _gmItemChatCommandEnabled;
    private int _giftAutoUnbindDays;
    private List<GiftDelegateRule> _delegates = [];
    private string _delegateLogin = string.Empty;
    private int? _delegateDailyItems;
    private int? _delegateDailyCoins;
    private long? _delegateDailyZen;
    private long? _delegateDailyPoints;
    private string _delegateGameAccounts = string.Empty;
    private string _hostGameAccounts = string.Empty;
    private string _unbindSerial = string.Empty;
    private string _unbindReason = string.Empty;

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

    /// <summary>Gets or sets the service provider.</summary>
    [Inject]
    public IServiceProvider ServiceProvider { get; set; } = null!;

    /// <inheritdoc />
    protected override Task OnInitializedAsync() => Task.CompletedTask;

    /// <inheritdoc />
    protected override Task OnAfterRenderAsync(bool firstRender)
    {
        if (firstRender && !this._loadStarted)
        {
            this._loadStarted = true;
            _ = this.LoadInitialAsync();
        }

        return Task.CompletedTask;
    }

    private async Task LoadInitialAsync()
    {
        try
        {
            await this.ReloadAsync().ConfigureAwait(true);
            this._teamUnavailable = false;
        }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException)
        {
            this._teamUnavailable = true;
            this._statusError = true;
            this._statusMessage = this.L(
                "Admin account storage is unavailable in this mode; team management is disabled.",
                "Kho lưu tài khoản quản trị chưa khả dụng ở chế độ này; không thể quản lý nhóm.");
        }
        catch (Exception ex)
        {
            this._teamUnavailable = true;
            this._statusError = true;
            this._statusMessage = AdminHostError.ForHost(ex, this.Logger, "TeamPermissions.LoadInitialAsync failed");
        }
        finally
        {
            this._isLoading = false;
            await this.InvokeAsync(this.StateHasChanged).ConfigureAwait(true);
        }
    }

    private static bool IsVi =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase);

    private string L(string en, string vi) => IsVi ? vi : en;

    private async Task ReloadAsync()
    {
        this._users = await this.UserManagementService.GetUsersAsync().ConfigureAwait(true);
        this._externalLogins = await this.UserManagementService.GetExternalLoginsAsync().ConfigureAwait(true);
        this._roles = await this.RbacService.GetRolesAsync().ConfigureAwait(true);
        this._userRoles = (await this.RbacService.GetUserRolesAsync().ConfigureAwait(true)).ToList();
        this._keys = await this.ApiKeyManagementService.GetKeysAsync().ConfigureAwait(true);

        var auth = await this.AuthStateProvider.GetAuthenticationStateAsync().ConfigureAwait(true);
        this._currentLoginName = auth.User.Identity?.Name ?? string.Empty;
        var hostSettings = AdminGiftAuthorityService.LoadHostSettings();
        this._giftBoundByDefault = hostSettings.GiftBoundByDefault;
        this._gmItemChatCommandEnabled = hostSettings.GmItemChatCommandEnabled;
        this._giftAutoUnbindDays = hostSettings.GiftAutoUnbindDays;
        this._hostGameAccounts = string.Join(", ", hostSettings.HostGameAccounts);
        this._delegates = hostSettings.GiftDelegates.ToList();
        // K3: the same host check the server uses (no "admin"-name fallback; an unset host is the first administrator).
        this._isCurrentHost = await AdminGiftAuthorityService.IsHostAsync(
            this._currentLoginName,
            auth.User.FindFirstValue(ClaimTypes.NameIdentifier),
            this.ServiceProvider.GetService<IAdminUserRepository>(),
            hostSettings).ConfigureAwait(true);
    }

    /// <summary>Re-checks on the server that the caller is the host, right before a host-only change.</summary>
    private async Task<bool> RequireHostAsync()
    {
        var auth = await this.AuthStateProvider.GetAuthenticationStateAsync().ConfigureAwait(true);
        var name = auth.User.Identity?.Name ?? string.Empty;
        var isHost = await AdminGiftAuthorityService.IsHostAsync(
            name,
            auth.User.FindFirstValue(ClaimTypes.NameIdentifier),
            this.ServiceProvider.GetService<IAdminUserRepository>()).ConfigureAwait(true);
        if (!isHost)
        {
            this._isCurrentHost = false;
            this._statusError = true;
            this._statusMessage = this.L("Only the host account can change gift authority.", "Chỉ tài khoản chủ server mới được đổi quyền tặng quà.");
        }

        return isHost;
    }

    /// <summary>Writes a succeeded entry to the hash-chained admin audit.</summary>
    private async Task AuditAsync(string operation, object arguments)
    {
        if (this.ServiceProvider.GetService<IAdminAuditRepository>() is not { } audit)
        {
            return;
        }

        var now = DateTime.UtcNow;
        await audit.AddAsync(new AdminAuditEntry
        {
            Id = Guid.NewGuid(),
            StartedAt = now,
            CompletedAt = now,
            PrincipalId = this._currentLoginName,
            PrincipalName = this._currentLoginName,
            Frontend = "AdminPanel",
            Operation = operation,
            ArgumentsJson = JsonSerializer.Serialize(arguments),
            ResultJson = """{"saved":true}""",
            Outcome = "Succeeded",
        }).ConfigureAwait(true);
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

    private async Task InviteGoogleAsync(AdminUser user)
    {
        if (!await this.UserManagementService.EnsureMayChangeHostAsync(user).ConfigureAwait(true))
        {
            this._statusError = true;
            this._statusMessage = Resources.AdminUsersHostOnly;
            return;
        }

        if (await this.UserManagementService.InviteGoogleAsync(user, this._inviteGoogleEmail, this._reauthSecret).ConfigureAwait(true))
        {
            this._invitingGoogleUser = null;
            this._inviteGoogleEmail = string.Empty;
            this._reauthSecret = string.Empty;
            this._statusError = false;
            this._statusMessage = Resources.GoogleInviteCreated;
            await this.ReloadAsync().ConfigureAwait(true);
        }
    }

    private async Task UnlinkGoogleAsync(AdminUser user)
    {
        if (!await this.UserManagementService.EnsureMayChangeHostAsync(user).ConfigureAwait(true))
        {
            this._statusError = true;
            this._statusMessage = Resources.AdminUsersHostOnly;
            return;
        }

        if (await this.UserManagementService.UnlinkGoogleAsync(user, this._reauthSecret).ConfigureAwait(true))
        {
            this._reauthSecret = string.Empty;
            this._statusError = false;
            this._statusMessage = Resources.GoogleUnlinkedSuccess;
            await this.ReloadAsync().ConfigureAwait(true);
        }
    }

    private async Task ToggleUserRoleAsync(AdminUser user, AdminRbacRole role)
    {
        // K3: only the host may change the host account's roles.
        if (!await this.UserManagementService.EnsureMayChangeHostAsync(user).ConfigureAwait(true))
        {
            this._statusError = true;
            this._statusMessage = this.L("Only the host can change the host account.", "Chỉ host mới được thay đổi tài khoản host.");
            return;
        }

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

    private async Task EditKeyExpiryAsync(ApiKey key)
    {
        if (await this.ApiKeyManagementService.EditExpiryAsync(key).ConfigureAwait(true))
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

    private async Task SaveGiftSettings()
    {
        if (!await this.RequireHostAsync().ConfigureAwait(true))
        {
            return;
        }

        var settings = AdminGiftAuthorityService.LoadHostSettings();
        settings.GiftBoundByDefault = this._giftBoundByDefault;
        settings.GmItemChatCommandEnabled = this._gmItemChatCommandEnabled;
        settings.GiftAutoUnbindDays = Math.Clamp(this._giftAutoUnbindDays, 0, 3650);
        this._giftAutoUnbindDays = settings.GiftAutoUnbindDays;
        settings.HostGameAccounts = ParseLogins(this._hostGameAccounts);
        this._hostGameAccounts = string.Join(", ", settings.HostGameAccounts);
        AdminGiftAuthorityService.SaveHostSettings(settings);
        HNMO.Interfaces.GiftItemRegistry.RefreshSettings();
        await this.AuditAsync("gift_settings_save", new { giftBoundByDefault = settings.GiftBoundByDefault, gmItemChatCommandEnabled = settings.GmItemChatCommandEnabled, giftAutoUnbindDays = settings.GiftAutoUnbindDays, hostGameAccounts = settings.HostGameAccounts }).ConfigureAwait(true);
        this._statusError = false;
        this._statusMessage = this.L("Saved gift settings.", "Đã lưu cài đặt quà tặng.");
    }

    private async Task AddDelegate()
    {
        if (string.IsNullOrWhiteSpace(this._delegateLogin) || !await this.RequireHostAsync().ConfigureAwait(true))
        {
            return;
        }

        var login = this._delegateLogin.Trim();
        var settings = AdminGiftAuthorityService.LoadHostSettings();
        settings.GiftDelegates.RemoveAll(d => string.Equals(d.LoginName, login, StringComparison.OrdinalIgnoreCase));
        // K3: a delegation always has limits; an empty field takes the default limit, never "unlimited".
        var rule = new GiftDelegateRule
        {
            LoginName = login,
            GameAccounts = ParseLogins(this._delegateGameAccounts),
            DailyItemLimit = Math.Max(0, this._delegateDailyItems ?? GiftDelegateRule.DefaultDailyItemLimit),
            DailyCoinLimit = Math.Max(0, this._delegateDailyCoins ?? GiftDelegateRule.DefaultDailyCoinLimit),
            DailyZenLimit = Math.Max(0, this._delegateDailyZen ?? GiftDelegateRule.DefaultDailyZenLimit),
            DailyPointLimit = Math.Max(0, this._delegateDailyPoints ?? GiftDelegateRule.DefaultDailyPointLimit),
            GrantedBy = this._currentLoginName,
            GrantedAtUtc = DateTimeOffset.UtcNow,
        };
        settings.GiftDelegates.Add(rule);
        AdminGiftAuthorityService.SaveHostSettings(settings);
        await this.AuditAsync("gift_delegate_grant", new { loginName = login, gameAccounts = rule.GameAccounts, dailyItemLimit = rule.DailyItemLimit, dailyCoinLimit = rule.DailyCoinLimit, dailyZenLimit = rule.DailyZenLimit, dailyPointLimit = rule.DailyPointLimit }).ConfigureAwait(true);
        this._delegates = settings.GiftDelegates.ToList();
        this._delegateLogin = string.Empty;
        this._delegateGameAccounts = string.Empty;
        this._statusError = false;
        this._statusMessage = this.L("Delegation updated.", "Đã cập nhật quyền tặng quà.");
    }

    /// <summary>Splits a comma- or space-separated list of game account logins.</summary>
    private static List<string> ParseLogins(string? text)
        => (text ?? string.Empty)
            .Split([',', ';', ' ', '\n', '\r', '\t'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

    private async Task RevokeDelegate(string loginName)
    {
        if (!await this.RequireHostAsync().ConfigureAwait(true))
        {
            return;
        }

        var settings = AdminGiftAuthorityService.LoadHostSettings();
        settings.GiftDelegates.RemoveAll(d => string.Equals(d.LoginName, loginName, StringComparison.OrdinalIgnoreCase));
        AdminGiftAuthorityService.SaveHostSettings(settings);
        await this.AuditAsync("gift_delegate_revoke", new { loginName }).ConfigureAwait(true);
        this._delegates = settings.GiftDelegates.ToList();
        this._statusError = false;
        this._statusMessage = this.L("Delegation revoked.", "Đã thu hồi quyền tặng quà.");
    }

    private async Task UnbindItemAsync()
    {
        if (!await this.RequireHostAsync().ConfigureAwait(true))
        {
            return;
        }

        if (!Guid.TryParse(this._unbindSerial.Trim(), out var serial) || serial == Guid.Empty)
        {
            this._statusError = true;
            this._statusMessage = this.L("Enter a valid item serial UUID.", "Nhập serial UUID hợp lệ.");
            return;
        }

        var reason = this._unbindReason.Trim();
        if (string.IsNullOrWhiteSpace(reason))
        {
            this._statusError = true;
            this._statusMessage = this.L("A reason is required to unbind an item.", "Cần nhập lý do để mở khóa vật phẩm.");
            return;
        }

        var updated = GiftItemRegistry.Unbind(serial, this._currentLoginName, reason);
        if (updated is null)
        {
            this._statusError = true;
            this._statusMessage = this.L("Gift item serial not found.", "Không tìm thấy serial vật phẩm quà tặng.");
            return;
        }

        await this.AuditAsync("gift_item_unbind", new { serial, reason }).ConfigureAwait(true);

        this._unbindSerial = string.Empty;
        this._unbindReason = string.Empty;
        this._statusError = false;
        this._statusMessage = this.L("Gift item unbound and logged.", "Đã mở khóa vật phẩm và ghi nhật ký.");
    }
}
