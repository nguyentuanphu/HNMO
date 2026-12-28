// <copyright file="AdminAccessRequirementHandler.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Auth;

using System.Security.Claims;
using HNMO.Persistence.AdminAuth;
using HNMO.Web.AdminPanel.Operations;
using Microsoft.AspNetCore.Authorization;

/// <summary>Evaluates <see cref="AdminAccessRequirement"/> against authenticated roles and open-demo mode (§2.4).</summary>
public sealed class AdminAccessRequirementHandler(
    AdminAuditSettings auditSettings,
    Func<Task<bool>>? anyAdminUserExists = null) : AuthorizationHandler<AdminAccessRequirement>
{
    /// <inheritdoc />
    protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context, AdminAccessRequirement requirement)
    {
        if (context.User.Identity?.IsAuthenticated is true)
        {
            var roles = context.User.FindAll(ClaimTypes.Role).Select(c => c.Value);
            if (roles.Any(r => AdminRoles.GetEffectiveRoles(r).Contains(requirement.Role, StringComparer.OrdinalIgnoreCase)))
            {
                context.Succeed(requirement);
                return;
            }
        }

        if (auditSettings.IsDemo && anyAdminUserExists is not null)
        {
            var exists = await anyAdminUserExists().ConfigureAwait(false);
            if (auditSettings.IsOpenDemo(exists))
            {
                context.Succeed(requirement);
            }
        }
    }
}
