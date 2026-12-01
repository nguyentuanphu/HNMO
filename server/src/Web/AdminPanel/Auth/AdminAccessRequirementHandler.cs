// <copyright file="AdminAccessRequirementHandler.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Auth;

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
        if (this._auditSettings?.IsDemo is true
            && !await this._userAvailability.AnyUserExistsAsync().ConfigureAwait(false))
        {
            context.Succeed(requirement);
            return;
        }

        if (context.User.Identity?.IsAuthenticated is not true)
        {
            return;
        }

        if (requirement.RequiredRole is null || context.User.IsInRole(requirement.RequiredRole))
        {
            context.Succeed(requirement);
        }
    }
}
