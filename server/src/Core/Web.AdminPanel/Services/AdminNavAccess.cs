// <copyright file="AdminNavAccess.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System.Security.Claims;
using HNMO.Persistence.AdminAuth;

/// <summary>Evaluates navigation visibility for optional services and user roles (§6).</summary>
public static class AdminNavAccess
{
    /// <summary>Determines whether a route is accessible for <paramref name="principal"/> and optional host services.</summary>
    /// <param name="route">The navigation route.</param>
    /// <param name="principal">The current user principal.</param>
    /// <param name="hasPacketCaptureService">Whether <c>IPacketCaptureService</c> is registered.</param>
    /// <returns><c>true</c> if the nav item should be shown.</returns>
    public static bool CanAccess(string route, ClaimsPrincipal? principal, bool hasPacketCaptureService)
    {
        if (string.Equals(route, "/network-analyzer", StringComparison.OrdinalIgnoreCase) && !hasPacketCaptureService)
        {
            return false;
        }

        if (principal?.Identity?.IsAuthenticated is not true)
        {
            return false;
        }

        if (string.Equals(route, "/cash-shop-catalog", StringComparison.OrdinalIgnoreCase))
        {
            return principal.IsInRole(AdminRoles.CashShop) || principal.IsInRole(nameof(AdminRole.Administrator));
        }

        return true;
    }
}
