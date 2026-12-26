// <copyright file="AdminOperationContext.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System.Security.Claims;
using System.Threading;
using HNMO.Persistence.AdminAuth;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Operations;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Http;

/// <summary>Resolves HTTP API callers and the current Blazor circuit user.</summary>
/// <param name="http">The HTTP context accessor.</param>
/// <param name="authentication">The circuit authentication state.</param>
/// <param name="userAvailability">The same initial-setup gate used by panel authorization.</param>
/// <param name="circuit">The scoped panel circuit lifecycle.</param>
/// <param name="principalValidator">Optional validator rechecking the DB on every open-circuit operation.</param>
public sealed class AdminOperationContext(IHttpContextAccessor http, AuthenticationStateProvider authentication, AdminUserAvailabilityService userAvailability, AdminOperationCircuitState circuit, AdminPrincipalValidator? principalValidator = null) : IAdminOperationContext
{
    /// <inheritdoc />
    public async ValueTask<AdminActor> GetActorAsync(CancellationToken cancellationToken)
    {
        var request = http.HttpContext;
        var isMcp = request?.Request.Path.StartsWithSegments("/mcp") == true;
        var isDownload = request?.Request.Path.StartsWithSegments("/download/Account") == true;
        var isApi = request?.Request.Path.StartsWithSegments("/api") == true || isDownload;
        var isPanel = !isMcp && !isApi && circuit.IsOpen;
        if (!isMcp && !isApi && !isPanel)
        {
            throw new AdminOperationException(
                AdminOperationException.L(
                    "Admin operations require an open panel circuit or an API endpoint.",
                    "Thao tác quản trị yêu cầu phiên bảng điều khiển đang mở hoặc điểm cuối API."),
                AdminOperationErrorKind.Forbidden);
        }

        var principal = isMcp || isApi ? request!.User : (await authentication.GetAuthenticationStateAsync().ConfigureAwait(false)).User;

        // API keys carry their own roles; do not merge them with a simultaneous browser cookie.
        if (principal.Identities.FirstOrDefault(i => i.HasClaim(c => c.Type == ApiKeyAuthenticationDefaults.ClientIdClaimType)) is { } keyIdentity)
        {
            principal = new ClaimsPrincipal(keyIdentity);
        }

        if (principal.Identity?.IsAuthenticated != true)
        {
            // Anonymous setup applies only to panel circuits, never to MCP or REST requests.
            if (isPanel && !await userAvailability.AnyUserExistsAsync(cancellationToken).ConfigureAwait(false))
            {
                return new AdminActor("setup", "Initial setup", "panel", [HNMO.Persistence.AdminAuth.AdminRoles.Administrator]) { IsInitialSetup = true };
            }

            throw new AdminOperationException(
                AdminOperationException.L(
                    "An authenticated administrator or API client is required.",
                    "Cần quản trị viên hoặc máy khách API đã xác thực."),
                AdminOperationErrorKind.Forbidden);
        }

        if (isMcp && !principal.HasClaim(c => c.Type == ApiKeyAuthenticationDefaults.ClientIdClaimType))
        {
            throw new AdminOperationException(
                AdminOperationException.L(
                    "MCP requires an API key identity.",
                    "MCP yêu cầu danh tính khóa API."),
                AdminOperationErrorKind.Forbidden);
        }

        var id = principal.FindFirst(ApiKeyAuthenticationDefaults.ClientIdClaimType)?.Value
            ?? principal.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        if (string.IsNullOrEmpty(id))
        {
            throw new AdminOperationException(
                AdminOperationException.L(
                    "The caller has no stable identity.",
                    "Người gọi không có danh tính cố định."),
                AdminOperationErrorKind.Forbidden);
        }

        IReadOnlyList<string>? freshRoles = null;
        IReadOnlyDictionary<string, AdminPermissionLevel>? freshPermissions = null;
        if (isPanel && principalValidator is not null)
        {
            var (status, user, rbacState) = await principalValidator.ValidateWithStateAsync(principal, cancellationToken).ConfigureAwait(false);
            if (status == AdminPrincipalStatus.Invalid)
            {
                throw new AdminOperationException(
                    AdminOperationException.L(
                        "The admin panel session is no longer valid.",
                        "Phiên đăng nhập bảng quản trị không còn hợp lệ."),
                    AdminOperationErrorKind.Forbidden);
            }

            if (rbacState is not null)
            {
                freshRoles = rbacState.Roles;
                freshPermissions = rbacState.Permissions;
            }
            else if (user is not null)
            {
                freshRoles = (user.Roles ?? string.Empty)
                    .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .SelectMany(AdminRoles.GetEffectiveRoles)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToArray();
                freshPermissions = AdminPermissionRegistry.FromCsvRoles(user.Roles);
            }
        }

        return new AdminActor(
            id,
            principal.Identity.Name ?? id,
            isMcp ? "mcp" : isApi ? "api" : "panel",
            freshRoles ?? principal.FindAll(ClaimTypes.Role).Select(c => c.Value).ToArray())
        {
            AllowedToolGroups = principal.FindFirst(AdminToolGroups.ClaimType)?.Value ?? string.Empty,
            Permissions = freshPermissions ?? AdminPermissionRegistry.GetPermissions(principal),
        };
    }
}
