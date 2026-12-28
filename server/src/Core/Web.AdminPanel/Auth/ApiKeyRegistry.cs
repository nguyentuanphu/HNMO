// <copyright file="ApiKeyRegistry.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Auth;

using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using HNMO.Web.AdminPanel.Operations;

/// <summary>Generates, hashes, and resolves Admin Panel API keys (§2.4, §2.6).</summary>
public sealed class ApiKeyRegistry : IApiKeyRegistry
{
    /// <summary>Prefix for newly generated API keys.</summary>
    public const string KeyPrefix = "omu_";

    /// <summary>Length of the visible key prefix stored for display.</summary>
    public const int VisiblePrefixLength = 12;

    private readonly ConcurrentDictionary<string, StoredKey> _keysByHash = new(StringComparer.Ordinal);

    /// <summary>Generates a new API key, its un-salted SHA-256 base64 hash, and its visible prefix.</summary>
    /// <returns>The generated key tuple.</returns>
    public static (string PlaintextKey, string KeyHashBase64, string VisiblePrefix) GenerateKey()
    {
        var raw = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
            .Replace('+', '-')
            .Replace('/', '_')
            .TrimEnd('=');
        var plaintext = KeyPrefix + raw;
        return (plaintext, HashKey(plaintext), plaintext[..VisiblePrefixLength]);
    }

    /// <summary>Computes the un-salted SHA-256 base64 hash of <paramref name="plaintextKey"/>.</summary>
    /// <param name="plaintextKey">The plaintext API key.</param>
    /// <returns>The base64-encoded SHA-256 digest.</returns>
    public static string HashKey(string plaintextKey)
        => Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(plaintextKey)));

    /// <summary>Registers an API key hash in memory.</summary>
    /// <param name="id">The client ID.</param>
    /// <param name="name">The client name.</param>
    /// <param name="keyHashBase64">The SHA-256 base64 hash.</param>
    /// <param name="roles">The assigned roles.</param>
    /// <param name="allowedToolGroups">The allowed MCP tool groups.</param>
    /// <param name="permissions">Optional RBAC permissions.</param>
    /// <param name="isDisabled">Whether the key is disabled.</param>
    public void Register(
        Guid id,
        string name,
        string keyHashBase64,
        IReadOnlyList<string> roles,
        string allowedToolGroups = "",
        IReadOnlyDictionary<string, AdminPermissionLevel>? permissions = null,
        bool isDisabled = false)
    {
        this._keysByHash[keyHashBase64] = new StoredKey(
            new ApiKeyClient(id, name, roles, allowedToolGroups, permissions),
            isDisabled);
    }

    /// <summary>Resolves an active <see cref="ApiKeyClient"/> from <paramref name="presentedKey"/>.</summary>
    /// <param name="presentedKey">The presented plaintext key.</param>
    /// <returns>The active client, or <c>null</c> if invalid or disabled.</returns>
    public Task<ApiKeyClient?> FindAsync(string? presentedKey)
    {
        if (string.IsNullOrWhiteSpace(presentedKey))
        {
            return Task.FromResult<ApiKeyClient?>(null);
        }

        var trimmed = presentedKey.Trim();
        if (trimmed.Length < ApiKeyAuthenticationDefaults.MinimumKeyLength)
        {
            return Task.FromResult<ApiKeyClient?>(null);
        }

        var hash = HashKey(trimmed);
        if (this._keysByHash.TryGetValue(hash, out var entry) && !entry.IsDisabled)
        {
            return Task.FromResult<ApiKeyClient?>(entry.Client);
        }

        return Task.FromResult<ApiKeyClient?>(null);
    }

    private sealed record StoredKey(ApiKeyClient Client, bool IsDisabled);
}
