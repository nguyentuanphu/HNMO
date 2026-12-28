// <copyright file="FileHnmoStateStore.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.Collections.Concurrent;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;

/// <summary>Default atomic JSON file adapter behind <see cref="IHnmoStateStore"/> so the row store can replace it later.</summary>
internal sealed class FileHnmoStateStore : IHnmoStateStore
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private static readonly ConcurrentDictionary<string, Lock> PathLocks = new(StringComparer.OrdinalIgnoreCase);

    private readonly ConcurrentDictionary<string, JsonObject> _inMemory = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Gets the shared default instance.</summary>
    public static IHnmoStateStore Instance { get; } = new FileHnmoStateStore();

    /// <inheritdoc />
    public T? Read<T>(string? fileName, string sectionKey)
        where T : class
    {
        var key = ResolveKey(fileName);
        lock (GetLock(key))
        {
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
        var key = ResolveKey(fileName);
        lock (GetLock(key))
        {
            var root = this.LoadRootLocked(fileName, key);
            T? current = null;
            if (root[sectionKey] is { } node)
            {
                try
                {
                    current = node.Deserialize<T>(JsonOptions);
                }
                catch (JsonException)
                {
                    current = null;
                }
            }

            var next = update(current);
            root[sectionKey] = JsonSerializer.SerializeToNode(next, JsonOptions);
            this.SaveRootLocked(fileName, key, root);
            return next;
        }
    }

    private static Lock GetLock(string key) => PathLocks.GetOrAdd(key, static _ => new());

    private static string ResolveKey(string? fileName)
        => string.IsNullOrWhiteSpace(fileName)
            ? "<memory>"
            : Path.IsPathRooted(fileName)
                ? Path.GetFullPath(fileName)
                : Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, fileName));

    private JsonObject LoadRootLocked(string? fileName, string key)
    {
        if (string.IsNullOrWhiteSpace(fileName))
        {
            return this._inMemory.GetOrAdd(key, static _ => new JsonObject());
        }

        if (!File.Exists(key))
        {
            return new JsonObject();
        }

        try
        {
            var text = File.ReadAllText(key);
            return JsonNode.Parse(text) as JsonObject ?? new JsonObject();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return new JsonObject();
        }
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

        var tempPath = $"{key}.{Guid.NewGuid():N}.tmp";
        File.WriteAllText(tempPath, root.ToJsonString(JsonOptions));
        File.Move(tempPath, key, overwrite: true);
    }
}
