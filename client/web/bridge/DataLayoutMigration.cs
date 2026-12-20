using System.Security.Cryptography;

internal enum DataLayoutMigrationStatus
{
    NotNeeded,
    SkippedLink,
    SkippedPendingUpdate,
    SkippedRepoCheckout,
    Migrated,
    AlreadyMigrated,
    PartialConflict,
    Failed,
}

internal sealed record DataLayoutMigrationResult(
    DataLayoutMigrationStatus Status,
    int SourceCount,
    long SourceBytes,
    int VerifiedCount,
    long VerifiedBytes,
    int ConflictCount,
    int ErrorCount,
    int CleanedTempFiles,
    string? Message);

/// <summary>
/// Idempotent, verified migration from legacy 1.0.7 <c>Data_S9/</c> into the single 1.0.8 host
/// data folder (<c>Data/packs/s9/</c> for packs and <c>Data/s9/</c> for custom loose files).
/// </summary>
internal static class DataLayoutMigration
{
    private const string LegacyS9FolderName = "Data_S9";
    private const string DataFolderName = "Data";
    private const string PacksFolderName = "packs";
    private const string S9FolderName = "s9";
    private const string LegacySameAsDataFileName = "Data_S9.same-as-Data.txt";
    private const string JournalFileName = "journal.jsonl";
    private const string TempMarker = ".tmp-";
    private const int TempGuidHexLength = 32;
    private static readonly TimeSpan StaleTempMinAge = TimeSpan.FromMinutes(10);

    /// <summary>Returns true when <paramref name="packsDirectory"/> exists and contains at least one top-level <c>.hpk</c> file.</summary>
    internal static bool HasPackFiles(string packsDirectory) =>
        Directory.Exists(packsDirectory)
        && Directory.EnumerateFiles(packsDirectory, "*.hpk", SearchOption.TopDirectoryOnly).Any();

    /// <summary>Returns true when <paramref name="directory"/> exists and contains at least one file recursively.</summary>
    internal static bool HasAnyFiles(string directory) =>
        Directory.Exists(directory)
        && Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories).Any();

    /// <summary>Opens the Season 9 overlay <see cref="GameFiles"/> for <c>HNMO:S9DataPath</c> or the default <c>Data/packs/s9</c> (+ optional <c>Data/s9</c>) layout.</summary>
    internal static GameFiles? OpenSeasonNineFiles(
        string dataPath,
        string? configuredS9Data,
        string contentRoot,
        GameFiles gameFiles,
        ILogger? logger)
    {
        if (!string.IsNullOrWhiteSpace(configuredS9Data))
        {
            var configuredRoot = Path.GetFullPath(Path.Combine(contentRoot, configuredS9Data));
            if (string.Equals(configuredRoot, gameFiles.Root, StringComparison.OrdinalIgnoreCase) || !Directory.Exists(configuredRoot))
            {
                return null;
            }

            if (HasPackFiles(configuredRoot))
            {
                return GameFiles.FromPacksDirectory(configuredRoot, logger, gameFiles);
            }

            return HasAnyFiles(configuredRoot)
                ? new GameFiles(configuredRoot, logger, gameFiles)
                : null;
        }

        var fullDataPath = Path.GetFullPath(dataPath);
        var s9PacksPath = Path.Combine(fullDataPath, PacksFolderName, S9FolderName);
        var s9LoosePath = Path.Combine(fullDataPath, S9FolderName);
        if (!HasPackFiles(s9PacksPath) && !HasAnyFiles(s9LoosePath))
        {
            return null;
        }

        return GameFiles.FromPacksDirectory(s9PacksPath, logger, gameFiles, looseRoot: s9LoosePath);
    }

    /// <summary>Migrates <c>&lt;root&gt;/Data_S9</c> into <c>&lt;root&gt;/Data/packs/s9</c> and <c>&lt;root&gt;/Data/s9</c> with SHA-256 verification before any source deletion.</summary>
    internal static DataLayoutMigrationResult TryMigrate(string root, ILogger? logger = null)
    {
        var fullRoot = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var legacyDir = Path.Combine(fullRoot, LegacyS9FolderName);
        if (!Directory.Exists(legacyDir))
        {
            return new DataLayoutMigrationResult(DataLayoutMigrationStatus.NotNeeded, 0, 0, 0, 0, 0, 0, 0, null);
        }

        if (File.Exists(Path.Combine(fullRoot, LegacySameAsDataFileName)))
        {
            var msg = $"Skipping Data_S9 migration in '{fullRoot}': repository checkout marker '{LegacySameAsDataFileName}' is present.";
            logger?.LogInformation("{Message}", msg);
            return new DataLayoutMigrationResult(DataLayoutMigrationStatus.SkippedRepoCheckout, 0, 0, 0, 0, 0, 0, 0, msg);
        }

        var dataDir = Path.Combine(fullRoot, DataFolderName);
        var s9PacksDir = Path.Combine(dataDir, PacksFolderName, S9FolderName);
        var s9LooseDir = Path.Combine(dataDir, S9FolderName);

        if (UpdatePaths.GoesThroughLink(fullRoot, legacyDir)
            || UpdatePaths.GoesThroughLink(fullRoot, dataDir)
            || UpdatePaths.GoesThroughLink(fullRoot, Path.Combine(dataDir, PacksFolderName))
            || UpdatePaths.GoesThroughLink(fullRoot, s9PacksDir)
            || UpdatePaths.GoesThroughLink(fullRoot, s9LooseDir))
        {
            var msg = $"Skipping Data_S9 migration in '{fullRoot}': source or destination crosses a symbolic link or reparse point.";
            logger?.LogWarning("{Message}", msg);
            return new DataLayoutMigrationResult(DataLayoutMigrationStatus.SkippedLink, 0, 0, 0, 0, 0, 0, 0, msg);
        }

        if (HasPendingUpdateOrRollback(fullRoot, out var pendingReason))
        {
            var msg = $"Skipping Data_S9 migration in '{fullRoot}': {pendingReason}";
            logger?.LogInformation("{Message}", msg);
            return new DataLayoutMigrationResult(DataLayoutMigrationStatus.SkippedPendingUpdate, 0, 0, 0, 0, 0, 0, 0, msg);
        }

        var cleanedTemps = CleanStaleTempFiles(fullRoot, s9PacksDir) + CleanStaleTempFiles(fullRoot, s9LooseDir);

        List<string> sourceFiles;
        List<string> sourceDirs;
        try
        {
            if (ContainsLinkInside(fullRoot, legacyDir, out var linkedEntry))
            {
                var msg = $"Skipping Data_S9 migration in '{fullRoot}': entry '{linkedEntry}' is a symbolic link or reparse point.";
                logger?.LogWarning("{Message}", msg);
                return new DataLayoutMigrationResult(DataLayoutMigrationStatus.SkippedLink, 0, 0, 0, 0, 0, 0, cleanedTemps, msg);
            }

            sourceFiles = Directory.EnumerateFiles(legacyDir, "*", SearchOption.AllDirectories)
                .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
                .ToList();
            sourceDirs = Directory.EnumerateDirectories(legacyDir, "*", SearchOption.AllDirectories)
                .OrderByDescending(p => p.Length)
                .ThenBy(p => p, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            var msg = $"Data_S9 migration failed while scanning '{legacyDir}': {ex.Message}";
            logger?.LogWarning(ex, "{Message}", msg);
            return new DataLayoutMigrationResult(DataLayoutMigrationStatus.Failed, 0, 0, 0, 0, 0, 1, cleanedTemps, msg);
        }

        if (sourceFiles.Count == 0)
        {
            var remaining = RemoveEmptyDirectoriesBottomUp(fullRoot, legacyDir, sourceDirs, logger);
            if (remaining)
            {
                return new DataLayoutMigrationResult(
                    DataLayoutMigrationStatus.Failed,
                    0,
                    0,
                    0,
                    0,
                    0,
                    1,
                    cleanedTemps,
                    "Data_S9 contained no files, but one or more directories could not be removed.");
            }

            return new DataLayoutMigrationResult(
                DataLayoutMigrationStatus.AlreadyMigrated,
                0,
                0,
                0,
                0,
                0,
                0,
                cleanedTemps,
                "Removed empty legacy Data_S9 directory.");
        }

        var sourceCount = sourceFiles.Count;
        long sourceTotalBytes = 0;
        var verifiedCount = 0;
        long verifiedTotalBytes = 0;
        var conflictCount = 0;
        var errorCount = 0;
        var migratedAny = false;
        var verifiedSources = new List<string>(sourceCount);

        foreach (var sourcePath in sourceFiles)
        {
            try
            {
                var relPath = Path.GetRelativePath(legacyDir, sourcePath).Replace('\\', '/');
                if (string.IsNullOrWhiteSpace(relPath) || relPath.Split('/').Any(p => p is "." or ".."))
                {
                    errorCount++;
                    logger?.LogWarning("Data_S9 migration refused unexpected relative path '{RelPath}'.", relPath);
                    continue;
                }

                var isPack = relPath.StartsWith("packs/", StringComparison.OrdinalIgnoreCase);
                var targetBase = isPack ? s9PacksDir : s9LooseDir;
                var targetRel = isPack ? relPath["packs/".Length..] : relPath;
                var destPath = Path.GetFullPath(Path.Combine(targetBase, targetRel.Replace('/', Path.DirectorySeparatorChar)));
                var targetBasePrefix = Path.GetFullPath(targetBase).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
                if (!destPath.StartsWith(targetBasePrefix, StringComparison.OrdinalIgnoreCase)
                    || UpdatePaths.GoesThroughLink(fullRoot, sourcePath)
                    || UpdatePaths.GoesThroughLink(fullRoot, destPath))
                {
                    errorCount++;
                    logger?.LogWarning("Data_S9 migration refused path outside target or through a link: '{RelPath}'.", relPath);
                    continue;
                }

                var sourceInfo = new FileInfo(sourcePath);
                var sourceLength = sourceInfo.Length;
                sourceTotalBytes += sourceLength;

                var destParent = Path.GetDirectoryName(destPath)!;
                if (File.Exists(destPath))
                {
                    var (srcLen, srcHash) = HashFile(sourcePath);
                    var (dstLen, dstHash) = HashFile(destPath);
                    if (srcLen == sourceLength && dstLen == srcLen && CryptographicOperations.FixedTimeEquals(srcHash, dstHash))
                    {
                        verifiedCount++;
                        verifiedTotalBytes += sourceLength;
                        verifiedSources.Add(sourcePath);
                    }
                    else
                    {
                        conflictCount++;
                        logger?.LogWarning(
                            "Data_S9 migration conflict for '{RelPath}': destination already exists with different content (source {SrcLen} bytes, dest {DstLen} bytes). Preserving both files and leaving Data_S9 intact.",
                            relPath,
                            srcLen,
                            dstLen);
                    }

                    continue;
                }

                Directory.CreateDirectory(destParent);
                if (UpdatePaths.GoesThroughLink(fullRoot, destParent))
                {
                    errorCount++;
                    logger?.LogWarning("Data_S9 migration refused destination directory through a link: '{DestParent}'.", destParent);
                    continue;
                }

                var tempPath = $"{destPath}{TempMarker}{Guid.NewGuid():N}";
                try
                {
                    var (copiedLength, sourceHash) = CopyAndFlushWithHash(sourcePath, tempPath);
                    var (tempLength, tempHash) = HashFile(tempPath);
                    if (copiedLength != sourceLength
                        || tempLength != sourceLength
                        || !CryptographicOperations.FixedTimeEquals(sourceHash, tempHash))
                    {
                        errorCount++;
                        logger?.LogWarning(
                            "Data_S9 migration verification failed for '{RelPath}': expected {Expected} bytes, copied {Copied} bytes, temp {Temp} bytes.",
                            relPath,
                            sourceLength,
                            copiedLength,
                            tempLength);
                        continue;
                    }

                    try
                    {
                        File.Move(tempPath, destPath, overwrite: false);
                        migratedAny = true;
                        verifiedCount++;
                        verifiedTotalBytes += sourceLength;
                        verifiedSources.Add(sourcePath);
                    }
                    catch (IOException) when (File.Exists(destPath))
                    {
                        var (dstLen, dstHash) = HashFile(destPath);
                        if (dstLen == sourceLength && CryptographicOperations.FixedTimeEquals(sourceHash, dstHash))
                        {
                            verifiedCount++;
                            verifiedTotalBytes += sourceLength;
                            verifiedSources.Add(sourcePath);
                        }
                        else
                        {
                            conflictCount++;
                            logger?.LogWarning(
                                "Data_S9 migration conflict for '{RelPath}': destination appeared concurrently with different content. Preserving both files and leaving Data_S9 intact.",
                                relPath);
                        }
                    }
                }
                finally
                {
                    TryDeleteFile(tempPath);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                errorCount++;
                logger?.LogWarning(ex, "Data_S9 migration failed for '{SourcePath}': {Message}", sourcePath, ex.Message);
            }
        }

        if (conflictCount > 0 || errorCount > 0 || verifiedCount != sourceCount || verifiedTotalBytes != sourceTotalBytes)
        {
            var status = conflictCount > 0 ? DataLayoutMigrationStatus.PartialConflict : DataLayoutMigrationStatus.Failed;
            var msg = $"Data_S9 migration did not remove legacy folder (verified {verifiedCount}/{sourceCount} files, {verifiedTotalBytes}/{sourceTotalBytes} bytes, {conflictCount} conflict(s), {errorCount} error(s)).";
            logger?.LogWarning("{Message}", msg);
            return new DataLayoutMigrationResult(
                status,
                sourceCount,
                sourceTotalBytes,
                verifiedCount,
                verifiedTotalBytes,
                conflictCount,
                errorCount,
                cleanedTemps,
                msg);
        }

        foreach (var sourcePath in verifiedSources)
        {
            try
            {
                if (!UpdatePaths.GoesThroughLink(fullRoot, sourcePath))
                {
                    File.Delete(sourcePath);
                }
                else
                {
                    errorCount++;
                    logger?.LogWarning("Refused to delete legacy file '{SourcePath}' because it now crosses a link.", sourcePath);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                errorCount++;
                logger?.LogWarning(ex, "Failed to delete verified legacy file '{SourcePath}': {Message}", sourcePath, ex.Message);
            }
        }

        if (errorCount > 0)
        {
            var msg = $"All {verifiedCount} Data_S9 files were copied and verified, but {errorCount} legacy source deletion(s) failed; leaving Data_S9 intact.";
            logger?.LogWarning("{Message}", msg);
            return new DataLayoutMigrationResult(
                DataLayoutMigrationStatus.Failed,
                sourceCount,
                sourceTotalBytes,
                verifiedCount,
                verifiedTotalBytes,
                conflictCount,
                errorCount,
                cleanedTemps,
                msg);
        }

        RemoveEmptyDirectoriesBottomUp(fullRoot, legacyDir, sourceDirs, logger);
        var finalStatus = migratedAny ? DataLayoutMigrationStatus.Migrated : DataLayoutMigrationStatus.AlreadyMigrated;
        var summary = $"Migrated {verifiedCount} file(s) ({verifiedTotalBytes} bytes) from Data_S9 to Data/packs/s9 and Data/s9.";
        logger?.LogInformation("{Message}", summary);
        return new DataLayoutMigrationResult(
            finalStatus,
            sourceCount,
            sourceTotalBytes,
            verifiedCount,
            verifiedTotalBytes,
            0,
            0,
            cleanedTemps,
            summary);
    }

    private static bool HasPendingUpdateOrRollback(string fullRoot, out string reason)
    {
        if (UpdateApplier.IsRunnerInUse(fullRoot))
        {
            reason = "an update installer is currently running.";
            return true;
        }

        var updatesDir = Path.Combine(fullRoot, "save", "updates");
        if (!Directory.Exists(updatesDir))
        {
            reason = string.Empty;
            return false;
        }

        if (UpdatePaths.GoesThroughLink(fullRoot, updatesDir))
        {
            reason = "save/updates crosses a symbolic link or reparse point.";
            return true;
        }

        try
        {
            foreach (var dir in Directory.EnumerateDirectories(updatesDir))
            {
                if (File.Exists(Path.Combine(dir, JournalFileName))
                    || File.Exists(Path.Combine(dir, UpdateApplier.VerifyFileName)))
                {
                    reason = $"an update journal or rollback verification marker is pending in '{Path.GetFileName(dir)}'.";
                    return true;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            reason = $"unable to inspect save/updates ({ex.Message}).";
            return true;
        }

        reason = string.Empty;
        return false;
    }

    private static bool ContainsLinkInside(string fullRoot, string directory, out string? linkedEntry)
    {
        foreach (var entry in Directory.EnumerateFileSystemEntries(directory, "*", SearchOption.AllDirectories))
        {
            var info = Directory.Exists(entry) ? (FileSystemInfo)new DirectoryInfo(entry) : new FileInfo(entry);
            if (info.LinkTarget is not null || info.Attributes.HasFlag(FileAttributes.ReparsePoint) || UpdatePaths.GoesThroughLink(fullRoot, entry))
            {
                linkedEntry = Path.GetRelativePath(fullRoot, entry);
                return true;
            }
        }

        linkedEntry = null;
        return false;
    }

    private static int CleanStaleTempFiles(string fullRoot, string targetDir)
    {
        if (!Directory.Exists(targetDir) || UpdatePaths.GoesThroughLink(fullRoot, targetDir))
        {
            return 0;
        }

        var staleCutoffUtc = DateTime.UtcNow - StaleTempMinAge;
        var removed = 0;
        try
        {
            foreach (var file in Directory.EnumerateFiles(targetDir, "*.tmp-*", SearchOption.AllDirectories))
            {
                var fileName = Path.GetFileName(file);
                var markerIndex = fileName.LastIndexOf(TempMarker, StringComparison.OrdinalIgnoreCase);
                if (markerIndex < 0)
                {
                    continue;
                }

                var suffix = fileName.AsSpan(markerIndex + TempMarker.Length);
                if (!IsGuidHexSuffix(suffix))
                {
                    continue;
                }

                if (UpdatePaths.GoesThroughLink(fullRoot, file))
                {
                    continue;
                }

                if (File.GetLastWriteTimeUtc(file) >= staleCutoffUtc)
                {
                    continue;
                }

                if (!CanOpenExclusively(file))
                {
                    continue;
                }

                if (TryDeleteFile(file))
                {
                    removed++;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Non-fatal: stale temp cleanup must not abort safe migration attempts.
        }

        return removed;
    }

    private static bool IsGuidHexSuffix(ReadOnlySpan<char> suffix)
    {
        if (suffix.Length != TempGuidHexLength)
        {
            return false;
        }

        foreach (var ch in suffix)
        {
            if (!char.IsAsciiHexDigit(ch))
            {
                return false;
            }
        }

        return true;
    }

    private static bool CanOpenExclusively(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static (long Length, byte[] Sha256) CopyAndFlushWithHash(string sourcePath, string tempPath)
    {
        var buffer = new byte[81920];
        long total = 0;
        using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        using (var src = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.Read, buffer.Length, FileOptions.SequentialScan))
        using (var dst = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, buffer.Length, FileOptions.SequentialScan))
        {
            int read;
            while ((read = src.Read(buffer, 0, buffer.Length)) > 0)
            {
                hasher.AppendData(buffer, 0, read);
                dst.Write(buffer, 0, read);
                total += read;
            }

            dst.Flush(flushToDisk: true);
        }

        return (total, hasher.GetHashAndReset());
    }

    private static (long Length, byte[] Sha256) HashFile(string path)
    {
        var buffer = new byte[81920];
        long total = 0;
        using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, buffer.Length, FileOptions.SequentialScan);
        int read;
        while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
        {
            hasher.AppendData(buffer, 0, read);
            total += read;
        }

        return (total, hasher.GetHashAndReset());
    }

    private static bool RemoveEmptyDirectoriesBottomUp(string fullRoot, string legacyDir, List<string> subDirs, ILogger? logger)
    {
        var anyRemaining = false;
        foreach (var dir in subDirs)
        {
            try
            {
                if (!Directory.Exists(dir) || UpdatePaths.GoesThroughLink(fullRoot, dir))
                {
                    continue;
                }

                if (!Directory.EnumerateFileSystemEntries(dir).Any())
                {
                    Directory.Delete(dir, recursive: false);
                }
                else
                {
                    anyRemaining = true;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                anyRemaining = true;
                logger?.LogWarning(ex, "Could not remove empty legacy directory '{Dir}': {Message}", dir, ex.Message);
            }
        }

        try
        {
            if (Directory.Exists(legacyDir) && !UpdatePaths.GoesThroughLink(fullRoot, legacyDir))
            {
                if (!Directory.EnumerateFileSystemEntries(legacyDir).Any())
                {
                    Directory.Delete(legacyDir, recursive: false);
                }
                else
                {
                    anyRemaining = true;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            anyRemaining = true;
            logger?.LogWarning(ex, "Could not remove legacy directory '{Dir}': {Message}", legacyDir, ex.Message);
        }

        return anyRemaining;
    }

    private static bool TryDeleteFile(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                return false;
            }

            File.Delete(path);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
