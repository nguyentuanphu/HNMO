// <copyright file="FolderLicenceFiles.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

/// <summary>Where the licence of a folder is: what the launcher and the server have to know both.</summary>
public static class FolderLicenceFiles
{
    /// <summary>The name of the licence file of versions up to 1.0.8.</summary>
    public const string OldFileName = "license.hnmo";

    /// <summary>The ending of the second copy beside the state file; it stays on its computer, in no backup.</summary>
    public const string CopyExtension = ".licence";

    private const string LicenceProperty = "Licence";
    private const string TakenFileProperty = "TakenLicenceFile";

    /// <summary>Gets the second copy of the licence.</summary>
    /// <param name="stateFile">The state file (<c>save/developer-hub.json</c>).</param>
    /// <returns>The path.</returns>
    public static string CopyOf(string stateFile) => stateFile + CopyExtension;

    /// <summary>Gets the places where versions up to 1.0.8 looked for the file.</summary>
    /// <param name="folder">The HNMO folder.</param>
    /// <param name="serverDirectory">The folder of the server's program.</param>
    /// <param name="configuredPath">The path in the host settings, if any.</param>
    /// <returns>The full paths, the most important first.</returns>
    public static IReadOnlyList<string> OldFiles(string folder, string serverDirectory, string? configuredPath)
    {
        var files = new List<string>();
        if (!string.IsNullOrWhiteSpace(configuredPath))
        {
            files.Add(Path.GetFullPath(Path.Combine(folder, configuredPath)));
            files.Add(Path.GetFullPath(Path.Combine(serverDirectory, configuredPath)));
        }

        files.Add(Path.GetFullPath(Path.Combine(folder, OldFileName)));
        files.Add(Path.GetFullPath(Path.Combine(serverDirectory, OldFileName)));
        return files.Distinct(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal).ToList();
    }

    /// <summary>Reads the stored licence; from the second copy when the state file is damaged, gone or was written anew without it.</summary>
    /// <param name="stateFile">The state file.</param>
    /// <returns>The licence's text; <c>null</c> without one.</returns>
    /// <exception cref="IOException">The file is there, but another program holds it.</exception>
    /// <exception cref="UnauthorizedAccessException">This user may not read it.</exception>
    public static string? ReadStored(string stateFile)
    {
        if (TryReadProperty(stateFile, LicenceProperty, out var licence) && licence is { Length: > 0 })
        {
            return licence;
        }

        var copy = CopyOf(stateFile);
        return File.Exists(copy) && File.ReadAllText(copy) is { Length: > 0 } text ? text : null;
    }

    /// <summary>Whether a licence file of an earlier version was taken over, so that it isn't needed any more.</summary>
    /// <param name="stateFile">The state file.</param>
    /// <param name="file">The content of the licence file.</param>
    /// <returns><c>true</c>, if a licence is stored in both places and this file was the source of it or of an earlier one.</returns>
    public static bool IsTakenOver(string stateFile, byte[] file)
        => TryReadProperty(stateFile, TakenFileProperty, out var taken)
            && string.Equals(taken, HashOf(file), StringComparison.Ordinal)
            && TryReadProperty(stateFile, LicenceProperty, out var licence)
            && licence is { Length: > 0 }
            && File.Exists(CopyOf(stateFile))
            && string.Equals(File.ReadAllText(CopyOf(stateFile)), licence, StringComparison.Ordinal);

    /// <summary>
    /// Makes the second copy the same as the licence in the state file: it can be an older one, or missing, when the power
    /// went off between the two writes, the disk was full or two seasons wrote at once. It never changes the state file.
    /// </summary>
    /// <param name="stateFile">The state file.</param>
    public static void RenewCopy(string stateFile)
    {
        try
        {
            // Compared again after each write: another season may have stored a newer licence meanwhile.
            for (var attempt = 0; attempt < 5; attempt++)
            {
                if (!TryReadProperty(stateFile, LicenceProperty, out var licence) || licence is not { Length: > 0 })
                {
                    return;
                }

                var copy = CopyOf(stateFile);
                if (File.Exists(copy) && string.Equals(File.ReadAllText(copy), licence, StringComparison.Ordinal))
                {
                    return;
                }

                SharedStateFile.Replace(copy, licence);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The licence itself is in the state file; the copy is tried again at the next reading.
        }
    }

    /// <summary>Puts the licence this folder has now into a state file from a backup: a backup never brings an older one back.</summary>
    /// <param name="stateFile">The state file of the folder, still from before the restore.</param>
    /// <param name="restored">The state file of the backup.</param>
    /// <returns>What to write; the backup's own content when the folder has no licence.</returns>
    public static byte[] KeepLicenceOf(string stateFile, byte[] restored)
    {
        if (ReadStored(stateFile) is not { Length: > 0 } licence)
        {
            return restored;
        }

        try
        {
            var text = Encoding.UTF8.GetString(restored).TrimStart('\uFEFF');
            if (JsonNode.Parse(text) is not JsonObject state)
            {
                return restored;
            }

            TryReadProperty(stateFile, TakenFileProperty, out var taken);
            state[LicenceProperty] = licence;
            state[TakenFileProperty] = taken;
            return Encoding.UTF8.GetBytes(state.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (JsonException)
        {
            // The second copy beside the file still has the licence.
            return restored;
        }
    }

    /// <summary>Gets the mark by which a file is known again.</summary>
    /// <param name="file">Its content.</param>
    /// <returns>The SHA-256 in hexadecimal.</returns>
    public static string HashOf(byte[] file) => Convert.ToHexString(SHA256.HashData(file));

    // false: there is no state file, or nobody can make sense of it.
    private static bool TryReadProperty(string stateFile, string name, out string? value)
    {
        value = null;
        if (!File.Exists(stateFile))
        {
            return false;
        }

        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(stateFile, Encoding.UTF8));
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            value = document.RootElement.TryGetProperty(name, out var property) && property.ValueKind == JsonValueKind.String ? property.GetString() : null;
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
