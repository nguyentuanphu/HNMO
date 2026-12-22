// <copyright file="LastGoodStateSection.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.Interfaces;

using System.Collections.Concurrent;
using System.IO;
using System.Text.Json;

/// <summary>
/// Reads one section of a state file (<c>hnmo-state.json</c>) for a program which doesn't keep that file open itself. While
/// the file is missing, damaged or can't be read, the last good state counts: what this program read before, else the
/// <c>.bak</c> file. So features which the host paused don't become active because of a damaged file.
/// </summary>
public static class LastGoodStateSection
{
    private static readonly ConcurrentDictionary<(string File, string Section), JsonElement?> Known = new();

    /// <summary>Reads the section.</summary>
    /// <param name="stateFile">The state file.</param>
    /// <param name="section">The section key.</param>
    /// <returns>The section; <c>null</c> when the last good state has none.</returns>
    public static JsonElement? Read(string stateFile, string section)
    {
        var key = (Path.GetFullPath(stateFile), section);
        if (TryRead(key.Item1, section, out var current))
        {
            Known[key] = current;
            return current;
        }

        return Known.TryGetValue(key, out var last) ? last
            : TryRead(key.Item1 + ".bak", section, out var backup) ? backup
            : null;
    }

    private static bool TryRead(string path, string section, out JsonElement? value)
    {
        value = null;
        try
        {
            // Another program can replace the file meanwhile.
            if (!File.Exists(path))
            {
                return false;
            }

            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var document = JsonDocument.Parse(stream);
            if (document.RootElement.ValueKind != JsonValueKind.Object
                || !document.RootElement.TryGetProperty("sections", out var sections)
                || sections.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            value = sections.TryGetProperty(section, out var found) ? found.Clone() : null;
            return true;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
