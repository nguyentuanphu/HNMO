// <copyright file="DataProtectionKeyFolder.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Xml;

/// <summary>
/// The folder of the admin panel's data protection key ring in the save folder (<c>save/keys/data-protection</c>), and the
/// copy of the key files older versions kept in the server folder (<c>server/data-protection-keys</c>).
/// </summary>
/// <remarks>
/// The key ring protects the admin panel's sign-in cookies, the admin users' authenticator keys, the e-mail (SMTP)
/// password, the payment test keys and everything else stored with an <c>IDataProtector</c>. Kept in the save folder, it
/// goes into the save backups and comes back with a restore, so a backup restored onto a new HNMO folder can still read
/// those values. Without it they would be unreadable there.
/// </remarks>
public static class DataProtectionKeyFolder
{
    /// <summary>The key ring's folder, relative to the save folder (forward slashes, as in a backup).</summary>
    public const string RelativePath = "keys/data-protection";

    /// <summary>The folder older versions kept the key ring in, relative to the server program's working folder.</summary>
    public const string OldFolderName = "data-protection-keys";

    /// <summary>The suffix of a key file while it is copied (left out of backups like every <c>.tmp</c> file).</summary>
    internal const string CopySuffix = ".copying.tmp";

    /// <summary>Gets the key ring's folder in a save folder.</summary>
    /// <param name="saveDirectory">The save folder.</param>
    /// <returns>The full path of <c>save/keys/data-protection</c>.</returns>
    public static string PathIn(string saveDirectory) =>
        Path.GetFullPath(Path.Combine(saveDirectory, "keys", "data-protection"));

    /// <summary>
    /// Copies the key files of the old folders into <paramref name="newDirectory"/>. Each file is copied beside its target
    /// under a temporary name, compared with the original byte for byte and only then renamed into place, so the target never
    /// holds half a key; a file already there with the same bytes is left as it is. The old folders are never changed: an
    /// older version (after a rollback) still finds its keys there, and a key such a version made there later is copied at
    /// the next start. It runs at every start (it only copies what is missing), under a lock, so the programs of a folder
    /// starting together don't copy one file twice. A key file in the new folder that is empty or not XML (cut short by a
    /// power loss) is replaced from the old folder. Each copy is flushed to the disk before it is renamed into place.
    /// When a file couldn't be copied, the run uses the old folder only if the new folder has no key at all; otherwise it
    /// uses the new folder and logs the keys still missing there (the next start tries again).
    /// </summary>
    /// <param name="oldDirectories">The old folders (missing ones are skipped).</param>
    /// <param name="newDirectory">The key ring's folder in the save folder.</param>
    /// <returns>What happened; <see cref="MigrationResult.Complete"/> is false when a key file couldn't be copied.</returns>
    public static MigrationResult Migrate(IEnumerable<string> oldDirectories, string newDirectory)
    {
        var log = new List<string>();
        var target = Path.GetFullPath(newDirectory);
        var comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var sources = oldDirectories
            .Select(d => Path.TrimEndingDirectorySeparator(Path.GetFullPath(d)))
            .Where(d => !comparer.Equals(d, Path.TrimEndingDirectorySeparator(target)))
            .Distinct(comparer)
            .Where(Directory.Exists)
            .ToList();
        if (sources.Count == 0)
        {
            return new MigrationResult(true, null, log);
        }

        var firstWithKeys = sources.FirstOrDefault(HasKeyFiles);
        var complete = true;
        var missing = new List<string>();
        try
        {
            Directory.CreateDirectory(target);
            using var guard = SharedStateFile.Lock(Path.Combine(target, "..", "data-protection-copy"), TimeSpan.FromSeconds(30));
            foreach (var stale in Directory.EnumerateFiles(target, "*" + CopySuffix))
            {
                // A copy an earlier start didn't finish; its original is still in the old folder.
                File.Delete(stale);
            }

            foreach (var source in sources)
            {
                var files = Directory.GetFiles(source, "*.xml", SearchOption.TopDirectoryOnly).Order(StringComparer.Ordinal).ToList();
                foreach (var file in files)
                {
                    try
                    {
                        CopyOne(file, Path.Combine(target, Path.GetFileName(file)), log);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        complete = false;
                        missing.Add(file);
                        log.Add($"Couldn't copy the key file {file} into {target} ({ex.Message}); the next start tries again.");
                    }
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            complete = false;
            log.Add($"Couldn't copy the key files into {target} ({ex.Message}); the old folder is used until the next start tries again.");
        }

        if (complete)
        {
            return new MigrationResult(true, null, log);
        }

        if (HasKeyFiles(target, unreadableMeansKeys: false))
        {
            // The new folder has keys: it stays the key ring; only the keys named here are missing from it until a later start.
            foreach (var file in missing)
            {
                log.Add($"The key ring stays in {target}; the old key {file} is missing there.");
            }

            return new MigrationResult(false, null, log)
            {
                MissingLegacyKeys = missing.Select(Path.GetFileName).Where(static n => !string.IsNullOrEmpty(n)).Cast<string>().ToList(),
            };
        }

        if (firstWithKeys is not null)
        {
            log.Add($"{target} has no key yet; this run uses the old folder {firstWithKeys}.");
        }

        return new MigrationResult(false, firstWithKeys, log)
        {
            MissingLegacyKeys = missing.Select(Path.GetFileName).Where(static n => !string.IsNullOrEmpty(n)).Cast<string>().ToList(),
        };
    }

    private static bool HasKeyFiles(string directory) => HasKeyFiles(directory, unreadableMeansKeys: true);

    private static bool HasKeyFiles(string directory, bool unreadableMeansKeys)
    {
        try
        {
            return Directory.Exists(directory) && Directory.EnumerateFiles(directory, "*.xml", SearchOption.TopDirectoryOnly).Any();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return unreadableMeansKeys;
        }
    }

    /// <summary>Whether bytes are a whole XML document (a key file cut short or emptied is not).</summary>
    private static bool IsWholeXml(byte[] bytes)
    {
        if (bytes.Length == 0)
        {
            return false;
        }

        try
        {
            using var stream = new MemoryStream(bytes, writable: false);
            using var reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
            while (reader.Read())
            {
            }

            return true;
        }
        catch (XmlException)
        {
            return false;
        }
    }

    private static void CopyOne(string source, string destination, List<string> log)
    {
        var sourceBytes = File.ReadAllBytes(source);
        var repair = false;
        if (File.Exists(destination))
        {
            var destinationBytes = File.ReadAllBytes(destination);
            if (destinationBytes.AsSpan().SequenceEqual(sourceBytes))
            {
                return;
            }

            if (IsWholeXml(destinationBytes) || !IsWholeXml(sourceBytes))
            {
                // A key file's name holds the key's id: two different files of one name should never happen. The save
                // folder's one is in use, so it stays; the old one is still in the old folder.
                log.Add($"Kept {destination}; {source} has the same name but other bytes (it stays where it is).");
                return;
            }

            // Empty or cut short (a power loss during an earlier copy or write): the old folder's whole copy replaces it.
            repair = true;
        }

        var temporary = destination + CopySuffix;
        try
        {
            using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                stream.Write(sourceBytes);
                stream.Flush(flushToDisk: true);
            }

            if (!SHA256.HashData(File.ReadAllBytes(temporary)).AsSpan().SequenceEqual(SHA256.HashData(sourceBytes)))
            {
                throw new IOException($"The copy of {source} doesn't match the original.");
            }

            File.Move(temporary, destination, overwrite: repair);
            log.Add(repair
                ? $"Replaced the damaged key file {destination} (empty or not whole XML) with {source} (checked; the original stays)."
                : $"Copied the key file {source} to {destination} (checked; the original stays).");
        }
        finally
        {
            if (File.Exists(temporary))
            {
                File.Delete(temporary);
            }
        }
    }

    /// <summary>The result of <see cref="Migrate"/>.</summary>
    /// <param name="Complete">Whether every key file of the old folders is in the new folder now.</param>
    /// <param name="FallbackDirectory">When not complete: the old folder to use for this run, so no key is missing.</param>
    /// <param name="Log">What was done, one line per step, for the log.</param>
    public sealed record MigrationResult(bool Complete, string? FallbackDirectory, IReadOnlyList<string> Log)
    {
        /// <summary>Gets the file names of legacy keys that could not be copied yet.</summary>
        public IReadOnlyList<string> MissingLegacyKeys { get; init; } = [];
    }
}
