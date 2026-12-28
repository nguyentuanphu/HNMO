using HNMO.Interfaces;
using HNMO.Web;

internal sealed class ControlMaintenanceService(
    GameLauncher? launcher,
    LauncherOptions options,
    string contentRoot,
    ILogger<ControlMaintenanceService> logger) : BackgroundService
{
    private DateOnly _lastBackupSydneyDay;
    private DateTimeOffset _lastVacuumUtc = DateTimeOffset.MinValue;

    public string? LastAutoBackupSydney { get; private set; }

    public string? LastVacuumSydney { get; private set; }

    public Task<object> RunMaintenanceCycleAsync(bool forceBackup, bool forceVacuum, CancellationToken cancellationToken)
    {
        var saveDir = Path.GetFullPath(Path.Combine(contentRoot, options.SavePath));
        Directory.CreateDirectory(saveDir);
        var cfg = MaintenanceSettings.Load(saveDir);

        launcher?.RotateLogsIfNeeded();
        var logDir = Path.Combine(saveDir, "logs");
        RollingLogWriter.RotateExternalLogIfNeeded(
            Path.Combine(logDir, "database.log"),
            Math.Max(1L, cfg.MaxLogFileMb) * 1024L * 1024L,
            cfg.MaxLogDays,
            Math.Max(10L, cfg.MaxLogTotalMb) * 1024L * 1024L);
        RollingLogWriter.EnforceRetention(logDir, cfg.MaxLogDays, Math.Max(10L, cfg.MaxLogTotalMb) * 1024L * 1024L);

        return this.RunAsyncWork(saveDir, cfg, forceBackup, forceVacuum, cancellationToken);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var nextMaintenanceUtc = DateTimeOffset.UtcNow.AddMinutes(15);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken).ConfigureAwait(false);
                if (launcher is not null)
                {
                    await launcher.ApplyActiveSeasonSwitchesAsync(stoppingToken).ConfigureAwait(false);
                }

                if (DateTimeOffset.UtcNow >= nextMaintenanceUtc)
                {
                    nextMaintenanceUtc = DateTimeOffset.UtcNow.AddMinutes(15);
                    await this.RunMaintenanceCycleAsync(forceBackup: false, forceVacuum: false, stoppingToken).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Scheduled maintenance cycle failed.");
            }
        }
    }

    private async Task<object> RunAsyncWork(
        string saveDir,
        MaintenanceSettings cfg,
        bool forceBackup,
        bool forceVacuum,
        CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;
        var sydneyStr = ControlOperations.FormatSydneyTime(now);
        var todaySydney = DateOnly.ParseExact(sydneyStr[..10], "yyyy-MM-dd");
        var currentHourSydney = int.Parse(sydneyStr[11..13]);

        BackupInfo? createdBackup = null;
        var backupIsDue = forceBackup || (cfg.AutoBackupEnabled && todaySydney > this._lastBackupSydneyDay && currentHourSydney >= cfg.AutoBackupHourSydney);
        IDisposable? backupLease = null;
        if (backupIsDue && ((launcher?.IsUpdateInProgress?.Invoke() ?? false) || !ControlOperations.TryBeginBackup(out backupLease)))
        {
            // Not marked as done, so the next round tries again.
            logger.LogInformation("The scheduled backup waits: an update, a restore or another backup is running.");
        }
        else if (backupIsDue)
        {
            using var heldBackupLease = backupLease;
            var dumpPath = Path.Combine(saveDir, "auto-backup-db.sql.tmp");
            using var files = new BackupFilesCopy(saveDir, logger);
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                var dumped = false;
                var coinsAgree = false;
                Exception? dumpError = null;
                if (launcher is not null)
                {
                    (dumped, dumpError) = await ControlEndpoints.DumpDatabaseWithErrorAsync(
                        dumpPath,
                        async () => { coinsAgree = await ControlEndpoints.RunPgDumpAsync(launcher.PostgresToolPath("pg_dump"), options.DatabasePort, launcher.CurrentDatabasePassword(), dumpPath, cancellationToken, stateFixed: files.Take, baseDatabaseName: launcher.SharedDatabaseName()).ConfigureAwait(false); },
                        logger).ConfigureAwait(false);
                }
                else
                {
                    ControlEndpoints.TryDeleteFile(dumpPath);
                }

                createdBackup = ControlOperations.CreateBackupZip(saveDir, dumped && File.Exists(dumpPath) ? dumpPath : null, now, filesDirectory: files.GetDirectory());
                if (dumped && !coinsAgree)
                {
                    ControlEndpoints.ReportCoinsMayDiffer(createdBackup.FileName, options.SettingsFilePath, logger);
                }

                this._lastBackupSydneyDay = todaySydney;
                this.LastAutoBackupSydney = sydneyStr;
                if (dumped)
                {
                    BackupAlarm.Worked(saveDir);
                }
                else if (launcher is not null)
                {
                    logger.LogWarning("The automatic backup {File} holds the settings only: the database could not be saved.", createdBackup.FileName);
                    BackupAlarm.Failed(saveDir, automatic: true, now, BackupAlarm.Classify(dumpError));
                }
            }
            catch (Exception ex)
            {
                BackupAlarm.Failed(saveDir, automatic: true, now, BackupAlarm.Classify(ex));
                throw;
            }
            finally
            {
                if (File.Exists(dumpPath))
                {
                    File.Delete(dumpPath);
                }
            }
        }

        var retention = ControlOperations.ApplyBackupRetention(saveDir, cfg.BackupKeepDaily, cfg.BackupKeepWeekly, cfg.BackupKeepMonthly);

        var vacuumRan = false;
        if (launcher is not null && (forceVacuum || now - this._lastVacuumUtc >= TimeSpan.FromHours(cfg.VacuumIntervalHours)))
        {
            try
            {
                await launcher.RunVacuumAnalyzeAsync(cancellationToken).ConfigureAwait(false);
                this._lastVacuumUtc = now;
                this.LastVacuumSydney = ControlOperations.FormatSydneyTime(now);
                vacuumRan = true;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "PostgreSQL VACUUM ANALYZE skipped.");
            }
        }

        return new
        {
            createdBackup,
            retention,
            vacuumRan,
            lastAutoBackupSydney = this.LastAutoBackupSydney,
            lastVacuumSydney = this.LastVacuumSydney,
        };
    }
}
