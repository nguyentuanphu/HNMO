// <copyright file="IApiKeyRegistry.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Auth;

using HNMO.Web.AdminPanel.Operations;

/// <summary>Abstraction for registering and resolving Admin Panel API keys.</summary>
public interface IApiKeyRegistry
{
    /// <summary>Registers an API key hash.</summary>
    /// <param name="id">The client ID.</param>
    /// <param name="name">The client name.</param>
    /// <param name="keyHashBase64">The SHA-256 base64 hash.</param>
    /// <param name="roles">The assigned roles.</param>
    /// <param name="allowedToolGroups">The allowed MCP tool groups.</param>
    /// <param name="permissions">Optional RBAC permissions.</param>
    /// <param name="isDisabled">Whether the key is disabled.</param>
    void Register(
        Guid id,
        string name,
        string keyHashBase64,
        IReadOnlyList<string> roles,
        string allowedToolGroups = "",
        IReadOnlyDictionary<string, AdminPermissionLevel>? permissions = null,
        bool isDisabled = false);

    /// <summary>Resolves an active <see cref="ApiKeyClient"/> from <paramref name="presentedKey"/>.</summary>
    /// <param name="presentedKey">The presented plaintext key.</param>
    /// <returns>The active client, or <c>null</c> if invalid or disabled.</returns>
    Task<ApiKeyClient?> FindAsync(string? presentedKey);
}
