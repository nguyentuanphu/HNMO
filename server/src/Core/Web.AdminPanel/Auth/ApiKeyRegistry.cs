// <copyright file="ApiKeyRegistry.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Auth;

using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using HNMO.Web.AdminPanel.Operations;

/// <summary>Generates, hashes, and resolves Admin Panel API keys (§2.4, §2.6), optionally backed by an atomic JSON file.</summary>
public sealed class ApiKeyRegistry : IApiKeyRegistry
{
    /// <summary>Prefix for newly generated API keys.</summary>
    public const string KeyPrefix = "omu_";

    /// <summary>Length of the visible key prefix stored for display.</summary>
    public const int VisiblePrefixLength = 12;

    private readonly ConcurrentDictionary<string, StoredKey> _keysByHash = new(StringComparer.Ordinal);
    private readonly string? _filePath;
    private readonly Lock _persistGate = new();

    /// <summary>Initializes a new in-memory <see cref="ApiKeyRegistry"/> instance.</summary>
    public ApiKeyRegistry()
        : this(null)
    {
    }

    /// <summary>Initializes a new <see cref="ApiKeyRegistry"/> instance optionally backed by <paramref name="filePath"/>.</summary>
    /// <param name="filePath">Optional full path to the atomic JSON backing file; when <c>null</c> or blank, operates in memory only.</param>
    public ApiKeyRegistry(string? filePath)
    {
        this._filePath = string.IsNullOrWhiteSpace(filePath) ? null : filePath;
        this.LoadFromFile();
    }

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

    /// <summary>Registers an API key hash.</summary>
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
        this.PersistToFile();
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

    private void LoadFromFile()
    {
        if (this._filePath is null)
        {
            return;
        }

        var loaded = AtomicJsonFileHelper.Load<List<PersistedKeyEntry>>(this._filePath);
        if (loaded is null)
        {
            return;
        }

        foreach (var entry in loaded)
        {
            if (entry is null || string.IsNullOrWhiteSpace(entry.KeyHashBase64))
            {
                continue;
            }

            var client = new ApiKeyClient(entry.Id, entry.Name, entry.Roles, entry.AllowedToolGroups, entry.Permissions);
            this._keysByHash[entry.KeyHashBase64] = new StoredKey(client, entry.IsDisabled);
        }
    }

    private void PersistToFile()
    {
        if (this._filePath is null)
        {
            return;
        }

        lock (this._persistGate)
        {
            var entries = this._keysByHash
                .OrderBy(kvp => kvp.Key, StringComparer.Ordinal)
                .Select(kvp => new PersistedKeyEntry
                {
                    KeyHashBase64 = kvp.Key,
                    Id = kvp.Value.Client.Id,
                    Name = kvp.Value.Client.Name,
                    Roles = kvp.Value.Client.Roles.ToList(),
                    AllowedToolGroups = kvp.Value.Client.AllowedToolGroups,
                    Permissions = kvp.Value.Client.Permissions?.ToDictionary(p => p.Key, p => p.Value, StringComparer.OrdinalIgnoreCase),
                    IsDisabled = kvp.Value.IsDisabled,
                })
                .ToList();
            AtomicJsonFileHelper.Save(this._filePath, entries);
        }
    }

    private sealed record StoredKey(ApiKeyClient Client, bool IsDisabled);

    private sealed class PersistedKeyEntry
    {
        public string KeyHashBase64 { get; set; } = string.Empty;

        public Guid Id { get; set; }

        public string Name { get; set; } = string.Empty;

        public List<string> Roles { get; set; } = [];

        public string AllowedToolGroups { get; set; } = string.Empty;

        public Dictionary<string, AdminPermissionLevel>? Permissions { get; set; }

        public bool IsDisabled { get; set; }
    }
}
