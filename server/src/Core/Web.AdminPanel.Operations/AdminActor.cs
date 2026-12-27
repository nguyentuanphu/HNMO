// <copyright file="AdminActor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

/// <summary>Represents the authenticated administrator or agent executing an operation.</summary>
/// <param name="Id">The actor ID.</param>
/// <param name="Name">The actor display name.</param>
/// <param name="Frontend">The originating frontend (<c>"panel"</c>, <c>"api"</c>, or <c>"mcp"</c>).</param>
/// <param name="Roles">The assigned role names.</param>
public sealed record AdminActor(string Id, string Name, string Frontend, IReadOnlyList<string> Roles)
{
    /// <summary>Gets the allowed MCP tool-group patterns.</summary>
    public string AllowedToolGroups { get; init; } = string.Empty;

    /// <summary>Gets the optional per-category RBAC permission map.</summary>
    public IReadOnlyDictionary<string, AdminPermissionLevel>? Permissions { get; init; }

    /// <summary>Gets a value indicating whether the actor is performing initial setup.</summary>
    public bool IsInitialSetup { get; init; }
}
