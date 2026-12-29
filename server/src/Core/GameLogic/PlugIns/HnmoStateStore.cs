// <copyright file="HnmoStateStore.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.Collections;
using System.Collections.Concurrent;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Threading;
using HNMO.Interfaces;

/// <summary>
/// Unified cross-process locked, atomic multi-section JSON store backing <c>hnmo-state.json</c>
/// with per-realm <c>save/</c> paths, monotonic section timestamps, unknown-field preservation,
/// rolling valid backups, and corrupt-file quarantine.
/// </summary>
/// <param name="season">Optional explicit realm/season identifier; defaults to <see cref="HnmoSeasonInstance.Current"/>.</param>
public class HnmoStateStore(string? season = null) : IHnmoStateStore
{
    private const string TimestampsKey = "__sectionTimestamps";
    private const string CorruptMarker = ".corrupt-";
    private const string BackupExtension = ".bak";
    private const string LockExtension = ".lock";
    private static readonly TimeSpan LockTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan LockRetryDelay = TimeSpan.FromMilliseconds(10);

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
    };

    private static readonly ConcurrentDictionary<string, Lock> PathLocks = new(StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentDictionary<Type, HashSet<string>?> KnownPropertyNames = new();

    private readonly string? _season = season;
    private readonly ConcurrentDictionary<string, JsonObject> _inMemory = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Gets the process synchronization lock protecting state file reads and writes.</summary>
    public static object SyncRoot { get; } = new();

    /// <summary>Gets the default shared instance.</summary>
    public static HnmoStateStore Shared { get; } = new();

    /// <summary>Gets the optional realm/season identifier pinned to this store instance.</summary>
    public string? Season => this._season;

    /// <summary>Gets the rolling backup file path for a state file path.</summary>
    /// <param name="stateFilePath">The state file path.</param>
    /// <returns>The <c>.bak</c> path.</returns>
    public static string GetBackupPath(string stateFilePath) => stateFilePath + BackupExtension;

    /// <summary>Gets the cross-process lock file path for a state file path.</summary>
    /// <param name="stateFilePath">The state file path.</param>
    /// <returns>The <c>.lock</c> path.</returns>
    public static string GetLockPath(string stateFilePath) => stateFilePath + LockExtension;

    /// <summary>Determines whether <paramref name="filePath"/> is a quarantined corrupt file or transient temp/lock file that should be excluded from valid backups.</summary>
    /// <param name="filePath">The file path to inspect.</param>
    /// <returns><c>true</c> if the file should be excluded; otherwise <c>false</c>.</returns>
    public static bool IsQuarantinedStateFile(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            return false;
        }

        var name = Path.GetFileName(filePath);
        return name.Contains(CorruptMarker, StringComparison.OrdinalIgnoreCase)
               || name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)
               || name.EndsWith(LockExtension, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Resolves <paramref name="fileName"/> to its full per-realm path under <c>save/</c>.</summary>
    /// <param name="fileName">The configured file name or path.</param>
    /// <returns>The resolved absolute path.</returns>
    public string ResolvePath(string fileName)
        => HnmoSaveFolder.ResolveStatePath(fileName, this._season ?? HnmoSeasonInstance.Current);

    /// <inheritdoc />
    public T? Read<T>(string? fileName, string sectionKey)
        where T : class
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sectionKey);

        var key = this.ResolveKey(fileName);
        lock (SyncRoot)
        {
            lock (GetLock(key))
            {
                using var fileLock = AcquireFileLock(fileName, key);
                var root = this.LoadRootLocked(fileName, key);
                return DeserializeSection<T>(root, sectionKey);
            }
        }
    }

    /// <inheritdoc />
    public T Update<T>(string? fileName, string sectionKey, Func<T?, T> update)
        where T : class
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sectionKey);
        ArgumentNullException.ThrowIfNull(update);

        var key = this.ResolveKey(fileName);
        lock (SyncRoot)
        {
            lock (GetLock(key))
            {
                using var fileLock = AcquireFileLock(fileName, key);
                var root = this.LoadRootLocked(fileName, key);
                var existingNode = root[sectionKey];
                var current = DeserializeSection<T>(root, sectionKey);
                var next = update(current);
                root[sectionKey] = SerializePreservingUnknownFields<T>(existingNode, next);
                var existingTicks = GetSectionTimestamp(root, sectionKey);
                SetSectionTimestamp(root, sectionKey, Math.Max(existingTicks + 1, DateTimeOffset.UtcNow.UtcTicks));
                this.SaveRootLocked(fileName, key, root);
                return next;
            }
        }
    }

    /// <summary>Updates <paramref name="sectionKey"/> only when <paramref name="timestampUtcTicks"/> is at least the stored section timestamp (monotonic merge).</summary>
    /// <typeparam name="T">The section value type.</typeparam>
    /// <param name="fileName">The state file path (or empty for in-memory only).</param>
    /// <param name="sectionKey">The section key.</param>
    /// <param name="timestampUtcTicks">The UTC tick timestamp of the incoming update.</param>
    /// <param name="update">Produces the next value from the current value.</param>
    /// <returns><c>true</c> if applied; <c>false</c> if rejected as stale.</returns>
    public bool TryUpdateWithTimestamp<T>(string? fileName, string sectionKey, long timestampUtcTicks, Func<T?, T> update)
        where T : class
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sectionKey);
        ArgumentNullException.ThrowIfNull(update);

        var key = this.ResolveKey(fileName);
        lock (SyncRoot)
        {
            lock (GetLock(key))
            {
                using var fileLock = AcquireFileLock(fileName, key);
                var root = this.LoadRootLocked(fileName, key);
                var existingTicks = GetSectionTimestamp(root, sectionKey);
                if (timestampUtcTicks < existingTicks)
                {
                    return false;
                }

                var existingNode = root[sectionKey];
                var current = DeserializeSection<T>(root, sectionKey);
                var next = update(current);
                root[sectionKey] = SerializePreservingUnknownFields<T>(existingNode, next);
                SetSectionTimestamp(root, sectionKey, timestampUtcTicks);
                this.SaveRootLocked(fileName, key, root);
                return true;
            }
        }
    }

    /// <summary>Gets the stored monotonic UTC tick timestamp for <paramref name="sectionKey"/>, or <c>0</c> if absent.</summary>
    /// <param name="fileName">The state file path (or empty for in-memory only).</param>
    /// <param name="sectionKey">The section key.</param>
    /// <returns>The stored UTC tick timestamp.</returns>
    public long GetSectionTimestampUtcTicks(string? fileName, string sectionKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sectionKey);

        var key = this.ResolveKey(fileName);
        lock (SyncRoot)
        {
            lock (GetLock(key))
            {
                using var fileLock = AcquireFileLock(fileName, key);
                var root = this.LoadRootLocked(fileName, key);
                return GetSectionTimestamp(root, sectionKey);
            }
        }
    }

    /// <summary>Lists all quarantined <c>.corrupt-*</c> files adjacent to <paramref name="fileName"/>.</summary>
    /// <param name="fileName">The state file path.</param>
    /// <returns>The matching quarantined file paths.</returns>
    public IReadOnlyList<string> ListQuarantinedFiles(string fileName)
    {
        var key = this.ResolveKey(fileName);
        var directory = Path.GetDirectoryName(key);
        var baseName = Path.GetFileName(key);
        if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory))
        {
            return [];
        }

        return Directory.EnumerateFiles(directory, baseName + CorruptMarker + "*").ToArray();
    }

    /// <summary>Writes <paramref name="root"/> atomically via a temporary file rename with rolling valid backup and read-only safety.</summary>
    /// <param name="fullPath">The destination file path.</param>
    /// <param name="root">The JSON object to serialize.</param>
    internal static void WriteObjectAtomic(string fullPath, JsonObject root)
    {
        var directory = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        if (File.Exists(fullPath) && (File.GetAttributes(fullPath) & FileAttributes.ReadOnly) == 0 && TryReadValidJsonObjectForBackup(fullPath) is not null)
        {
            var backupPath = GetBackupPath(fullPath);
            if (File.Exists(backupPath) && (File.GetAttributes(backupPath) & FileAttributes.ReadOnly) != 0)
            {
                File.SetAttributes(backupPath, FileAttributes.Normal);
            }

            File.Copy(fullPath, backupPath, overwrite: true);
            if ((File.GetAttributes(backupPath) & FileAttributes.ReadOnly) != 0)
            {
                File.SetAttributes(backupPath, FileAttributes.Normal);
            }
        }

        var tempPath = $"{fullPath}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllText(tempPath, root.ToJsonString(SerializerOptions));
            File.Move(tempPath, fullPath, overwrite: true);
        }
        catch
        {
            if (File.Exists(tempPath))
            {
                try
                {
                    File.Delete(tempPath);
                }
                catch (IOException)
                {
                    // Best-effort cleanup of temp file.
                }
            }

            throw;
        }
    }

    private static Lock GetLock(string key) => PathLocks.GetOrAdd(key, static _ => new());

    private static FileStream? AcquireFileLock(string? fileName, string key)
    {
        if (string.IsNullOrWhiteSpace(fileName))
        {
            return null;
        }

        var directory = Path.GetDirectoryName(key);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var lockPath = GetLockPath(key);
        var deadline = DateTimeOffset.UtcNow + LockTimeout;
        using var waitEvent = new ManualResetEventSlim(false);
        while (true)
        {
            try
            {
                return new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException) when (DateTimeOffset.UtcNow < deadline)
            {
                var remaining = deadline - DateTimeOffset.UtcNow;
                var waitTime = remaining < LockRetryDelay ? remaining : LockRetryDelay;
                if (waitTime > TimeSpan.Zero)
                {
                    waitEvent.Wait(waitTime);
                }
            }
        }
    }

    private static T? DeserializeSection<T>(JsonObject root, string sectionKey)
        where T : class
    {
        if (root[sectionKey] is not { } node)
        {
            return null;
        }

        try
        {
            return node.Deserialize<T>(SerializerOptions);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static JsonNode? SerializePreservingUnknownFields<T>(JsonNode? existingNode, T next)
        where T : class
    {
        var nextNode = JsonSerializer.SerializeToNode(next, SerializerOptions);
        if (existingNode is not JsonObject existingObj || nextNode is not JsonObject nextObj)
        {
            return nextNode;
        }

        var knownProps = GetKnownPropertyNames(typeof(T));
        if (knownProps is null)
        {
            return nextNode;
        }

        foreach (var (propName, propValue) in existingObj)
        {
            if (!knownProps.Contains(propName) && !nextObj.ContainsKey(propName))
            {
                nextObj[propName] = propValue?.DeepClone();
            }
        }

        return nextObj;
    }

    private static HashSet<string>? GetKnownPropertyNames(Type type)
        => KnownPropertyNames.GetOrAdd(type, static t =>
        {
            if (typeof(IDictionary).IsAssignableFrom(t)
                || typeof(JsonNode).IsAssignableFrom(t)
                || t.GetInterfaces().Any(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IDictionary<,>)))
            {
                return null;
            }

            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var prop in t.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                names.Add(prop.Name);
                if (prop.GetCustomAttribute<JsonPropertyNameAttribute>() is { Name.Length: > 0 } attr)
                {
                    names.Add(attr.Name);
                }
            }

            return names;
        });

    private static long GetSectionTimestamp(JsonObject root, string sectionKey)
        => root[TimestampsKey] is JsonObject map
           && map[sectionKey] is JsonValue value
           && value.TryGetValue<long>(out var ticks)
            ? ticks
            : 0;

    private static void SetSectionTimestamp(JsonObject root, string sectionKey, long ticks)
    {
        if (root[TimestampsKey] is not JsonObject map)
        {
            map = new JsonObject();
            root[TimestampsKey] = map;
        }

        map[sectionKey] = ticks;
    }

    private static JsonObject? TryReadValidJsonObjectForBackup(string path)
    {
        var text = File.ReadAllText(path);
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        try
        {
            return JsonNode.Parse(text) as JsonObject;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static void QuarantineCorruptFile(string key)
    {
        try
        {
            if (!File.Exists(key))
            {
                return;
            }

            var stamp = DateTimeOffset.UtcNow.ToString("yyyyMMddHHmmssfff", System.Globalization.CultureInfo.InvariantCulture);
            var quarantinePath = $"{key}{CorruptMarker}{stamp}-{Guid.NewGuid():N}";
            File.Move(key, quarantinePath, overwrite: false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Leave file untouched if filesystem denies move.
        }
    }

    private string ResolveKey(string? fileName)
        => string.IsNullOrWhiteSpace(fileName)
            ? "<memory>"
            : this.ResolvePath(fileName);

    private JsonObject LoadRootLocked(string? fileName, string key)
    {
        if (string.IsNullOrWhiteSpace(fileName))
        {
            return this._inMemory.GetOrAdd(key, static _ => new JsonObject());
        }

        if (File.Exists(key))
        {
            // Transient IOException / UnauthorizedAccessException intentionally propagate so healthy files are never quarantined.
            var text = File.ReadAllText(key);
            if (string.IsNullOrWhiteSpace(text))
            {
                return new JsonObject();
            }

            try
            {
                if (JsonNode.Parse(text) is JsonObject parsed)
                {
                    return parsed;
                }
            }
            catch (JsonException)
            {
                // Genuine JSON corruption — quarantine below and fall back to valid .bak if present.
            }

            QuarantineCorruptFile(key);
        }

        var backupPath = GetBackupPath(key);
        if (File.Exists(backupPath))
        {
            try
            {
                var backupText = File.ReadAllText(backupPath);
                if (!string.IsNullOrWhiteSpace(backupText) && JsonNode.Parse(backupText) is JsonObject backupRoot)
                {
                    try
                    {
                        File.Copy(backupPath, key, overwrite: true);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        // Return parsed backup even if rewriting primary path failed.
                    }

                    return backupRoot;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                // Ignore unreadable or corrupt backup.
            }
        }

        return new JsonObject();
    }

    private void SaveRootLocked(string? fileName, string key, JsonObject root)
    {
        if (string.IsNullOrWhiteSpace(fileName))
        {
            this._inMemory[key] = root;
            return;
        }

        WriteObjectAtomic(key, root);
    }
}
