// <copyright file="FolderIdentity.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.Interfaces;

using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

/// <summary>
/// The code of an HNMO folder, which the weekly and the setup report send to the HNMO developer's hub as <c>folder</c> and
/// the licence's folder limit keeps its seat under: the first 16 hex digits of the SHA-256 of the folder's install id
/// alone (owner, 13 Dec 2026). The install id is random, made once and kept in the folder's save folder
/// (<see cref="InstallIdFileName"/>), so every program of the folder (Season 6.3, Season 9, the Arena) sends the same code,
/// a folder moved to another path (or restored there with "move the server here") keeps it, and two folders with the
/// same install id (a copy, or a move whose old folder still runs) count as one.
/// Versions up to 1.0.5 hashed <c>installId|path</c> (<see cref="LegacyCodeOf"/>); that code is sent beside the new one
/// as <c>legacyFolder</c>, so the hub and the seats of this computer take the folder's old entry over instead of counting
/// it twice.
/// </summary>
public static class FolderIdentity
{
    /// <summary>The file in the save folder which keeps the install id.</summary>
    public const string InstallIdFileName = "install-id";

    /// <summary>The code of a folder: the first 16 hex digits of the SHA-256 of its install id.</summary>
    /// <param name="installId">The folder's install id.</param>
    /// <returns>16 lower-case hex digits.</returns>
    public static string CodeOf(string installId)
    {
        ArgumentNullException.ThrowIfNull(installId);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(installId)))[..16].ToLowerInvariant();
    }

    /// <summary>The code versions up to 1.0.5 sent: the first 16 hex digits of the SHA-256 of <c>installId|path</c>.</summary>
    /// <param name="installId">The folder's install id.</param>
    /// <param name="folderPath">The folder's absolute path (<see cref="FolderOf"/>).</param>
    /// <returns>16 lower-case hex digits.</returns>
    public static string LegacyCodeOf(string installId, string folderPath)
    {
        ArgumentNullException.ThrowIfNull(installId);
        ArgumentNullException.ThrowIfNull(folderPath);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(installId + "|" + folderPath)))[..16].ToLowerInvariant();
    }

    /// <summary>
    /// The folder a save folder belongs to (its parent), as an absolute path without a trailing separator. On Windows,
    /// whose paths ignore case, in upper case, so that the programs of a folder started by differently written paths
    /// still agree.
    /// </summary>
    /// <param name="saveDirectory">The save folder.</param>
    /// <returns>The folder's path.</returns>
    public static string FolderOf(string saveDirectory)
    {
        var save = Path.GetFullPath(saveDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var folder = Path.GetDirectoryName(save) ?? save;
        folder = folder.Length > 1 ? folder.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) : folder;
        return OperatingSystem.IsWindows() ? folder.ToUpperInvariant() : folder;
    }

    /// <summary>The code of the folder a save folder belongs to; makes the install id on the first call.</summary>
    /// <param name="saveDirectory">The save folder.</param>
    /// <returns>The code.</returns>
    public static string CodeForSaveDirectory(string saveDirectory) => CodeOf(ReadOrCreateInstallId(saveDirectory));

    /// <summary>The code (<see cref="CodeOf"/>) and the code up to 1.0.5 (<see cref="LegacyCodeOf"/>) of a save folder's folder.</summary>
    /// <param name="saveDirectory">The save folder.</param>
    /// <returns>Both codes; makes the install id on the first call.</returns>
    public static (string Code, string LegacyCode) CodesForSaveDirectory(string saveDirectory)
    {
        var installId = ReadOrCreateInstallId(saveDirectory);
        return (CodeOf(installId), LegacyCodeOf(installId, FolderOf(saveDirectory)));
    }

    /// <summary>
    /// Reads the folder's install id, or makes it (32 random hex digits). Two programs starting at once agree: the file is
    /// written beside and moved into place only when there is none yet, and the loser reads the winner's.
    /// </summary>
    /// <param name="saveDirectory">The save folder.</param>
    /// <returns>The install id.</returns>
    public static string ReadOrCreateInstallId(string saveDirectory)
    {
        var file = Path.Combine(saveDirectory, InstallIdFileName);
        if (TryRead(file) is { } existing)
        {
            return existing;
        }

        Directory.CreateDirectory(saveDirectory);

        // Everything below runs under the file's lock (the same one the shared state files use), so two programs starting
        // together (Season 6.3, Season 9 and the Arena from one launcher) never both decide "there is none" and make two
        // ids: the second one waits, reads the first one's id and returns it. When the lock can't be had (read-only
        // folder, odd file system) it goes on without, as before.
        using var guard = SharedStateFile.Lock(file);
        if (TryRead(file) is { } afterLock)
        {
            return afterLock;
        }

        var made = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
        var temporary = $"{file}.{Environment.ProcessId}.{Guid.NewGuid():N}.tmp";
        File.WriteAllText(temporary, made);
        try
        {
            File.Move(temporary, file, overwrite: guard is not null || (File.Exists(file) && TryRead(file) is null));
            return made;
        }
        catch (IOException) when (TryRead(file) is { } other)
        {
            // Another program of the folder made it first (only without the lock).
            return other;
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    /// <summary>The code of a save folder when its install id already exists; never creates files or locks.</summary>
    /// <param name="saveDirectory">The save folder.</param>
    /// <returns>The code, or <c>null</c> when the folder has no install id yet.</returns>
    public static string? TryReadCodeForSaveDirectory(string saveDirectory)
        => TryReadInstallId(saveDirectory) is { } installId ? CodeOf(installId) : null;

    /// <summary>The code and legacy code of a save folder when its install id already exists; never creates files or locks.</summary>
    /// <param name="saveDirectory">The save folder.</param>
    /// <returns>Both codes, or <c>null</c> when the folder has no install id yet.</returns>
    public static (string Code, string LegacyCode)? TryReadCodesForSaveDirectory(string saveDirectory)
    {
        if (TryReadInstallId(saveDirectory) is not { } installId)
        {
            return null;
        }

        return (CodeOf(installId), LegacyCodeOf(installId, FolderOf(saveDirectory)));
    }

    /// <summary>Reads the install id of a save folder without making one.</summary>
    /// <param name="saveDirectory">The save folder.</param>
    /// <returns>The install id; <c>null</c> when the folder has none (yet).</returns>
    public static string? ReadInstallId(string saveDirectory) => TryRead(Path.Combine(saveDirectory, InstallIdFileName));

    /// <summary>Reads the install id of a save folder without creating directories, locks, or files.</summary>
    /// <param name="saveDirectory">The save folder.</param>
    /// <returns>The install id; <c>null</c> when the folder has none (yet).</returns>
    public static string? TryReadInstallId(string saveDirectory) => ReadInstallId(saveDirectory);

    /// <summary>Whether a text (trimmed) is an install id: 16 to 64 hex digits.</summary>
    /// <param name="text">The text.</param>
    /// <returns><c>true</c> if it is one.</returns>
    public static bool IsInstallId(string? text) => text is { Length: >= 16 and <= 64 } && text.All(char.IsAsciiHexDigit);

    private static string? TryRead(string file)
    {
        // A read may meet a rename in progress or a virus scanner: look again a few times before "there is none", or a
        // folder would swap its id for a new one (and so its folder code) over a passing sharing violation.
        for (var attempt = 0; attempt < 5; attempt++)
        {
            try
            {
                if (!File.Exists(file))
                {
                    return null;
                }

                using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(stream);
                var text = reader.ReadToEnd().Trim();
                return IsInstallId(text) ? text : null;
            }
            catch (IOException) when (attempt < 4)
            {
                System.Threading.Thread.Sleep(20);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return null;
            }
        }

        return null;
    }
}
