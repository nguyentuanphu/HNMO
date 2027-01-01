// <copyright file="UpdateLeftovers.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

using HNMO.Interfaces;

/// <summary>
/// Takes away what a finished update leaves in save/updates (about 2.6 GB). The installer can't do it: it is the program of
/// the old version, and it runs from there. So the version which runs cleans, also what an earlier version left:
/// <list type="bullet">
/// <item>the downloaded files (&lt;version&gt;/files) as soon as no update is unsettled;</item>
/// <item>the installer (runner) <see cref="KeepInstaller"/> after the update, while the new version answers: the installer of
/// 1.0.5 and older leaves neither a lock nor a marker while it waits for the new version, and may still go back;</item>
/// <item>the version from before (&lt;version&gt;/backup) <see cref="KeepOldVersion"/> after the update, while the new version
/// answers. HNMO itself never goes back after an update is confirmed; until then a host can still do it by hand.</item>
/// </list>
/// The licence file of 1.0.8 and older goes last, when no such version is left which would need it (see
/// <see cref="FolderLicenceFiles"/>).
/// Nothing goes while a journal or a marker says that an update may still go back, while an installer or another start
/// works, nor for a version newer than the installed one (downloaded for the next quiet time).
/// </summary>
internal static class UpdateLeftovers
{
    /// <summary>How long the version from before a confirmed update stays.</summary>
    internal static readonly TimeSpan KeepOldVersion = TimeSpan.FromDays(7);

    /// <summary>How long the installer of the last update stays (it waits up to 10 minutes for the new version).</summary>
    internal static readonly TimeSpan KeepInstaller = TimeSpan.FromHours(1);

    private const string FilesFolderName = "files";
    private const string BackupFolderName = "backup";

    // A folder gets this ending in one step, under the start lock, and is deleted after it: a folder without it is always
    // whole, and no start waits while gigabytes are deleted.
    private const string RemovingSuffix = ".removing";

    private static readonly Lock InstallerGate = new();
    private static bool _installerStarted;

    /// <summary>
    /// Makes and starts an installer of this program, never while its folder is being cleaned. Once it started, its folder
    /// is left alone: it doesn't hold its lock yet, and this program ends soon.
    /// </summary>
    /// <param name="start">Makes the installer's folder and starts it.</param>
    internal static void StartInstaller(Action start)
    {
        lock (InstallerGate)
        {
            start();
            _installerStarted = true;
        }
    }

    /// <summary>Forgets an installer started (tests).</summary>
    internal static void ResetForTest()
    {
        lock (InstallerGate)
        {
            _installerStarted = false;
        }
    }

    /// <summary>Cleans once the installer which started this version has ended, and then regularly, until HNMO stops.</summary>
    /// <param name="root">The HNMO folder.</param>
    /// <param name="runsWell">Whether this version answers now.</param>
    /// <param name="cancellationToken">Ends with the launcher.</param>
    /// <param name="wait">The wait between two looks (tests).</param>
    /// <returns>The task.</returns>
    internal static async Task KeepCleanAsync(string root, Func<Task<bool>> runsWell, CancellationToken cancellationToken, TimeSpan? wait = null)
    {
        try
        {
            while (true)
            {
                await Task.Delay(wait ?? TimeSpan.FromMinutes(1), cancellationToken).ConfigureAwait(false);
                if (!HasUnsettledUpdate(root))
                {
                    try
                    {
                        var answers = await runsWell().ConfigureAwait(false);
                        Clean(root, answers, DateTime.UtcNow);
                        if (answers)
                        {
                            RemoveOldLicenceFiles(root);
                        }
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        // nothing here is urgent: the next look tries again
                        UpdateApplier.AppendUpdateLog(HnmoUpdater.ResolveDataDir(root), $"The leftovers of finished updates couldn't be taken away now: {ex.Message}");
                    }

                    await Task.Delay(wait ?? TimeSpan.FromHours(1), cancellationToken).ConfigureAwait(false);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // HNMO stops
        }
    }

    /// <summary>Takes away what no update needs any more. Stopped half-way, the next call goes on.</summary>
    /// <param name="root">The HNMO folder.</param>
    /// <param name="runsWell">Whether the installed version answers now.</param>
    /// <param name="nowUtc">The time.</param>
    /// <param name="lockWait">How long to wait for another start (tests).</param>
    /// <returns>How many folders went, and their size.</returns>
    internal static (int Folders, long Bytes) Clean(string root, bool runsWell, DateTime nowUtc, TimeSpan? lockWait = null)
    {
        var saveDir = HnmoUpdater.ResolveDataDir(root);
        var updates = Path.Combine(saveDir, "updates");
        if (!Directory.Exists(updates))
        {
            return (0, 0);
        }

        var folders = 0;
        long bytes = 0;
        var goes = new List<string>();
        try
        {
            using var startLock = UpdateApplier.HoldStartLock(root, lockWait ?? TimeSpan.FromSeconds(2));
            if (startLock is null || HasUnsettledUpdate(root) || HnmoUpdater.ReadVersion(root) is not { } installed || !Version.TryParse(installed, out _))
            {
                return (0, 0);
            }

            var hasOwnBackup = Directory.Exists(Path.Combine(updates, installed, BackupFolderName));
            foreach (var folder in Directory.EnumerateDirectories(updates))
            {
                var version = Path.GetFileName(folder);
                if (!Version.TryParse(version, out _) || HnmoUpdater.IsNewer(version, installed) || IsLink(folder))
                {
                    continue;
                }

                SetAside(Path.Combine(folder, FilesFolderName));
                var backup = Path.Combine(folder, BackupFolderName);
                var superseded = hasOwnBackup && version != installed;
                SetAside(backup, superseded || (runsWell && nowUtc - InstalledUtc(folder) >= KeepOldVersion));
            }

            var lastUpdate = Path.Combine(updates, installed);
            var installerDone = runsWell && (!Directory.Exists(lastUpdate) || nowUtc - InstalledUtc(lastUpdate) >= KeepInstaller);
            lock (InstallerGate)
            {
                SetAside(Path.Combine(updates, UpdateApplier.RunnerFolderName), installerDone && !_installerStarted && !UpdateApplier.IsRunnerInUse(root));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // the next look goes on
        }

        goes.ForEach(Remove);
        if (folders > 0)
        {
            UpdateApplier.AppendUpdateLog(saveDir, $"Took away {folders} folder(s) of finished updates in updates: {bytes / 1048576.0:0.0} MB free again.");
        }

        return (folders, bytes);

        // Also what an earlier cleaning set aside but didn't delete to the end.
        void SetAside(string folder, bool goesNow = true)
        {
            var removing = folder + RemovingSuffix;
            var left = Directory.Exists(removing);
            if (!left && goesNow && Directory.Exists(folder) && !IsLink(folder))
            {
                try
                {
                    Directory.Move(folder, removing);
                    left = true;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // a file still in use (Windows): the next look takes it
                }
            }

            if (left && !IsLink(removing))
            {
                goes.Add(removing);
            }
        }

        void Remove(string folder)
        {
            try
            {
                var size = SizeOf(folder);
                Directory.Delete(folder, recursive: true);
                folders++;
                bytes += size;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // a file still in use (Windows): the next look takes it
            }
        }
    }

    /// <summary>
    /// Takes away the licence files of earlier versions which the server took over (they are in the state file now). They stay
    /// while the folder still has an earlier version to go back to, and a file which was never taken over always stays.
    /// </summary>
    /// <param name="root">The HNMO folder.</param>
    /// <returns>How many files went.</returns>
    internal static int RemoveOldLicenceFiles(string root)
    {
        var removed = 0;
        try
        {
            var saveDir = HnmoUpdater.ResolveDataDir(root);
        var updates = Path.Combine(saveDir, "updates");
            if (HasUnsettledUpdate(root)
                || (Directory.Exists(updates) && Directory.EnumerateDirectories(updates).Any(d => Directory.Exists(Path.Combine(d, BackupFolderName)))))
            {
                return 0;
            }

            var serverDir = Path.Combine(root, "server");
            var settingsPath = HostSettingsStore.ResolveDefaultPath(Directory.Exists(serverDir) ? serverDir : root);
            var stateFile = Path.Combine(Path.GetDirectoryName(settingsPath) ?? root, HubFolderLimits.StateFileName);
            foreach (var file in FolderLicenceFiles.OldFiles(root, serverDir, HostSettingsStore.TryLoad(settingsPath)?.LicenseFilePath).Where(File.Exists))
            {
                if (FolderLicenceFiles.IsTakenOver(stateFile, File.ReadAllBytes(file)))
                {
                    File.Delete(file);
                    removed++;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // the next look goes on
        }

        return removed;
    }

    /// <summary>Whether an installer works, or an update may still go back; a folder which can't be read counts as one.</summary>
    private static bool HasUnsettledUpdate(string root)
    {
        var saveDir = HnmoUpdater.ResolveDataDir(root);
        var updates = Path.Combine(saveDir, "updates");
        if (!Directory.Exists(updates))
        {
            return false;
        }

        try
        {
            return UpdateApplier.IsRunnerInUse(root)
                || UpdatePaths.GoesThroughLink(root, updates)
                || Directory.EnumerateDirectories(updates).Any(d => File.Exists(Path.Combine(d, UpdateApplier.VerifyFileName)) || File.Exists(Path.Combine(d, UpdateApplier.JournalFileName)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return true;
        }
    }

    /// <summary>When the update was installed: its plan is written right before. Without a plan, the time of the backup.</summary>
    private static DateTime InstalledUtc(string folder)
    {
        var plan = Path.Combine(folder, "plan.json");
        return File.Exists(plan) ? File.GetLastWriteTimeUtc(plan) : Directory.GetLastWriteTimeUtc(Path.Combine(folder, BackupFolderName));
    }

    private static bool IsLink(string folder) => new DirectoryInfo(folder).Attributes.HasFlag(FileAttributes.ReparsePoint);

    private static long SizeOf(string folder) =>
        new DirectoryInfo(folder).EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint }).Sum(f => f.Length);
}
