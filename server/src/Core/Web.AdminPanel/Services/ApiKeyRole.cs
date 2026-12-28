// <copyright file="ApiKeyRole.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using HNMO.Persistence.AdminAuth;

/// <summary>Selectable API key role options for Admin Panel key management (§1.2).</summary>
/// <param name="RoleName">The role name.</param>
/// <param name="Description">The human-readable description.</param>
public sealed record ApiKeyRole(string RoleName, string Description)
{
    /// <summary>Gets the standard assignable API key roles.</summary>
    public static IReadOnlyList<ApiKeyRole> All { get; } =
    [
        new(nameof(AdminRole.Viewer), "Read-only inspection access."),
        new(nameof(AdminRole.Operator), "Live player and server control access."),
        new(AdminRoles.CashShop, "Cash Shop balance and coin grant access."),
        new(nameof(AdminRole.Administrator), "Full configuration and administrative access."),
    ];
}
