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
        try
        {
            return File.Exists(this._path)
                && JsonSerializer.Deserialize<SettingsCopy>(File.ReadAllText(this._path)) is { PlugIns: not null, Things: not null } copy
                && string.Equals(copy.Page, page, StringComparison.OrdinalIgnoreCase)
                && copy.Season != season
                && DateTime.UtcNow - copy.AtUtc < Lifetime
                ? copy
                : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }
}
