// <copyright file="AdminAccessRequirement.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Auth;

using Microsoft.AspNetCore.Authorization;

/// <summary>Authorization requirement checking an admin role or open-demo mode (§2.4).</summary>
/// <param name="role">The required role.</param>
public sealed class AdminAccessRequirement(string role) : IAuthorizationRequirement
{
    /// <summary>Gets the required role name.</summary>
    public string Role { get; } = role;
}
