// <copyright file="AdminAccessRequirementHandler.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Auth;

using HNMO.GameLogic;
using HNMO.Persistence.AdminAuth;
using HNMO.Web.AdminPanel.Operations;
using Microsoft.AspNetCore.Authorization;

/// <summary>
/// Handles the <see cref="AdminAccessRequirement"/>.
/// </summary>
/// <remarks>
/// On a real installation the admin panel stays locked until the host account is created (on the
/// control page). Only the in-memory demo server allows anonymous access before a user exists.
/// </remarks>
public class AdminAccessRequirementHandler : AuthorizationHandler<AdminAccessRequirement>
{
    private readonly AdminUserAvailabilityService _userAvailability;
    private readonly AdminAuditSettings? _auditSettings;

    /// <summary>
    /// Initializes a new instance of the <see cref="AdminAccessRequirementHandler"/> class.
    /// </summary>
    /// <param name="userAvailability">The service which knows whether any user exists.</param>
    /// <param name="auditSettings">Optional audit settings identifying the in-memory demo mode.</param>
    public AdminAccessRequirementHandler(
        AdminUserAvailabilityService userAvailability,
        AdminAuditSettings? auditSettings = null)
    {
        this._userAvailability = userAvailability;
        this._auditSettings = auditSettings;
    }

    /// <inheritdoc />
    protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context, AdminAccessRequirement requirement)
    {
        if (this._auditSettings is { IsDemo: true } demo
            && demo.IsOpenDemo(await this._userAvailability.AnyUserExistsAsync().ConfigureAwait(false)))
        {
            context.Succeed(requirement);
            return;
        }

        if (context.User.Identity?.IsAuthenticated is not true)
        {
            return;
        }

        if (requirement.RequiredRole is null
            || context.User.IsInRole(requirement.RequiredRole)
            || context.User.IsInRole(AdminRoles.Administrator))
        {
            context.Succeed(requirement);
            return;
        }

        if (!HubFeatureGate.Default.IsFeatureAllowed("enterprise-security:rbac-audit"))
        {
            return;
        }

        var perms = AdminPermissionRegistry.GetPermissions(context.User);
        var allowed = false;
        if (string.Equals(requirement.RequiredRole, AdminRoles.Viewer, StringComparison.Ordinal))
        {
            allowed = perms.Values.Any(l => l >= AdminPermissionLevel.View);
        }
        else if (string.Equals(requirement.RequiredRole, AdminRoles.Operator, StringComparison.Ordinal))
        {
            allowed = AdminPermissionRegistry.HasPermission(perms, AdminPermissionRegistry.Server, AdminPermissionLevel.Change)
                || AdminPermissionRegistry.HasPermission(perms, AdminPermissionRegistry.Players, AdminPermissionLevel.Change);
        }
        else if (string.Equals(requirement.RequiredRole, AdminRoles.CashShop, StringComparison.Ordinal))
        {
            allowed = AdminPermissionRegistry.HasPermission(perms, AdminPermissionRegistry.CashShop, AdminPermissionLevel.Change);
        }
        else if (string.Equals(requirement.RequiredRole, AdminRoles.Administrator, StringComparison.Ordinal))
        {
            allowed = AdminPermissionRegistry.HasPermission(perms, AdminPermissionRegistry.Team, AdminPermissionLevel.Change)
                && context.User.IsInRole(AdminRoles.Administrator);
        }
        if (allowed)
        {
            context.Succeed(requirement);
        }
    }
}
