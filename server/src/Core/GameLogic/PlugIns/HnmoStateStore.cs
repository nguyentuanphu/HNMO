// <copyright file="HnmoStateStore.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;

/// <summary>
/// Process-synchronized, atomic multi-section JSON store backing <c>hnmo-state.json</c>.
/// </summary>
public class HnmoStateStore : IHnmoStateStore
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
    };

    /// <summary>Gets the process synchronization lock protecting state file reads and writes.</summary>
    public static object SyncRoot { get; } = new();

    /// <summary>Gets the default shared instance.</summary>
    public static HnmoStateStore Shared { get; } = new();

    /// <inheritdoc />
    public T? Read<T>(string? fileName, string sectionKey)
        where T : class
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sectionKey);

        if (string.IsNullOrWhiteSpace(fileName))
        {
            return null;
        }

        var fullPath = HnmoSaveFolder.ResolveStatePath(fileName);
        lock (SyncRoot)
        {
            var root = ReadObjectLocked(fullPath);
            if (!root.TryGetPropertyValue(sectionKey, out var section) || section is null)
            {
                return null;
            }

            return section.Deserialize<T>(SerializerOptions);
        }
    }

    /// <inheritdoc />
    public T Update<T>(string? fileName, string sectionKey, Func<T?, T> update)
        where T : class
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sectionKey);
        ArgumentNullException.ThrowIfNull(update);

        if (string.IsNullOrWhiteSpace(fileName))
        {
            return update(null);
        }

        var fullPath = HnmoSaveFolder.ResolveStatePath(fileName);
        lock (SyncRoot)
        {
            var root = ReadObjectLocked(fullPath);
            T? current = null;
            if (root.TryGetPropertyValue(sectionKey, out var existing) && existing is not null)
            {
                current = existing.Deserialize<T>(SerializerOptions);
            }

            var next = update(current);
            root[sectionKey] = JsonSerializer.SerializeToNode(next, SerializerOptions);
            WriteObjectAtomic(fullPath, root);
            return next;
        }
    }

    /// <summary>Writes <paramref name="root"/> atomically via a temporary file rename.</summary>
    /// <param name="fullPath">The destination file path.</param>
    /// <param name="root">The JSON object to serialize.</param>
    internal static void WriteObjectAtomic(string fullPath, JsonObject root)
    {
        var directory = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var tempPath = fullPath + ".tmp";
        var json = root.ToJsonString(SerializerOptions);
        File.WriteAllText(tempPath, json);
        File.Move(tempPath, fullPath, overwrite: true);
    }

    private static JsonObject ReadObjectLocked(string fullPath)
    {
        if (!File.Exists(fullPath))
        {
            return [];
        }

        var text = File.ReadAllText(fullPath);
        if (string.IsNullOrWhiteSpace(text))
        {
            return [];
        }

        return JsonNode.Parse(text) as JsonObject ?? [];
    }
}
