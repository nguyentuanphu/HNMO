// <copyright file="FileHnmoStateStore.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.Collections.Concurrent;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;

/// <summary>Default cross-process locked, atomic JSON file adapter behind <see cref="IHnmoStateStore"/> with monotonic section timestamps and corrupt-file quarantine.</summary>
public sealed class FileHnmoStateStore : IHnmoStateStore
{
    private const string TimestampsKey = "__sectionTimestamps";
    private const string CorruptMarker = ".corrupt-";
    private const string BackupExtension = ".bak";
    private const string LockExtension = ".lock";
    private static readonly TimeSpan LockTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan LockRetryDelay = TimeSpan.FromMilliseconds(10);
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private static readonly ConcurrentDictionary<string, Lock> PathLocks = new(StringComparer.OrdinalIgnoreCase);

    private readonly ConcurrentDictionary<string, JsonObject> _inMemory = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Gets the shared default instance.</summary>
    public static IHnmoStateStore Instance { get; } = new FileHnmoStateStore();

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

    /// <inheritdoc />
    public T? Read<T>(string? fileName, string sectionKey)
        where T : class
    {
        var key = ResolveKey(fileName);
        lock (GetLock(key))
        {
            using var fileLock = AcquireFileLock(fileName, key);
            var root = this.LoadRootLocked(fileName, key);
            if (root[sectionKey] is not { } node)
            {
                return null;
            }

            try
            {
                return node.Deserialize<T>(JsonOptions);
            }
            catch (JsonException)
            {
                return null;
            }
        }
    }

    /// <inheritdoc />
    public T Update<T>(string? fileName, string sectionKey, Func<T?, T> update)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(update);
        var key = ResolveKey(fileName);
        lock (GetLock(key))
        {
            using var fileLock = AcquireFileLock(fileName, key);
            var root = this.LoadRootLocked(fileName, key);
            var current = DeserializeSection<T>(root, sectionKey);
            var next = update(current);
            root[sectionKey] = JsonSerializer.SerializeToNode(next, JsonOptions);
            var existingTicks = GetSectionTimestamp(root, sectionKey);
            SetSectionTimestamp(root, sectionKey, Math.Max(existingTicks + 1, DateTimeOffset.UtcNow.UtcTicks));
            this.SaveRootLocked(fileName, key, root);
            return next;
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
        ArgumentNullException.ThrowIfNull(update);
        var key = ResolveKey(fileName);
        lock (GetLock(key))
        {
            using var fileLock = AcquireFileLock(fileName, key);
            var root = this.LoadRootLocked(fileName, key);
            var existingTicks = GetSectionTimestamp(root, sectionKey);
            if (timestampUtcTicks < existingTicks)
            {
                return false;
            }

            var current = DeserializeSection<T>(root, sectionKey);
            var next = update(current);
            root[sectionKey] = JsonSerializer.SerializeToNode(next, JsonOptions);
            SetSectionTimestamp(root, sectionKey, timestampUtcTicks);
            this.SaveRootLocked(fileName, key, root);
            return true;
        }
    }

    /// <summary>Gets the stored monotonic UTC tick timestamp for <paramref name="sectionKey"/>, or <c>0</c> if absent.</summary>
    /// <param name="fileName">The state file path (or empty for in-memory only).</param>
    /// <param name="sectionKey">The section key.</param>
    /// <returns>The stored UTC tick timestamp.</returns>
    public long GetSectionTimestampUtcTicks(string? fileName, string sectionKey)
    {
        var key = ResolveKey(fileName);
        lock (GetLock(key))
        {
            using var fileLock = AcquireFileLock(fileName, key);
            var root = this.LoadRootLocked(fileName, key);
            return GetSectionTimestamp(root, sectionKey);
        }
    }

    /// <summary>Lists all quarantined <c>.corrupt-*</c> files adjacent to <paramref name="fileName"/>.</summary>
    /// <param name="fileName">The state file path.</param>
    /// <returns>The matching quarantined file paths.</returns>
    public IReadOnlyList<string> ListQuarantinedFiles(string fileName)
    {
        var key = ResolveKey(fileName);
        var directory = Path.GetDirectoryName(key);
        var baseName = Path.GetFileName(key);
        if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory))
        {
            return [];
        }

        return Directory.EnumerateFiles(directory, baseName + CorruptMarker + "*").ToArray();
    }

    private static Lock GetLock(string key) => PathLocks.GetOrAdd(key, static _ => new());

    private static string ResolveKey(string? fileName)
        => string.IsNullOrWhiteSpace(fileName)
            ? "<memory>"
            : Path.IsPathRooted(fileName)
                ? Path.GetFullPath(fileName)
                : Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, fileName));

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
        while (true)
        {
            try
            {
                return new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException) when (DateTimeOffset.UtcNow < deadline)
            {
                Thread.Sleep(LockRetryDelay);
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
            return node.Deserialize<T>(JsonOptions);
        }
        catch (JsonException)
        {
            return null;
        }
    }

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

    private static JsonObject? TryParseJsonObject(string path)
    {
        try
        {
            var text = File.ReadAllText(path);
            return JsonNode.Parse(text) as JsonObject;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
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

    private JsonObject LoadRootLocked(string? fileName, string key)
    {
        if (string.IsNullOrWhiteSpace(fileName))
        {
            return this._inMemory.GetOrAdd(key, static _ => new JsonObject());
        }

        if (File.Exists(key))
        {
            if (TryParseJsonObject(key) is { } parsed)
            {
                return parsed;
            }

            QuarantineCorruptFile(key);
        }

        var backupPath = GetBackupPath(key);
        if (File.Exists(backupPath) && TryParseJsonObject(backupPath) is { } backupRoot)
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

        return new JsonObject();
    }

    private void SaveRootLocked(string? fileName, string key, JsonObject root)
    {
        if (string.IsNullOrWhiteSpace(fileName))
        {
            this._inMemory[key] = root;
            return;
        }

        var directory = Path.GetDirectoryName(key);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        if (File.Exists(key) && (File.GetAttributes(key) & FileAttributes.ReadOnly) == 0 && TryParseJsonObject(key) is not null)
        {
            var backupPath = GetBackupPath(key);
            if (File.Exists(backupPath) && (File.GetAttributes(backupPath) & FileAttributes.ReadOnly) != 0)
            {
                File.SetAttributes(backupPath, FileAttributes.Normal);
            }

            File.Copy(key, backupPath, overwrite: true);
            if ((File.GetAttributes(backupPath) & FileAttributes.ReadOnly) != 0)
            {
                File.SetAttributes(backupPath, FileAttributes.Normal);
            }
        }

        var tempPath = $"{key}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllText(tempPath, root.ToJsonString(JsonOptions));
            File.Move(tempPath, key, overwrite: true);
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
}
