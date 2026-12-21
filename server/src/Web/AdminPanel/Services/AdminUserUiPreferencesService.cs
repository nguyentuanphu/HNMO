// <copyright file="AdminUserUiPreferencesService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System.IO;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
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

    private static readonly TimeSpan CrossProcessLockTimeout = TimeSpan.FromSeconds(5);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private readonly string? _filePath;
    private readonly string? _lockFilePath;
    private readonly ILogger<AdminUserUiPreferencesService> _logger;
    private readonly Lock _lock = new();
    private Dictionary<string, UserPreferenceEntry> _entries = new(StringComparer.Ordinal);
    private byte[]? _lastContentHash;
    private long _lastLength = -1;
    private DateTime _lastWriteTimeUtc = DateTime.MinValue;
    private bool _loaded;

    /// <summary>
    /// Initializes a new instance of the <see cref="AdminUserUiPreferencesService"/> class.
    /// </summary>
    /// <param name="filePath">Path to the JSON file, or <see langword="null"/> for in-memory storage (tests).</param>
    /// <param name="logger">Optional logger.</param>
    public AdminUserUiPreferencesService(string? filePath = null, ILogger<AdminUserUiPreferencesService>? logger = null)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            this._filePath = null;
            this._lockFilePath = null;
        }
        else
        {
            this._filePath = Path.GetFullPath(filePath);
            var directory = Path.GetDirectoryName(this._filePath) ?? Directory.GetCurrentDirectory();
            var hashHex = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(this._filePath)))[..12];
            this._lockFilePath = Path.Combine(directory, $".{FileName}.{hashHex}.lock");
        }

        this._logger = logger ?? NullLogger<AdminUserUiPreferencesService>.Instance;
    }

    /// <summary>Raised whenever a user's preference changes and has been durably persisted, passing the normalized user key.</summary>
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

    /// <summary>Checks whether a relative, dot-relative, or rooted URL targets a generic raw data editor.</summary>
    /// <param name="url">The link URL.</param>
    /// <returns><see langword="true"/> for <c>edit-config</c> or <c>edit-config-grid</c> URLs.</returns>
    public static bool IsRawEditorUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return false;
        }

        var clean = url.Trim();
        var cut = clean.IndexOfAny(['?', '#']);
        if (cut >= 0)
        {
            clean = clean[..cut];
        }

        while (clean.StartsWith("./", StringComparison.Ordinal))
        {
            clean = clean[2..];
        }

        clean = clean.TrimStart('/');
        return clean.StartsWith("edit-config/", StringComparison.OrdinalIgnoreCase)
            || clean.Equals("edit-config", StringComparison.OrdinalIgnoreCase)
            || clean.StartsWith("edit-config-grid/", StringComparison.OrdinalIgnoreCase)
            || clean.Equals("edit-config-grid", StringComparison.OrdinalIgnoreCase);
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
            if (this._filePath is null)
            {
                this._loaded = true;
                return this._entries.TryGetValue(userKey, out var memoryEntry) && memoryEntry is { ShowAdvancedTools: true };
            }

            using var fileLock = this.TryAcquireCrossProcessLock();
            if (fileLock is null)
            {
                this.FailClosedLocked();
                return false;
            }

            this.RefreshFromDiskLocked();
            return this._entries.TryGetValue(userKey, out var entry) && entry is { ShowAdvancedTools: true };
        }
    }

    /// <summary>Sets whether advanced raw-data tools are shown for <paramref name="user"/>.</summary>
    /// <param name="user">The authenticated principal.</param>
    /// <param name="show">Whether to show advanced tools.</param>
    /// <returns><see langword="true"/> if the preference was saved (or already matched); otherwise <see langword="false"/>.</returns>
    public bool SetShowAdvancedTools(ClaimsPrincipal? user, bool show)
    {
        var key = ResolveUserKey(user);
        return key is not null && this.SetShowAdvancedTools(key, show);
    }

    /// <summary>Sets whether advanced raw-data tools are shown for <paramref name="userKey"/>.</summary>
    /// <param name="userKey">The normalized user key.</param>
    /// <param name="show">Whether to show advanced tools.</param>
    /// <returns><see langword="true"/> if the preference was saved (or already matched); otherwise <see langword="false"/>.</returns>
    public bool SetShowAdvancedTools(string? userKey, bool show)
    {
        if (string.IsNullOrWhiteSpace(userKey))
        {
            return false;
        }

        bool changed;
        lock (this._lock)
        {
            if (this._filePath is null)
            {
                this._loaded = true;
                var prevMemory = this._entries.TryGetValue(userKey, out var existingMemory) && existingMemory is { ShowAdvancedTools: true };
                if (prevMemory == show)
                {
                    return true;
                }

                if (show)
                {
                    this._entries[userKey] = new UserPreferenceEntry { ShowAdvancedTools = true };
                }
                else
                {
                    this._entries.Remove(userKey);
                }

                changed = true;
            }
            else
            {
                using var fileLock = this.TryAcquireCrossProcessLock();
                if (fileLock is null)
                {
                    this._logger.LogWarning("Could not acquire cross-process lock to persist admin UI preferences.");
                    return false;
                }

                if (this.HasUnsafePathLocked())
                {
                    this.FailClosedLocked();
                    return false;
                }

                this.RefreshFromDiskLocked();
                var previousEntries = new Dictionary<string, UserPreferenceEntry>(this._entries, StringComparer.Ordinal);
                var previous = this._entries.TryGetValue(userKey, out var existing) && existing is { ShowAdvancedTools: true };
                if (previous == show)
                {
                    return true;
                }

                if (show)
                {
                    this._entries[userKey] = new UserPreferenceEntry { ShowAdvancedTools = true };
                }
                else
                {
                    this._entries.Remove(userKey);
                }

                if (!this.SaveToDiskLocked())
                {
                    this._entries = previousEntries;
                    return false;
                }

                changed = true;
            }
        }

        if (changed)
        {
            this.Changed?.Invoke(userKey);
        }

        return true;
    }

    private static bool IsSymlinkOrReparsePoint(string path)
    {
        if (Directory.Exists(path))
        {
            var dirInfo = new DirectoryInfo(path);
            return dirInfo.Attributes.HasFlag(FileAttributes.ReparsePoint) || dirInfo.LinkTarget is not null;
        }

        if (File.Exists(path))
        {
            var fileInfo = new FileInfo(path);
            return fileInfo.Attributes.HasFlag(FileAttributes.ReparsePoint) || fileInfo.LinkTarget is not null;
        }

        return false;
    }

    private bool HasUnsafePathLocked()
    {
        if (this._filePath is null)
        {
            return false;
        }

        var parent = Path.GetDirectoryName(this._filePath);
        if (!string.IsNullOrEmpty(parent) && IsSymlinkOrReparsePoint(parent))
        {
            this._logger.LogWarning("Refusing to access admin UI preferences through reparse-point directory '{Directory}'.", parent);
            return true;
        }

        if (Directory.Exists(this._filePath))
        {
            this._logger.LogWarning("Refusing to access admin UI preferences because '{Path}' is a directory.", this._filePath);
            return true;
        }

        if (IsSymlinkOrReparsePoint(this._filePath))
        {
            this._logger.LogWarning("Refusing to access admin UI preferences symlink/reparse point '{Path}'.", this._filePath);
            return true;
        }

        if (this._lockFilePath is not null && IsSymlinkOrReparsePoint(this._lockFilePath))
        {
            this._logger.LogWarning("Refusing to use symlink/reparse-point lock file '{Path}'.", this._lockFilePath);
            return true;
        }

        return false;
    }

    private FileStream? TryAcquireCrossProcessLock()
    {
        if (this._filePath is null || this._lockFilePath is null)
        {
            return null;
        }

        var parent = Path.GetDirectoryName(this._filePath);
        try
        {
            if (!string.IsNullOrEmpty(parent))
            {
                if (IsSymlinkOrReparsePoint(parent))
                {
                    this._logger.LogWarning("Refusing to create preferences directory inside reparse point '{Directory}'.", parent);
                    return null;
                }

                Directory.CreateDirectory(parent);
            }

            if (this.HasUnsafePathLocked())
            {
                return null;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            this._logger.LogWarning(ex, "Could not prepare admin UI preferences directory.");
            return null;
        }

        var deadline = DateTime.UtcNow + CrossProcessLockTimeout;
        while (true)
        {
            try
            {
                if (IsSymlinkOrReparsePoint(this._lockFilePath))
                {
                    this._logger.LogWarning("Refusing to open symlink/reparse-point lock file '{Path}'.", this._lockFilePath);
                    return null;
                }

                return new FileStream(this._lockFilePath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException) when (DateTime.UtcNow < deadline)
            {
                Thread.Sleep(15);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                this._logger.LogWarning(ex, "Could not lock admin UI preferences file.");
                return null;
            }
        }
    }

    private void FailClosedLocked()
    {
        this._entries = new Dictionary<string, UserPreferenceEntry>(StringComparer.Ordinal);
        this._lastContentHash = null;
        this._lastLength = -1;
        this._lastWriteTimeUtc = DateTime.MinValue;
        this._loaded = true;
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
            if (this.HasUnsafePathLocked())
            {
                this.FailClosedLocked();
                return;
            }

            if (!File.Exists(this._filePath))
            {
                this.FailClosedLocked();
                return;
            }

            var bytes = File.ReadAllBytes(this._filePath);
            var writeTime = File.GetLastWriteTimeUtc(this._filePath);
            var hash = SHA256.HashData(bytes);

            if (this._loaded
                && this._lastLength == bytes.LongLength
                && this._lastWriteTimeUtc == writeTime
                && this._lastContentHash is not null
                && CryptographicOperations.FixedTimeEquals(this._lastContentHash, hash))
            {
                return;
            }

            if (bytes.Length == 0)
            {
                this.FailClosedLocked();
                this._lastLength = 0;
                this._lastWriteTimeUtc = writeTime;
                this._lastContentHash = hash;
                return;
            }

            var doc = JsonSerializer.Deserialize<PreferencesDocument>(bytes, JsonOptions);
            var sanitized = new Dictionary<string, UserPreferenceEntry>(StringComparer.Ordinal);
            if (doc?.Users is { } users)
            {
                foreach (var (key, value) in users)
                {
                    if (!string.IsNullOrWhiteSpace(key) && value is { ShowAdvancedTools: true })
                    {
                        sanitized[key] = new UserPreferenceEntry { ShowAdvancedTools = true };
                    }
                }
            }

            this._entries = sanitized;
            this._lastContentHash = hash;
            this._lastLength = bytes.LongLength;
            this._lastWriteTimeUtc = writeTime;
            this._loaded = true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            this._logger.LogWarning(ex, "Could not read admin UI preferences; failing closed to hidden advanced tools.");
            this.FailClosedLocked();
        }
    }

    private bool SaveToDiskLocked()
    {
        if (this._filePath is null)
        {
            return true;
        }

        var tempPath = $"{this._filePath}.{Environment.ProcessId}.{Guid.NewGuid():N}.tmp";
        try
        {
            if (this.HasUnsafePathLocked())
            {
                return false;
            }

            var directory = Path.GetDirectoryName(this._filePath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var document = new PreferencesDocument
            {
                Users = this._entries.ToDictionary(kv => kv.Key, kv => (UserPreferenceEntry?)kv.Value, StringComparer.Ordinal),
            };
            var bytes = JsonSerializer.SerializeToUtf8Bytes(document, JsonOptions);

            using (var stream = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
            {
                stream.Write(bytes);
                stream.Flush(flushToDisk: true);
            }

            if (this.HasUnsafePathLocked())
            {
                return false;
            }

            File.Move(tempPath, this._filePath, overwrite: true);
            this._lastContentHash = SHA256.HashData(bytes);
            this._lastLength = bytes.LongLength;
            this._lastWriteTimeUtc = File.GetLastWriteTimeUtc(this._filePath);
            this._loaded = true;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            this._logger.LogWarning(ex, "Could not persist admin UI preferences to disk.");
            return false;
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                try
                {
                    File.Delete(tempPath);
                }
                catch (IOException)
                {
                    // Best-effort temp cleanup.
                }
            }
        }
    }

    private sealed class PreferencesDocument
    {
        [JsonPropertyName("users")]
        public Dictionary<string, UserPreferenceEntry?> Users { get; set; } = new(StringComparer.Ordinal);
    }

    private sealed class UserPreferenceEntry
    {
        [JsonPropertyName("showAdvancedTools")]
        public bool ShowAdvancedTools { get; set; }
    }
}
