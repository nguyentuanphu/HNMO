// <copyright file="AdminPrincipalStatus.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Auth;

/// <summary>Outcome of revalidating an authenticated admin cookie principal (§2.6).</summary>
public enum AdminPrincipalStatus
{
    /// <summary>User was deleted, disabled, or security stamp changed.</summary>
    Invalid,

    /// <summary>Principal is valid and up to date.</summary>
    Valid,

    /// <summary>Principal is valid, but stored roles/RBAC permissions changed.</summary>
    RolesChanged,
}
