// <copyright file="GameLauncher.LoginRenames.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

using System.Diagnostics;
using HNMO.Interfaces;

/// <content>
/// The changes of login names which the host asked for: a start of HNMO carries them out after the database is up and
/// before any season opens, with a backup first. One which was interrupted is finished before anything else.
/// </content>
internal sealed partial class GameLauncher
{
    // Every step can run twice, so a program which hangs can be ended.
    private static readonly TimeSpan LoginRenameLimit = TimeSpan.FromMinutes(30);

    /// <summary>Carries out what waits.</summary>
    /// <returns><c>false</c>, when an account may have two names, so that no season may open.</returns>
    private async Task<bool> CarryOutLoginRenamesUnlockedAsync(LaunchProgressReporter? progress, CancellationToken cancellationToken)
    {
        List<LoginRenameRequest> open;
        try
        {
            open = [.. LoginRenameRequests.Read(this.SaveFullPath).Where(static r => r.IsOpen)];
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            logger.LogError(ex, "The list of changed login names can't be read.");
            return false;
        }

        if (open.Count == 0)
        {
            return true;
        }

        logger.LogInformation("Login names to change: {Count}. The seasons open after it.", open.Count);
        progress?.SetPhase(LaunchPhase.StartingDatabase, "Changing login names");
        var backup = open.Exists(static r => r.State == LoginRenameState.Waiting)
            ? await this.BackUpBeforeLoginRenamesAsync(cancellationToken).ConfigureAwait(false)
            : null;
        await this.RunLoginRenameProgramAsync(backup, cancellationToken).ConfigureAwait(false);

        // The file says how it ended, not the program: that may have been killed, or be too old to know the task.
        if (LoginRenameRequests.IsUnfinished(this.SaveFullPath))
        {
            return false;
        }

        foreach (var ended in LoginRenameRequests.Read(this.SaveFullPath).Where(r => !r.IsOpen && open.Exists(o => o.OldName == r.OldName && o.NewName == r.NewName && o.RequestedUtc == r.RequestedUtc)))
        {
            var (en, vi) = LoginRenameReason.Explain(ended.Reason);
            HostRecentEvents.Record(
                ended.State == LoginRenameState.Done
                    ? $"Login name changed: {ended.OldName} -> {ended.NewName}. / Đã đổi tên đăng nhập: {ended.OldName} -> {ended.NewName}."
                    : $"Login name not changed: {ended.OldName} -> {ended.NewName}. {en} / Chưa đổi tên đăng nhập: {ended.OldName} -> {ended.NewName}. {vi}",
                options.SettingsFilePath);
        }

        return true;
    }

    private (string Key, string En, string Vi) DescribeUnfinishedLoginRenames()
    {
        LoginRenameRequest? request;
        try
        {
            request = LoginRenameRequests.Read(this.SaveFullPath).FirstOrDefault(static r => r.State is LoginRenameState.Running or LoginRenameState.Undoing);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            return (
                "loginRenamesDamaged",
                $"The seasons stay closed: HNMO can't read save/{LoginRenameRequests.FileName}, so it can't tell whether the change of a login name was interrupted. If you changed no login name lately, rename this file and start HNMO again. Otherwise restore the backup from before the change.",
                $"Các season tạm đóng: HNMO không đọc được save/{LoginRenameRequests.FileName} nên không biết việc đổi tên đăng nhập có bị ngắt giữa chừng không. Nếu gần đây anh/chị không đổi tên đăng nhập nào, hãy đổi tên tệp này rồi khởi động lại HNMO. Nếu có, hãy khôi phục bản sao lưu trước lúc đổi.");
        }

        return (
            "loginRenameUnfinished",
            $"The seasons stay closed: the change of the login name {request?.OldName} to {request?.NewName} was interrupted. Start HNMO again to finish it. If that doesn't help, restore the backup {request?.Backup} from before the change; save/logs/login-renames.log says what is wrong.",
            $"Các season tạm đóng: việc đổi tên đăng nhập {request?.OldName} thành {request?.NewName} bị ngắt giữa chừng. Hãy khởi động lại HNMO để làm tiếp. Nếu vẫn không được, hãy khôi phục bản sao lưu {request?.Backup} trước lúc đổi; save/logs/login-renames.log ghi rõ lỗi gì.");
    }

    /// <summary>Makes a backup with all databases.</summary>
    /// <returns>Its name, or <c>null</c>, when it didn't work.</returns>
    private async Task<string?> BackUpBeforeLoginRenamesAsync(CancellationToken cancellationToken)
    {
        var dumpPath = Path.Combine(this.SaveFullPath, "login-renames-db.sql.tmp");
        using var files = new HNMO.Web.BackupFilesCopy(this.SaveFullPath, logger);
        try
        {
            var dumped = await ControlEndpoints.DumpDatabaseAsync(
                dumpPath,
                () => ControlEndpoints.RunPgDumpAsync(this.PostgresToolPath("pg_dump"), options.DatabasePort, this.CurrentDatabasePassword(), dumpPath, cancellationToken, stateFixed: files.Take, baseDatabaseName: this.SharedDatabaseName()),
                logger).ConfigureAwait(false);
            return dumped ? ControlOperations.CreateBackupZip(this.SaveFullPath, dumpPath, filesDirectory: files.GetDirectory()).FileName : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or System.Security.Cryptography.CryptographicException)
        {
            logger.LogError(ex, "The backup before the change of the login names failed.");
            return null;
        }
        finally
        {
            ControlEndpoints.TryDeleteFile(dumpPath);
        }
    }

    private async Task RunLoginRenameProgramAsync(string? backup, CancellationToken cancellationToken)
    {
        const string task = "--rename-login-names";
        using var log = new RollingLogWriter(this.LogDirectory, "login-renames.log", 10L * 1024 * 1024, 30, 50L * 1024 * 1024);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(LoginRenameLimit);
        try
        {
            using var process = Process.Start(backup is null ? this.CreateServerTaskStart(task) : this.CreateServerTaskStart(task, $"--backup={backup}"))
                ?? throw new InvalidOperationException("The server program didn't start.");
            void Read(string? line)
            {
                if (line is not null)
                {
                    log.WriteLine(line);
                }
            }

            process.OutputDataReceived += (_, e) => Read(e.Data);
            process.ErrorDataReceived += (_, e) => Read(e.Data);
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            try
            {
                await process.WaitForExitAsync(limit.Token).ConfigureAwait(false);
            }
            finally
            {
                if (!process.HasExited)
                {
                    // The next start goes on where it was.
                    process.Kill(entireProcessTree: true);
                    await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
                }
            }

            if (process.ExitCode != 0)
            {
                logger.LogError("The change of the login names ended with {ExitCode}; see login-renames.log.", process.ExitCode);
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogError("The change of the login names took more than {Minutes} minutes and was ended.", LoginRenameLimit.TotalMinutes);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            logger.LogError(ex, "The change of the login names couldn't run.");
        }
    }
}
