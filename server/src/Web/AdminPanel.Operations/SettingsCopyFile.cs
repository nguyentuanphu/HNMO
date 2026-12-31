// <copyright file="SettingsCopyFile.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

using System.IO;
using System.Text.Json;
using HNMO.GameLogic.PlugIns;

/// <summary>
/// Hands the settings of a page from the panel of one season to the panel of another: each season is a program of its own
/// with its own database, but all of them use one save folder.
/// </summary>
/// <param name="path">The file; <c>null</c> for the one in the save folder.</param>
public sealed class SettingsCopyFile(string? path = null)
{
    /// <summary>How long copied settings can be taken over.</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromHours(1);

    private readonly string _path = path ?? Path.Combine(
        Path.GetDirectoryName(HnmoStateStore.ResolveSharedStateFilePath(HnmoStateStore.StateFileName)!)!,
        "hnmo-settings-copy.json");

    /// <summary>Puts settings ready for the other seasons; they take the place of what was copied before.</summary>
    /// <param name="copy">The settings.</param>
    public void Write(SettingsCopy copy)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(this._path)!);
        var temporary = $"{this._path}.{Guid.NewGuid():N}.tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(copy));
        File.Move(temporary, this._path, overwrite: true);
    }

    /// <summary>Reads what another season copied for a page.</summary>
    /// <param name="page">The route of the page.</param>
    /// <param name="season">This season.</param>
    /// <returns>The settings; <c>null</c> when there are none, when they are too old or this season's own.</returns>
    public SettingsCopy? Read(string page, string season)
    {
        this.TryRead(page, season, out var copy, out _);
        return copy;
    }

    /// <summary>Reads what another season copied for a page and reports whether the snapshot file was corrupt.</summary>
    /// <param name="page">The route of the page.</param>
    /// <param name="season">This season.</param>
    /// <param name="copy">The settings when valid.</param>
    /// <param name="isCorrupt"><c>true</c> if the file exists but is truncated or contains corrupt JSON.</param>
    /// <returns><c>true</c> when a valid copy for this page was found.</returns>
    public bool TryRead(string page, string season, out SettingsCopy? copy, out bool isCorrupt)
    {
        copy = null;
        isCorrupt = false;
        try
        {
            if (!File.Exists(this._path))
            {
                return false;
            }

            var raw = File.ReadAllText(this._path);
            if (string.IsNullOrWhiteSpace(raw))
            {
                isCorrupt = true;
                return false;
            }

            var parsed = JsonSerializer.Deserialize<SettingsCopy>(raw);
            if (parsed is not { PlugIns: not null, Things: not null })
            {
                isCorrupt = true;
                return false;
            }

            if (string.Equals(parsed.Page, page, StringComparison.OrdinalIgnoreCase)
                && parsed.Season != season
                && DateTime.UtcNow - parsed.AtUtc < Lifetime)
            {
                copy = parsed;
                return true;
            }

            return false;
        }
        catch (JsonException)
        {
            isCorrupt = true;
            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
