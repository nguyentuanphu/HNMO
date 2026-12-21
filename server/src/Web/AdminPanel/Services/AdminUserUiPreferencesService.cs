// <copyright file="AdminUserUiPreferencesService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System.IO;
using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using HNMO.GameLogic.PlugIns;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>
/// Persists per-admin UI preferences (currently whether advanced raw-data editors and raw links are visible)
/// in a shared JSON file under the package's <c>save</c> folder so preferences stay isolated per admin user
/// and consistent across all four realm panels without altering the database schema.
/// </summary>
public sealed class AdminUserUiPreferencesService
{
    /// <summary>The default file name inside the shared <c>save</c> folder.</summary>
    public const string FileName = "admin-ui-preferences.json";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private readonly string? _filePath;
    private readonly ILogger<AdminUserUiPreferencesService> _logger;
    private readonly Lock _lock = new();
    private Dictionary<string, UserPreferenceEntry> _entries = new(StringComparer.Ordinal);
    private DateTime _lastWriteTimeUtc = DateTime.MinValue;
    private bool _loaded;

    /// <summary>
    /// Initializes a new instance of the <see cref="AdminUserUiPreferencesService"/> class.
    /// </summary>
    /// <param name="filePath">Path to the JSON file, or <see langword="null"/> for in-memory storage (tests).</param>
    /// <param name="logger">Optional logger.</param>
    public AdminUserUiPreferencesService(string? filePath = null, ILogger<AdminUserUiPreferencesService>? logger = null)
    {
        this._filePath = string.IsNullOrWhiteSpace(filePath) ? null : Path.GetFullPath(filePath);
        this._logger = logger ?? NullLogger<AdminUserUiPreferencesService>.Instance;
    }

    /// <summary>Raised whenever a user's preference changes, passing the normalized user key.</summary>
    public event Action<string>? Changed;

    /// <summary>Creates the default service backed by the shared <c>save/admin-ui-preferences.json</c> file.</summary>
    /// <param name="logger">Optional logger.</param>
    /// <returns>The configured service instance.</returns>
    public static AdminUserUiPreferencesService CreateDefault(ILogger<AdminUserUiPreferencesService>? logger = null)
        => new(Path.Combine(HnmoSaveFolder.Default.Directory, FileName), logger);

    /// <summary>Derives a stable per-user storage key from an authenticated principal, or <see langword="null"/>.</summary>
    /// <param name="user">The principal.</param>
    /// <returns>A normalized user key, or <see langword="null"/> when unauthenticated or unnamed.</returns>
    public static string? ResolveUserKey(ClaimsPrincipal? user)
    {
        if (user?.Identity?.IsAuthenticated is not true)
        {
            return null;
        }

        var id = user.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!string.IsNullOrWhiteSpace(id))
        {
            return $"id:{id.Trim().ToLowerInvariant()}";
        }

        var name = user.Identity.Name;
        return string.IsNullOrWhiteSpace(name) ? null : $"name:{name.Trim().ToUpperInvariant()}";
    }

    /// <summary>Checks whether a relative or rooted URL targets a generic raw data editor.</summary>
    /// <param name="url">The link URL.</param>
    /// <returns><see langword="true"/> for <c>edit-config</c> or <c>edit-config-grid</c> URLs.</returns>
    public static bool IsRawEditorUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return false;
        }

        var trimmed = url.TrimStart('/');
        return trimmed.StartsWith("edit-config/", StringComparison.OrdinalIgnoreCase)
            || trimmed.Equals("edit-config", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("edit-config-grid/", StringComparison.OrdinalIgnoreCase)
            || trimmed.Equals("edit-config-grid", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Gets whether advanced raw-data tools are shown for <paramref name="user"/> (defaults to <see langword="false"/>).</summary>
    /// <param name="user">The authenticated principal.</param>
    /// <returns><see langword="true"/> only when explicitly enabled for that user.</returns>
    public bool GetShowAdvancedTools(ClaimsPrincipal? user) => this.GetShowAdvancedTools(ResolveUserKey(user));

    /// <summary>Gets whether advanced raw-data tools are shown for <paramref name="userKey"/> (defaults to <see langword="false"/>).</summary>
    /// <param name="userKey">The normalized user key.</param>
    /// <returns><see langword="true"/> only when explicitly enabled for that user.</returns>
    public bool GetShowAdvancedTools(string? userKey)
    {
        if (string.IsNullOrWhiteSpace(userKey))
        {
            return false;
        }

        lock (this._lock)
        {
            this.RefreshFromDiskLocked();
            return this._entries.TryGetValue(userKey, out var entry) && entry.ShowAdvancedTools;
        }
    }

    /// <summary>Sets whether advanced raw-data tools are shown for <paramref name="user"/>.</summary>
    /// <param name="user">The authenticated principal.</param>
    /// <param name="show">Whether to show advanced tools.</param>
    public void SetShowAdvancedTools(ClaimsPrincipal? user, bool show)
    {
        var key = ResolveUserKey(user);
        if (key is not null)
        {
            this.SetShowAdvancedTools(key, show);
        }
    }

    /// <summary>Sets whether advanced raw-data tools are shown for <paramref name="userKey"/>.</summary>
    /// <param name="userKey">The normalized user key.</param>
    /// <param name="show">Whether to show advanced tools.</param>
    public void SetShowAdvancedTools(string? userKey, bool show)
    {
        if (string.IsNullOrWhiteSpace(userKey))
        {
            return;
        }

        bool changed;
        lock (this._lock)
        {
            this.RefreshFromDiskLocked();
            var previous = this._entries.TryGetValue(userKey, out var existing) && existing.ShowAdvancedTools;
            changed = previous != show;
            if (!changed)
            {
                return;
            }

            if (show)
            {
                this._entries[userKey] = new UserPreferenceEntry { ShowAdvancedTools = true };
            }
            else
            {
                this._entries.Remove(userKey);
            }

            this.SaveToDiskLocked();
        }

        this.Changed?.Invoke(userKey);
    }

    private void RefreshFromDiskLocked()
    {
        if (this._filePath is null)
        {
            this._loaded = true;
            return;
        }

        try
        {
            if (!File.Exists(this._filePath))
            {
                if (!this._loaded || this._lastWriteTimeUtc != DateTime.MinValue)
                {
                    this._entries = new Dictionary<string, UserPreferenceEntry>(StringComparer.Ordinal);
                    this._lastWriteTimeUtc = DateTime.MinValue;
                    this._loaded = true;
                }

                return;
            }

            var writeTime = File.GetLastWriteTimeUtc(this._filePath);
            if (this._loaded && writeTime == this._lastWriteTimeUtc)
            {
                return;
            }

            var json = File.ReadAllText(this._filePath);
            var doc = JsonSerializer.Deserialize<PreferencesDocument>(json, JsonOptions);
            this._entries = doc?.Users is { } users
                ? new Dictionary<string, UserPreferenceEntry>(users, StringComparer.Ordinal)
                : new Dictionary<string, UserPreferenceEntry>(StringComparer.Ordinal);
            this._lastWriteTimeUtc = writeTime;
            this._loaded = true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            this._logger.LogWarning(ex, "Could not read admin UI preferences; defaulting to hidden advanced tools.");
            if (!this._loaded)
            {
                this._entries = new Dictionary<string, UserPreferenceEntry>(StringComparer.Ordinal);
                this._loaded = true;
            }
        }
    }

    private void SaveToDiskLocked()
    {
        if (this._filePath is null)
        {
            return;
        }

        try
        {
            var directory = Path.GetDirectoryName(this._filePath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var document = new PreferencesDocument { Users = this._entries };
            var json = JsonSerializer.Serialize(document, JsonOptions);
            var tempPath = $"{this._filePath}.{Environment.ProcessId}.{Guid.NewGuid():N}.tmp";
            File.WriteAllText(tempPath, json);
            File.Move(tempPath, this._filePath, overwrite: true);
            this._lastWriteTimeUtc = File.GetLastWriteTimeUtc(this._filePath);
            this._loaded = true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            this._logger.LogWarning(ex, "Could not persist admin UI preferences to disk; keeping value in memory for this session.");
        }
    }

    private sealed class PreferencesDocument
    {
        [JsonPropertyName("users")]
        public Dictionary<string, UserPreferenceEntry> Users { get; set; } = new(StringComparer.Ordinal);
    }

    private sealed class UserPreferenceEntry
    {
        [JsonPropertyName("showAdvancedTools")]
        public bool ShowAdvancedTools { get; set; }
    }
}
