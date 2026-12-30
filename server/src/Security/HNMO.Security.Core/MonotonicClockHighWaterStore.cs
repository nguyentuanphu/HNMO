// <copyright file="MonotonicClockHighWaterStore.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Security.Core;

using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Threading;

/// <summary>
/// Thread-safe, atomic, AOT-compatible persistence store for monotonic <c>ClockHighWaterUtc</c> timestamps
/// used to detect OS clock rollbacks across restarts and disk reloads.
/// </summary>
public static class MonotonicClockHighWaterStore
{
    private static readonly ConcurrentDictionary<string, DateTimeOffset> MemoryHighWaterByPath =
        new(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);

    private static readonly Lock WriteLock = new();

    /// <summary>
    /// Reads the highest observed UTC timestamp from memory or <paramref name="stateFilePath"/>.
    /// </summary>
    /// <param name="stateFilePath">Absolute or relative path to the atomic clock high-water state file.</param>
    /// <returns>The persisted <see cref="DateTimeOffset"/> in UTC, or <see langword="null"/> if none exists.</returns>
    public static DateTimeOffset? Read(string? stateFilePath)
    {
        if (string.IsNullOrWhiteSpace(stateFilePath))
        {
            return null;
        }

        var fullPath = Path.GetFullPath(stateFilePath);
        DateTimeOffset? memoryValue = MemoryHighWaterByPath.TryGetValue(fullPath, out var cached) ? cached : null;
        DateTimeOffset? diskValue = ReadFromDiskOnly(fullPath);

        if (memoryValue is { } m && diskValue is { } d)
        {
            return m >= d ? m : d;
        }

        return memoryValue ?? diskValue;
    }

    /// <summary>
    /// Advances and atomically persists the monotonic <c>ClockHighWaterUtc</c> when <paramref name="candidateUtc"/>
    /// exceeds the current high-water mark.
    /// </summary>
    /// <param name="stateFilePath">Path to the atomic clock high-water state file.</param>
    /// <param name="candidateUtc">Observed UTC timestamp.</param>
    /// <returns>The resulting monotonic high-water timestamp.</returns>
    public static DateTimeOffset AdvanceAndPersist(string? stateFilePath, DateTimeOffset candidateUtc)
    {
        var utc = candidateUtc.ToUniversalTime();
        if (string.IsNullOrWhiteSpace(stateFilePath))
        {
            return utc;
        }

        var fullPath = Path.GetFullPath(stateFilePath);
        lock (WriteLock)
        {
            var existing = Read(fullPath);
            var next = existing is { } prev && prev > utc ? prev : utc;
            MemoryHighWaterByPath[fullPath] = next;

            if (existing is { } e && next <= e && File.Exists(fullPath))
            {
                return next;
            }

            WriteAtomically(fullPath, next);
            return next;
        }
    }

    /// <summary>
    /// Clears the in-memory high-water cache (for isolated unit tests).
    /// </summary>
    public static void ClearCacheForTests() => MemoryHighWaterByPath.Clear();

    private static DateTimeOffset? ReadFromDiskOnly(string fullPath)
    {
        try
        {
            if (!File.Exists(fullPath))
            {
                return null;
            }

            var bytes = File.ReadAllBytes(fullPath);
            if (bytes.Length == 0)
            {
                return null;
            }

            using var doc = JsonDocument.Parse(bytes);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            if (doc.RootElement.TryGetProperty("clockHighWaterUtc"u8, out var prop)
                && prop.ValueKind == JsonValueKind.String
                && DateTimeOffset.TryParse(
                    prop.GetString(),
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                    out var parsed))
            {
                return parsed;
            }

            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    private static void WriteAtomically(string fullPath, DateTimeOffset value)
    {
        try
        {
            var dir = Path.GetDirectoryName(fullPath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            var tmpPath = fullPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            using (var stream = new FileStream(tmpPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = false }))
            {
                writer.WriteStartObject();
                writer.WriteString("clockHighWaterUtc", value.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture));
                writer.WriteEndObject();
            }

            File.Move(tmpPath, fullPath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Best-effort atomic persistence; memory high-water remains enforced.
        }
    }
}
