// <copyright file="AdminPermissionLevel.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

/// <summary>RBAC permission levels for admin operations.</summary>
public enum AdminPermissionLevel
{
    /// <summary>No access.</summary>
    None,

    /// <summary>Read-only access.</summary>
    View,

    /// <summary>Read and write access.</summary>
    Change,
}
