// <copyright file="PrimarySeasonFile.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

using System.Globalization;
using System.IO;

/// <summary>
/// The file <c>save/primary-season</c>, which the launcher writes while it runs: the season whose admin panel and game port
/// HNMO shows, and that panel's port, on one line ("s9 8096"). The tray icon, <c>start-hnmo.sh</c> and the server programs
/// read it; only the launcher knows which season really runs. Without the file each of them follows the settings.
/// </summary>
public static class PrimarySeasonFile
{
    /// <summary>The file's name in the save folder.</summary>
    public const string FileName = "primary-season";

    /// <summary>Reads the file.</summary>
    /// <param name="saveFolder">The save folder.</param>
    /// <returns>The season and its admin port, or <c>null</c>.</returns>
    public static (string Season, int AdminPort)? Read(string saveFolder)
    {
        try
        {
            var file = Path.Combine(saveFolder, FileName);
            var parts = File.Exists(file) ? File.ReadAllText(file).Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) : [];
            return parts.Length == 2 && int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var port) && port is >= 1 and <= 65535
                ? (parts[0], port)
                : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Writes the file (never half of it).</summary>
    /// <param name="saveFolder">The save folder.</param>
    /// <param name="season">The season's key.</param>
    /// <param name="adminPort">Its admin port.</param>
    public static void Write(string saveFolder, string season, int adminPort)
    {
        var file = Path.Combine(saveFolder, FileName);
        File.WriteAllText(file + ".new", string.Create(CultureInfo.InvariantCulture, $"{season} {adminPort}\n"));
        File.Move(file + ".new", file, true);
    }

    /// <summary>Takes the file away.</summary>
    /// <param name="saveFolder">The save folder.</param>
    public static void Delete(string saveFolder)
    {
        try
        {
            File.Delete(Path.Combine(saveFolder, FileName));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Written again when the launcher knows the season.
        }
    }
}
