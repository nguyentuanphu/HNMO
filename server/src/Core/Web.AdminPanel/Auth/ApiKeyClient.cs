// <copyright file="ApiKeyClient.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Auth;

using HNMO.Web.AdminPanel.Operations;

/// <summary>Represents an authenticated API-key client (§2.4, §2.6).</summary>
/// <param name="Id">The client identifier.</param>
/// <param name="Name">The client display name.</param>
/// <param name="Roles">Effective role names.</param>
/// <param name="AllowedToolGroups">Allowed MCP tool-group patterns.</param>
/// <param name="Permissions">Optional RBAC permissions.</param>
public sealed record ApiKeyClient(
    Guid Id,
    string Name,
    IReadOnlyList<string> Roles,
    string AllowedToolGroups = "",
    IReadOnlyDictionary<string, AdminPermissionLevel>? Permissions = null);
