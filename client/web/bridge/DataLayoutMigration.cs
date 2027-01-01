using System.Security.Cryptography;
using System.Text.Json;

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
    private const string ConflictCacheFileName = "data-layout-conflicts.json";
    private const int ConflictCacheVersion = 1;
    private const long MaxConflictCacheBytes = 4 * 1024 * 1024;
    private const string TempMarker = ".tmp-";
    private const int TempGuidHexLength = 32;
    private const long CrossVolumeFreeSpaceMarginBytes = 64L * 1024 * 1024;
    private static readonly TimeSpan StaleTempMinAge = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan DefaultMigrationLockWait = TimeSpan.FromSeconds(30);

    /// <summary>Returns true when <paramref name="packsDirectory"/> exists and contains at least one top-level <c>.hpk</c> file.</summary>
    internal static bool HasPackFiles(string packsDirectory) =>
        Directory.Exists(packsDirectory)
        && Directory.EnumerateFiles(packsDirectory, "*.hpk", SearchOption.TopDirectoryOnly).Any();

    /// <summary>Returns true when <paramref name="directory"/> exists and contains at least one non-link file recursively (without following links).</summary>
    internal static bool HasAnyFiles(string directory)
    {
        if (!Directory.Exists(directory) || IsLinkOrReparsePoint(new DirectoryInfo(directory)))
        {
            return false;
        }

        var stack = new Stack<string>();
        stack.Push(directory);
        while (stack.Count > 0)
        {
            var current = stack.Pop();
            foreach (var entry in new DirectoryInfo(current).EnumerateFileSystemInfos())
            {
                if (IsLinkOrReparsePoint(entry))
                {
                    continue;
                }

                if (entry is DirectoryInfo)
                {
                    stack.Push(entry.FullName);
                }
                else
                {
                    return true;
                }
            }
        }

        return false;
    }

    internal sealed record CachedFilePair(
        string RelPath,
        long SourceLength,
        long SourceLastWriteUtcTicks,
        long DestLength,
        long DestLastWriteUtcTicks);

    internal sealed record ConflictCacheFile(
        int Version,
        List<CachedFilePair>? Conflicts,
        List<CachedFilePair>? Verified);

    /// <summary>Opens the Season 9 overlay <see cref="GameFiles"/> for <c>HNMO:S9DataPath</c>, the default <c>Data/packs/s9</c> (+ optional <c>Data/s9</c>) layout, or legacy sibling <c>Data_S9</c> as a last resort (such as a source checkout).</summary>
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
                var configuredFiles = GameFiles.FromPacksDirectory(configuredRoot, logger, gameFiles, skipUnreadablePacks: true);
                if (!configuredFiles.UsingPacks)
                {
                    configuredFiles.Dispose();
                    return null;
                }

                return configuredFiles;
            }

            return HasAnyFiles(configuredRoot)
                ? new GameFiles(configuredRoot, logger, gameFiles)
                : null;
        }

        var fullDataPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(dataPath));
        var s9PacksPath = Path.Combine(fullDataPath, PacksFolderName, S9FolderName);
        var s9LoosePath = Path.Combine(fullDataPath, S9FolderName);
        var dataParent = Path.GetDirectoryName(fullDataPath) ?? contentRoot;
        if (!HasPackFiles(s9PacksPath)
            && string.Equals(Path.GetFileName(dataParent), "app", StringComparison.OrdinalIgnoreCase)
            && Path.GetDirectoryName(dataParent) is { } tidyRoot)
        {
            var tidyS9Packs = Path.Combine(tidyRoot, "data", PacksFolderName, S9FolderName);
            if (HasPackFiles(tidyS9Packs))
            {
                s9PacksPath = tidyS9Packs;
            }
        }

        var legacyS9Path = Path.GetFullPath(Path.Combine(dataParent, LegacyS9FolderName));
        var hasLegacyS9 = !string.Equals(legacyS9Path, gameFiles.Root, StringComparison.OrdinalIgnoreCase)
            && HasAnyFiles(legacyS9Path);

        if (HasPackFiles(s9PacksPath) || HasAnyFiles(s9LoosePath))
        {
            GameFiles? legacyFallback = null;
            if (hasLegacyS9)
            {
                logger?.LogWarning(
                    "Legacy {LegacyFolder} directory '{LegacyPath}' still contains files alongside Data/packs/s9 or Data/s9; layering it underneath the new layout until migration completes.",
                    LegacyS9FolderName,
                    legacyS9Path);
                legacyFallback = GameFiles.FromPacksDirectory(
                    Path.Combine(legacyS9Path, PacksFolderName),
                    logger,
                    gameFiles,
                    looseRoot: legacyS9Path,
                    skipUnreadablePacks: true);
            }

            var s9Files = GameFiles.FromPacksDirectory(
                s9PacksPath,
                logger,
                gameFiles,
                looseRoot: s9LoosePath,
                fallback: legacyFallback,
                skipUnreadablePacks: true);
            if (!s9Files.UsingPacks && !HasAnyFiles(s9LoosePath) && !hasLegacyS9)
            {
                s9Files.Dispose();
                return null;
            }

            return s9Files;
        }

        if (hasLegacyS9)
        {
            logger?.LogInformation(
                "Using legacy {LegacyFolder} directory '{LegacyPath}' because no Data/packs/s9 or Data/s9 overlay was found.",
                LegacyS9FolderName,
                legacyS9Path);
            return GameFiles.FromPacksDirectory(
                Path.Combine(legacyS9Path, PacksFolderName),
                logger,
                gameFiles,
                looseRoot: legacyS9Path,
                skipUnreadablePacks: true);
        }

        return null;
    }

    /// <summary>
    /// Migrates <c>&lt;root&gt;/Data_S9</c> into <c>&lt;root&gt;/Data/packs/s9</c> and <c>&lt;root&gt;/Data/s9</c> with SHA-256 verification before any source deletion.
    /// Holds <see cref="UpdateApplier.HoldStartLock"/> for the duration so concurrent starts and update confirmations cannot race migration.
    /// After a 1.0.7 -&gt; 1.0.8 self-update, the first unconfirmed boot skips migration while <c>journal.jsonl</c> or <c>verify.json</c> remain;
    /// on the next start after confirmation, packs move to <c>Data/packs/s9</c> and custom loose files move to <c>Data/s9</c>. If a legacy pack differs
    /// from a newer shipped pack in <c>Data/packs/s9</c>, <c>PartialConflict</c> leaves <c>Data_S9</c> intact while still copying non-conflicting custom loose files to <c>Data/s9</c>.
    /// </summary>
    internal static DataLayoutMigrationResult TryMigrate(string root, ILogger? logger = null, TimeSpan? lockWait = null) =>
        TryMigrateCore(root, logger, lockWait, HashFile);

    internal static DataLayoutMigrationResult TryMigrateCore(
        string root,
        ILogger? logger,
        TimeSpan? lockWait,
        Func<string, (long Length, byte[] Sha256)> hashFile)
    {
        var fullRoot = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var legacyDir = Path.Combine(fullRoot, LegacyS9FolderName);
        var dataDir = Path.Combine(fullRoot, DataFolderName);
        var s9PacksDir = Path.Combine(dataDir, PacksFolderName, S9FolderName);
        var s9LooseDir = Path.Combine(dataDir, S9FolderName);
        if (!Directory.Exists(legacyDir))
        {
            var cleanedOrphanTemps = CleanStaleTempFiles(fullRoot, s9PacksDir) + CleanStaleTempFiles(fullRoot, s9LooseDir);
            return new DataLayoutMigrationResult(DataLayoutMigrationStatus.NotNeeded, 0, 0, 0, 0, 0, 0, cleanedOrphanTemps, null);
        }

        if (File.Exists(Path.Combine(fullRoot, LegacySameAsDataFileName)))
        {
            var msg = $"Skipping Data_S9 migration in '{fullRoot}': repository checkout marker '{LegacySameAsDataFileName}' is present.";
            logger?.LogInformation("{Message}", msg);
            return new DataLayoutMigrationResult(DataLayoutMigrationStatus.SkippedRepoCheckout, 0, 0, 0, 0, 0, 0, 0, msg);
        }

        var updatesDir = Path.Combine(fullRoot, "save", "updates");
        var startLockPath = Path.Combine(updatesDir, UpdateApplier.StartLockFileName);

        if (UpdatePaths.GoesThroughLink(fullRoot, legacyDir)
            || UpdatePaths.GoesThroughLink(fullRoot, dataDir)
            || UpdatePaths.GoesThroughLink(fullRoot, Path.Combine(dataDir, PacksFolderName))
            || UpdatePaths.GoesThroughLink(fullRoot, s9PacksDir)
            || UpdatePaths.GoesThroughLink(fullRoot, s9LooseDir)
            || UpdatePaths.GoesThroughLink(fullRoot, updatesDir)
            || UpdatePaths.GoesThroughLink(fullRoot, startLockPath))
        {
            var msg = $"Skipping Data_S9 migration in '{fullRoot}': source or destination crosses a symbolic link or reparse point.";
            logger?.LogWarning("{Message}", msg);
            return new DataLayoutMigrationResult(DataLayoutMigrationStatus.SkippedLink, 0, 0, 0, 0, 0, 0, 0, msg);
        }

        using var startLock = UpdateApplier.HoldStartLock(fullRoot, lockWait ?? DefaultMigrationLockWait);
        if (startLock is null)
        {
            var msg = $"Skipping Data_S9 migration in '{fullRoot}': another start, migration, or update check holds the start lock.";
            logger?.LogInformation("{Message}", msg);
            return new DataLayoutMigrationResult(DataLayoutMigrationStatus.SkippedPendingUpdate, 0, 0, 0, 0, 0, 0, 0, msg);
        }

        if (!Directory.Exists(legacyDir))
        {
            return new DataLayoutMigrationResult(DataLayoutMigrationStatus.NotNeeded, 0, 0, 0, 0, 0, 0, 0, null);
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
            if (!TryScanLegacyTree(fullRoot, legacyDir, out sourceFiles, out sourceDirs, out var linkedEntry))
            {
                var msg = $"Skipping Data_S9 migration in '{fullRoot}': entry '{linkedEntry}' is a symbolic link or reparse point.";
                logger?.LogWarning("{Message}", msg);
                return new DataLayoutMigrationResult(DataLayoutMigrationStatus.SkippedLink, 0, 0, 0, 0, 0, 0, cleanedTemps, msg);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            var msg = $"Data_S9 migration failed while scanning '{legacyDir}': {ex.Message}";
            logger?.LogWarning(ex, "{Message}", msg);
            return new DataLayoutMigrationResult(DataLayoutMigrationStatus.Failed, 0, 0, 0, 0, 0, 1, cleanedTemps, msg);
        }

        var conflictCachePath = Path.Combine(updatesDir, ConflictCacheFileName);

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

            TryDeleteConflictCache(fullRoot, conflictCachePath, logger);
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

        var (cachedConflicts, cachedVerified, cacheExisted) = LoadConflictCache(fullRoot, conflictCachePath, logger);
        var nextConflicts = new Dictionary<string, CachedFilePair>(StringComparer.OrdinalIgnoreCase);
        var nextVerified = new Dictionary<string, CachedFilePair>(StringComparer.OrdinalIgnoreCase);
        var deferredVerifications = new List<(string RelPath, string SourcePath, string DestPath, long SourceLength)>();
        var cachedConflictCount = 0;
        var cachedVerifiedCount = 0;
        var cacheDirty = false;

        var sourceCount = sourceFiles.Count;
        long sourceTotalBytes = 0;
        var verifiedCount = 0;
        long verifiedTotalBytes = 0;
        var conflictCount = 0;
        var errorCount = 0;
        var migratedAny = false;
        var verifiedSources = new List<string>(sourceCount);
        bool? packsSameVolume = null;
        bool? looseSameVolume = null;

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
                var sourceMtimeTicks = sourceInfo.LastWriteTimeUtc.Ticks;
                sourceTotalBytes += sourceLength;

                var destParent = Path.GetDirectoryName(destPath)!;
                if (File.Exists(destPath))
                {
                    var destInfo = new FileInfo(destPath);
                    var destLength = destInfo.Length;
                    var destMtimeTicks = destInfo.LastWriteTimeUtc.Ticks;

                    if (MatchesFingerprint(cachedConflicts, relPath, sourceLength, sourceMtimeTicks, destLength, destMtimeTicks, out var cachedConflict))
                    {
                        conflictCount++;
                        cachedConflictCount++;
                        nextConflicts[relPath] = cachedConflict;
                        logger?.LogDebug(
                            "Data_S9 migration conflict unchanged for '{RelPath}' (source {SrcLen} bytes, dest {DstLen} bytes); skipping re-hash.",
                            relPath,
                            sourceLength,
                            destLength);
                        continue;
                    }

                    if (MatchesFingerprint(cachedVerified, relPath, sourceLength, sourceMtimeTicks, destLength, destMtimeTicks, out var cachedVerifiedEntry))
                    {
                        verifiedCount++;
                        cachedVerifiedCount++;
                        verifiedTotalBytes += sourceLength;
                        verifiedSources.Add(sourcePath);
                        nextVerified[relPath] = cachedVerifiedEntry;
                        deferredVerifications.Add((relPath, sourcePath, destPath, sourceLength));
                        continue;
                    }

                    var (srcLen, srcHash) = hashFile(sourcePath);
                    var (dstLen, dstHash) = hashFile(destPath);
                    if (srcLen == sourceLength && dstLen == srcLen && CryptographicOperations.FixedTimeEquals(srcHash, dstHash))
                    {
                        verifiedCount++;
                        verifiedTotalBytes += sourceLength;
                        verifiedSources.Add(sourcePath);
                        if (dstLen == destLength)
                        {
                            var entry = new CachedFilePair(relPath, srcLen, sourceMtimeTicks, dstLen, destMtimeTicks);
                            nextVerified[relPath] = entry;
                            if (!cachedVerified.TryGetValue(relPath, out var prevVerified) || prevVerified != entry)
                            {
                                cacheDirty = true;
                            }
                        }
                    }
                    else
                    {
                        conflictCount++;
                        if (srcLen == sourceLength && dstLen == destLength)
                        {
                            var entry = new CachedFilePair(relPath, srcLen, sourceMtimeTicks, dstLen, destMtimeTicks);
                            nextConflicts[relPath] = entry;
                            if (!cachedConflicts.TryGetValue(relPath, out var prevConflict) || prevConflict != entry)
                            {
                                cacheDirty = true;
                            }
                        }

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

                var isSameVolume = isPack
                    ? (packsSameVolume ??= ProbeSameVolume(fullRoot, legacyDir, s9PacksDir, logger))
                    : (looseSameVolume ??= ProbeSameVolume(fullRoot, legacyDir, s9LooseDir, logger));

                if (isSameVolume)
                {
                    try
                    {
                        ClearReadOnlyIfNonLink(sourcePath, isDirectory: false);
                        File.Move(sourcePath, destPath, overwrite: false);
                        migratedAny = true;
                        verifiedCount++;
                        verifiedTotalBytes += sourceLength;
                        continue;
                    }
                    catch (IOException) when (File.Exists(destPath))
                    {
                        var destInfo = new FileInfo(destPath);
                        var destLength = destInfo.Length;
                        var destMtimeTicks = destInfo.LastWriteTimeUtc.Ticks;
                        var (srcLen, srcHash) = hashFile(sourcePath);
                        var (dstLen, dstHash) = hashFile(destPath);
                        if (srcLen == sourceLength && dstLen == srcLen && CryptographicOperations.FixedTimeEquals(srcHash, dstHash))
                        {
                            verifiedCount++;
                            verifiedTotalBytes += sourceLength;
                            verifiedSources.Add(sourcePath);
                            if (dstLen == destLength)
                            {
                                var entry = new CachedFilePair(relPath, srcLen, sourceMtimeTicks, dstLen, destMtimeTicks);
                                nextVerified[relPath] = entry;
                                if (!cachedVerified.TryGetValue(relPath, out var prevVerified) || prevVerified != entry)
                                {
                                    cacheDirty = true;
                                }
                            }
                        }
                        else
                        {
                            conflictCount++;
                            if (srcLen == sourceLength && dstLen == destLength)
                            {
                                var entry = new CachedFilePair(relPath, srcLen, sourceMtimeTicks, dstLen, destMtimeTicks);
                                nextConflicts[relPath] = entry;
                                if (!cachedConflicts.TryGetValue(relPath, out var prevConflict) || prevConflict != entry)
                                {
                                    cacheDirty = true;
                                }
                            }

                            logger?.LogWarning(
                                "Data_S9 migration conflict for '{RelPath}': destination appeared concurrently with different content. Preserving both files and leaving Data_S9 intact.",
                                relPath);
                        }

                        continue;
                    }
                }

                if (!HasSufficientFreeSpace(destParent, sourceLength, CrossVolumeFreeSpaceMarginBytes, out var availableBytes))
                {
                    errorCount++;
                    logger?.LogWarning(
                        "Data_S9 migration skipped cross-volume copy for '{RelPath}': destination drive has {AvailableBytes} bytes free, need at least {RequiredBytes} bytes.",
                        relPath,
                        availableBytes,
                        sourceLength + CrossVolumeFreeSpaceMarginBytes);
                    continue;
                }

                var tempPath = $"{destPath}{TempMarker}{Guid.NewGuid():N}";
                try
                {
                    var (copiedLength, sourceHash) = CopyAndFlushWithHash(sourcePath, tempPath);
                    var (tempLength, tempHash) = hashFile(tempPath);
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
                        var movedInfo = new FileInfo(destPath);
                        if (movedInfo.Exists && movedInfo.Length == sourceLength)
                        {
                            nextVerified[relPath] = new CachedFilePair(relPath, sourceLength, sourceMtimeTicks, movedInfo.Length, movedInfo.LastWriteTimeUtc.Ticks);
                            cacheDirty = true;
                        }
                    }
                    catch (IOException) when (File.Exists(destPath))
                    {
                        var destInfo = new FileInfo(destPath);
                        var destLength = destInfo.Length;
                        var destMtimeTicks = destInfo.LastWriteTimeUtc.Ticks;
                        var (dstLen, dstHash) = hashFile(destPath);
                        if (dstLen == sourceLength && CryptographicOperations.FixedTimeEquals(sourceHash, dstHash))
                        {
                            verifiedCount++;
                            verifiedTotalBytes += sourceLength;
                            verifiedSources.Add(sourcePath);
                            if (dstLen == destLength)
                            {
                                var entry = new CachedFilePair(relPath, sourceLength, sourceMtimeTicks, dstLen, destMtimeTicks);
                                nextVerified[relPath] = entry;
                                if (!cachedVerified.TryGetValue(relPath, out var prevVerified) || prevVerified != entry)
                                {
                                    cacheDirty = true;
                                }
                            }
                        }
                        else
                        {
                            conflictCount++;
                            if (dstLen == destLength)
                            {
                                var entry = new CachedFilePair(relPath, sourceLength, sourceMtimeTicks, dstLen, destMtimeTicks);
                                nextConflicts[relPath] = entry;
                                if (!cachedConflicts.TryGetValue(relPath, out var prevConflict) || prevConflict != entry)
                                {
                                    cacheDirty = true;
                                }
                            }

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

        if (conflictCount == 0
            && errorCount == 0
            && verifiedCount == sourceCount
            && verifiedTotalBytes == sourceTotalBytes
            && deferredVerifications.Count > 0)
        {
            foreach (var deferred in deferredVerifications)
            {
                try
                {
                    if (UpdatePaths.GoesThroughLink(fullRoot, deferred.SourcePath)
                        || UpdatePaths.GoesThroughLink(fullRoot, deferred.DestPath)
                        || !File.Exists(deferred.SourcePath)
                        || !File.Exists(deferred.DestPath))
                    {
                        errorCount++;
                        verifiedCount--;
                        verifiedTotalBytes -= deferred.SourceLength;
                        verifiedSources.Remove(deferred.SourcePath);
                        logger?.LogWarning("Data_S9 deferred verification failed for '{RelPath}': file disappeared or crossed a link.", deferred.RelPath);
                        continue;
                    }

                    var srcInfo = new FileInfo(deferred.SourcePath);
                    var dstInfo = new FileInfo(deferred.DestPath);
                    var srcExpectedLen = srcInfo.Length;
                    var srcMtimeTicks = srcInfo.LastWriteTimeUtc.Ticks;
                    var dstExpectedLen = dstInfo.Length;
                    var dstMtimeTicks = dstInfo.LastWriteTimeUtc.Ticks;

                    var (srcLen, srcHash) = hashFile(deferred.SourcePath);
                    var (dstLen, dstHash) = hashFile(deferred.DestPath);
                    if (srcLen == srcExpectedLen && dstLen == srcLen && CryptographicOperations.FixedTimeEquals(srcHash, dstHash))
                    {
                        if (srcLen == deferred.SourceLength)
                        {
                            continue;
                        }

                        verifiedCount--;
                        verifiedTotalBytes -= deferred.SourceLength;
                        verifiedSources.Remove(deferred.SourcePath);
                        errorCount++;
                        logger?.LogWarning("Data_S9 deferred verification saw '{RelPath}' change size during migration; retrying on next start.", deferred.RelPath);
                        continue;
                    }

                    verifiedCount--;
                    verifiedTotalBytes -= deferred.SourceLength;
                    verifiedSources.Remove(deferred.SourcePath);
                    nextVerified.Remove(deferred.RelPath);
                    conflictCount++;
                    if (srcLen == srcExpectedLen && dstLen == dstExpectedLen)
                    {
                        nextConflicts[deferred.RelPath] = new CachedFilePair(deferred.RelPath, srcLen, srcMtimeTicks, dstLen, dstMtimeTicks);
                    }

                    cacheDirty = true;
                    logger?.LogWarning(
                        "Data_S9 migration conflict detected during final verification for '{RelPath}' (source {SrcLen} bytes, dest {DstLen} bytes). Preserving both files and leaving Data_S9 intact.",
                        deferred.RelPath,
                        srcLen,
                        dstLen);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    verifiedCount--;
                    verifiedTotalBytes -= deferred.SourceLength;
                    verifiedSources.Remove(deferred.SourcePath);
                    errorCount++;
                    logger?.LogWarning(ex, "Data_S9 deferred verification failed for '{RelPath}': {Message}", deferred.RelPath, ex.Message);
                }
            }
        }

        if (conflictCount > 0 || errorCount > 0 || verifiedCount != sourceCount || verifiedTotalBytes != sourceTotalBytes)
        {
            if (conflictCount > 0)
            {
                if (cacheDirty
                    || !cacheExisted
                    || nextConflicts.Count != cachedConflicts.Count
                    || nextVerified.Count != cachedVerified.Count)
                {
                    SaveConflictCache(fullRoot, updatesDir, conflictCachePath, nextConflicts, nextVerified, logger);
                }
            }
            else if (nextConflicts.Count == 0 && cacheExisted)
            {
                TryDeleteConflictCache(fullRoot, conflictCachePath, logger);
            }

            var status = conflictCount > 0 ? DataLayoutMigrationStatus.PartialConflict : DataLayoutMigrationStatus.Failed;
            var cacheNote = cachedConflictCount > 0 || cachedVerifiedCount > 0
                ? $" (skipped re-hash for {cachedConflictCount} unchanged conflict(s) and {cachedVerifiedCount} unchanged verified file(s))"
                : string.Empty;
            var msg = $"Data_S9 migration did not remove legacy folder (verified {verifiedCount}/{sourceCount} files, {verifiedTotalBytes}/{sourceTotalBytes} bytes, {conflictCount} conflict(s), {errorCount} error(s)){cacheNote}.";
            if (conflictCount > 0 && cachedConflictCount == conflictCount && errorCount == 0)
            {
                logger?.LogInformation("{Message}", msg);
            }
            else
            {
                logger?.LogWarning("{Message}", msg);
            }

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
                if (!UpdatePaths.GoesThroughLink(fullRoot, sourcePath) && !IsLinkOrReparsePoint(new FileInfo(sourcePath)))
                {
                    ClearReadOnlyIfNonLink(sourcePath, isDirectory: false);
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
        if (cacheExisted)
        {
            TryDeleteConflictCache(fullRoot, conflictCachePath, logger);
        }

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

    private static bool IsLinkOrReparsePoint(FileSystemInfo info)
    {
        if (info.LinkTarget is not null)
        {
            return true;
        }

        var attrs = info.Attributes;
        return attrs != (FileAttributes)(-1) && attrs.HasFlag(FileAttributes.ReparsePoint);
    }

    private static void ClearReadOnlyIfNonLink(string path, bool isDirectory)
    {
        FileSystemInfo info = isDirectory ? new DirectoryInfo(path) : new FileInfo(path);
        if (!info.Exists || IsLinkOrReparsePoint(info))
        {
            return;
        }

        if (info.Attributes.HasFlag(FileAttributes.ReadOnly))
        {
            info.Attributes &= ~FileAttributes.ReadOnly;
        }
    }

    private static bool TryScanLegacyTree(
        string fullRoot,
        string legacyDir,
        out List<string> files,
        out List<string> dirs,
        out string? linkedEntry)
    {
        files = [];
        dirs = [];
        linkedEntry = null;

        var rootInfo = new DirectoryInfo(legacyDir);
        if (IsLinkOrReparsePoint(rootInfo) || UpdatePaths.GoesThroughLink(fullRoot, legacyDir))
        {
            linkedEntry = Path.GetRelativePath(fullRoot, legacyDir);
            return false;
        }

        var stack = new Stack<string>();
        stack.Push(legacyDir);
        while (stack.Count > 0)
        {
            var currentDir = stack.Pop();
            foreach (var entry in new DirectoryInfo(currentDir).EnumerateFileSystemInfos())
            {
                if (IsLinkOrReparsePoint(entry) || UpdatePaths.GoesThroughLink(fullRoot, entry.FullName))
                {
                    linkedEntry = Path.GetRelativePath(fullRoot, entry.FullName);
                    return false;
                }

                if (entry is DirectoryInfo)
                {
                    dirs.Add(entry.FullName);
                    stack.Push(entry.FullName);
                }
                else
                {
                    files.Add(entry.FullName);
                }
            }
        }

        files.Sort(StringComparer.OrdinalIgnoreCase);
        dirs.Sort((a, b) =>
        {
            var byLen = b.Length.CompareTo(a.Length);
            return byLen != 0 ? byLen : StringComparer.OrdinalIgnoreCase.Compare(a, b);
        });
        return true;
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
            var stack = new Stack<string>();
            stack.Push(targetDir);
            while (stack.Count > 0)
            {
                var currentDir = stack.Pop();
                foreach (var entry in new DirectoryInfo(currentDir).EnumerateFileSystemInfos())
                {
                    if (IsLinkOrReparsePoint(entry) || UpdatePaths.GoesThroughLink(fullRoot, entry.FullName))
                    {
                        continue;
                    }

                    if (entry is DirectoryInfo)
                    {
                        stack.Push(entry.FullName);
                        continue;
                    }

                    var file = entry.FullName;
                    var fileName = entry.Name;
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

                    if (entry.LastWriteTimeUtc >= staleCutoffUtc)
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

    private static bool ProbeSameVolume(string fullRoot, string legacyDir, string targetDir, ILogger? logger)
    {
        var probeSrc = Path.Combine(legacyDir, $".probe{TempMarker}{Guid.NewGuid():N}");
        var probeDst = Path.Combine(targetDir, $".probe{TempMarker}{Guid.NewGuid():N}");
        try
        {
            Directory.CreateDirectory(targetDir);
            if (UpdatePaths.GoesThroughLink(fullRoot, targetDir))
            {
                return false;
            }

            Directory.CreateDirectory(probeSrc);
            Directory.Move(probeSrc, probeDst);
            return true;
        }
        catch (IOException ex) when (IsCrossVolumeException(ex))
        {
            logger?.LogDebug(ex, "Data_S9 migration detected cross-volume move between '{LegacyDir}' and '{TargetDir}'; using verified copy.", legacyDir, targetDir);
            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger?.LogDebug(ex, "Data_S9 volume probe fell back to verified copy for '{TargetDir}'.", targetDir);
            return false;
        }
        finally
        {
            try
            {
                if (Directory.Exists(probeSrc))
                {
                    Directory.Delete(probeSrc, recursive: false);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // best effort cleanup
            }

            try
            {
                if (Directory.Exists(probeDst))
                {
                    Directory.Delete(probeDst, recursive: false);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // best effort cleanup
            }
        }
    }

    private static bool IsCrossVolumeException(IOException ex) =>
        ex.HResult == unchecked((int)0x80070011) || ex.HResult == 18;

    private static bool HasSufficientFreeSpace(string destDirectory, long requiredBytes, long safetyMarginBytes, out long availableBytes)
    {
        try
        {
            var queryDir = HNMO.Interfaces.DiskSpaceHelper.ResolveDriveQueryDirectory(destDirectory) ?? destDirectory;
            var drive = new DriveInfo(queryDir);
            if (drive.IsReady)
            {
                availableBytes = drive.AvailableFreeSpace;
                return availableBytes >= requiredBytes + safetyMarginBytes;
            }
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            // Fall through when drive metadata is unavailable (e.g., UNC paths).
        }

        availableBytes = -1;
        return true;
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
                    ClearReadOnlyIfNonLink(dir, isDirectory: true);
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
                    ClearReadOnlyIfNonLink(legacyDir, isDirectory: true);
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

    private static bool MatchesFingerprint(
        Dictionary<string, CachedFilePair> cache,
        string relPath,
        long sourceLength,
        long sourceMtimeTicks,
        long destLength,
        long destMtimeTicks,
        out CachedFilePair entry)
    {
        if (cache.TryGetValue(relPath, out var candidate)
            && candidate.SourceLength == sourceLength
            && candidate.SourceLastWriteUtcTicks == sourceMtimeTicks
            && candidate.DestLength == destLength
            && candidate.DestLastWriteUtcTicks == destMtimeTicks)
        {
            entry = candidate;
            return true;
        }

        entry = default!;
        return false;
    }

    private static (Dictionary<string, CachedFilePair> Conflicts, Dictionary<string, CachedFilePair> Verified, bool Existed) LoadConflictCache(
        string fullRoot,
        string cachePath,
        ILogger? logger)
    {
        var conflicts = new Dictionary<string, CachedFilePair>(StringComparer.OrdinalIgnoreCase);
        var verified = new Dictionary<string, CachedFilePair>(StringComparer.OrdinalIgnoreCase);
        if (UpdatePaths.GoesThroughLink(fullRoot, cachePath) || !File.Exists(cachePath))
        {
            return (conflicts, verified, false);
        }

        try
        {
            var info = new FileInfo(cachePath);
            if (IsLinkOrReparsePoint(info) || info.Length > MaxConflictCacheBytes)
            {
                return (conflicts, verified, true);
            }

            var parsed = JsonSerializer.Deserialize(File.ReadAllText(cachePath), BridgeJsonContext.Default.ConflictCacheFile);
            if (parsed is null || parsed.Version != ConflictCacheVersion)
            {
                return (conflicts, verified, true);
            }

            AddValidEntries(parsed.Conflicts, conflicts);
            AddValidEntries(parsed.Verified, verified);
            return (conflicts, verified, true);
        }
        catch (Exception ex)
        {
            logger?.LogDebug(ex, "Ignoring unreadable Data_S9 conflict cache '{Path}'.", cachePath);
            return (conflicts, verified, true);
        }
    }

    private static void AddValidEntries(List<CachedFilePair>? source, Dictionary<string, CachedFilePair> target)
    {
        if (source is null)
        {
            return;
        }

        foreach (var entry in source)
        {
            if (entry is not null
                && !string.IsNullOrWhiteSpace(entry.RelPath)
                && entry.SourceLength >= 0
                && entry.DestLength >= 0)
            {
                target[entry.RelPath] = entry;
            }
        }
    }

    private static void SaveConflictCache(
        string fullRoot,
        string updatesDir,
        string cachePath,
        Dictionary<string, CachedFilePair> conflicts,
        Dictionary<string, CachedFilePair> verified,
        ILogger? logger)
    {
        if (UpdatePaths.GoesThroughLink(fullRoot, updatesDir) || UpdatePaths.GoesThroughLink(fullRoot, cachePath))
        {
            return;
        }

        string? tempPath = null;
        try
        {
            Directory.CreateDirectory(updatesDir);
            if (UpdatePaths.GoesThroughLink(fullRoot, updatesDir) || UpdatePaths.GoesThroughLink(fullRoot, cachePath))
            {
                return;
            }

            var payload = new ConflictCacheFile(
                ConflictCacheVersion,
                conflicts.Values.OrderBy(e => e.RelPath, StringComparer.OrdinalIgnoreCase).ToList(),
                verified.Values.OrderBy(e => e.RelPath, StringComparer.OrdinalIgnoreCase).ToList());
            var jsonBytes = JsonSerializer.SerializeToUtf8Bytes(payload, BridgeJsonContext.Default.ConflictCacheFile);
            tempPath = $"{cachePath}{TempMarker}{Guid.NewGuid():N}";
            using (var stream = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(jsonBytes);
                stream.Flush(flushToDisk: true);
            }

            File.Move(tempPath, cachePath, overwrite: true);
        }
        catch (Exception ex)
        {
            logger?.LogDebug(ex, "Could not persist Data_S9 conflict cache '{Path}'.", cachePath);
        }
        finally
        {
            if (tempPath is not null)
            {
                TryDeleteFile(tempPath);
            }
        }
    }

    private static void TryDeleteConflictCache(string fullRoot, string cachePath, ILogger? logger)
    {
        try
        {
            if (!File.Exists(cachePath)
                || UpdatePaths.GoesThroughLink(fullRoot, cachePath)
                || IsLinkOrReparsePoint(new FileInfo(cachePath)))
            {
                return;
            }

            ClearReadOnlyIfNonLink(cachePath, isDirectory: false);
            File.Delete(cachePath);
        }
        catch (Exception ex)
        {
            logger?.LogDebug(ex, "Could not remove Data_S9 conflict cache '{Path}'.", cachePath);
        }
    }

    private static bool TryDeleteFile(string path)
    {
        try
        {
            if (!File.Exists(path) || IsLinkOrReparsePoint(new FileInfo(path)))
            {
                return false;
            }

            ClearReadOnlyIfNonLink(path, isDirectory: false);
            File.Delete(path);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
