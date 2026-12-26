// <copyright file="TestAccountRegistry.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

using System.IO;
using System.Text.Json;

/// <summary>
/// Tracks test &amp; bulk GM accounts created by Test Tools (C5) so they are hidden from rankings/website,
/// blocked from real-player trades/coins/VIP, and cleanly deleted without touching real player accounts.
/// </summary>
public static class TestAccountRegistry
{
    /// <summary>Default registry file name under <c>save/</c>.</summary>
    public const string FileName = "test-accounts.json";

    private static readonly object Gate = new();
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private static HashSet<string>? _cached;
    private static string? _loadedPath;

    /// <summary>Gets or sets a registry path override (tests only).</summary>
    public static Func<string>? RegistryPathForTests { get; set; }

    /// <summary>Resolves the default <c>save/test-accounts.json</c> path.</summary>
    /// <param name="baseDirectory">Application base directory.</param>
    /// <returns>Resolved file path.</returns>
    public static string ResolveDefaultPath(string baseDirectory)
    {
        if (RegistryPathForTests is not null)
        {
            return RegistryPathForTests();
        }

        var saveDir = Path.GetFullPath(Path.Combine(baseDirectory, "..", "save"));
        return Path.Combine(saveDir, FileName);
    }

    /// <summary>Registers a batch of test account login names.</summary>
    /// <param name="loginNames">Login names created by Test Tools.</param>
    /// <param name="path">Optional registry path override.</param>
    public static void Register(IEnumerable<string> loginNames, string? path = null)
    {
        var target = path ?? ResolveDefaultPath(AppContext.BaseDirectory);
        lock (Gate)
        {
            var set = LoadLocked(target);
            foreach (var name in loginNames)
            {
                if (!string.IsNullOrWhiteSpace(name))
                {
                    set.Add(name.Trim());
                }
            }

            SaveLocked(target, set);
        }
    }

    /// <summary>Takes single test accounts out of the register, after they were deleted.</summary>
    /// <param name="loginNames">Their login names.</param>
    /// <param name="path">Optional registry path override.</param>
    public static void Unregister(IEnumerable<string> loginNames, string? path = null)
    {
        var target = path ?? ResolveDefaultPath(AppContext.BaseDirectory);
        lock (Gate)
        {
            var set = LoadLocked(target);
            var count = set.Count;
            set.ExceptWith(loginNames);
            if (set.Count < count)
            {
                SaveLocked(target, set);
            }
        }
    }

    /// <summary>Returns all registered test account login names.</summary>
    /// <param name="path">Optional registry path override.</param>
    /// <returns>Snapshot of test account login names.</returns>
    public static IReadOnlyCollection<string> List(string? path = null)
    {
        var target = path ?? ResolveDefaultPath(AppContext.BaseDirectory);
        lock (Gate)
        {
            return LoadLocked(target).ToArray();
        }
    }

    /// <summary>Checks whether <paramref name="loginName"/> is a Test Tools test account.</summary>
    /// <param name="loginName">Account login name.</param>
    /// <param name="path">Optional registry path override.</param>
    /// <returns><c>true</c> if registered as a test account.</returns>
    public static bool IsTestAccount(string? loginName, string? path = null)
    {
        if (string.IsNullOrWhiteSpace(loginName))
        {
            return false;
        }

        var target = path ?? ResolveDefaultPath(AppContext.BaseDirectory);
        lock (Gate)
        {
            return LoadLocked(target).Contains(loginName.Trim());
        }
    }

    /// <summary>Clears all registered test account entries after deletion.</summary>
    /// <param name="path">Optional registry path override.</param>
    public static void Clear(string? path = null)
    {
        var target = path ?? ResolveDefaultPath(AppContext.BaseDirectory);
        lock (Gate)
        {
            _cached = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            _loadedPath = target;
            if (File.Exists(target))
            {
                File.Delete(target);
            }
        }
    }

    private static HashSet<string> LoadLocked(string path)
    {
        if (_cached is not null && string.Equals(_loadedPath, path, StringComparison.Ordinal))
        {
            return _cached;
        }

        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (File.Exists(path))
            {
                var list = JsonSerializer.Deserialize<List<string>>(File.ReadAllText(path));
                if (list is not null)
                {
                    foreach (var item in list)
                    {
                        if (!string.IsNullOrWhiteSpace(item))
                        {
                            set.Add(item.Trim());
                        }
                    }
                }
            }
        }
        catch
        {
        }

        _cached = set;
        _loadedPath = path;
        return set;
    }

    private static void SaveLocked(string path, HashSet<string> set)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(set.OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList(), JsonOptions));
        File.Move(tmp, path, overwrite: true);
        _cached = set;
        _loadedPath = path;
    }
}
