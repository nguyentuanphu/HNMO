// <copyright file="GameLauncher.WorldDataMove.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

using System.Diagnostics;
using System.Text.Json;
using HNMO.Interfaces;

/// <content>
/// The change to the mode in which each season has its own program and database, at a start of HNMO. While the world data of
/// Season 6.3 is moved, the web page and the admin panel are up and all games are closed. When it doesn't work, the same
/// start goes on in the old mode, with the data untouched.
/// </content>
internal sealed partial class GameLauncher
{
    // Season 6.3 has one big table at most; a server program which writes nothing for so long hangs.
    private static readonly TimeSpan WorldDataMoveSilenceLimit = TimeSpan.FromMinutes(30);

    // The installer waits up to 10 minutes for the new version, and confirms it a few seconds after its pages answer.
    private static readonly TimeSpan InstallerConfirmLimit = TimeSpan.FromMinutes(15);

    // Whether this start tries the move; the state file says "pending" then.
    private bool _triesWorldDataMove;

    // The percent of a move which runs now, or -1.
    private static readonly TimeSpan DoneNoticeTime = TimeSpan.FromDays(7);

    private int _worldDataMovePercent = -1;

    private volatile bool _worldDataMoveClosesAllGames;

    private volatile bool _bringsWorldDataBack;

    // The mode was changed during the start: the start begins again.
    private bool _startsInOtherMode;

    /// <summary>Gets or sets the run of the server program (tests).</summary>
    internal Func<IProgress<WorldDataMoveReport>, CancellationToken, Task<WorldDataMoveReportResult>>? MoveWorldDataForTests { get; set; }

    /// <summary>Gets or sets what <see cref="AreTwoStepCommitsOffAsync"/> answers next to <see cref="MoveWorldDataForTests"/> (tests).</summary>
    internal bool TwoStepCommitsAreOffForTests { get; set; }

    /// <summary>Gets why the data couldn't be brought back, when the last try didn't work.</summary>
    internal (string En, string Vi)? WorldDataNotReturned { get; private set; }

    /// <summary>Gets or sets whether the update is confirmed (tests).</summary>
    internal Func<bool>? IsUpdateConfirmedForTests { get; set; }

    /// <summary>Gets or sets an override for <see cref="IsWorldDataMovedAsync"/> (tests).</summary>
    internal Func<string, CancellationToken, Task<bool?>>? IsWorldDataMovedForTests { get; set; }

    /// <summary>Gets or sets an override for <see cref="DoesDatabaseHaveLegacyWorldAsync"/> (tests).</summary>
    internal Func<string, CancellationToken, Task<bool>>? DoesDatabaseHaveLegacyWorldForTests { get; set; }

    // Whether the start holds all seasons back until the installer has confirmed the update.
    private volatile bool _waitsForConfirmedUpdate;

    private static string? RunningVersion(string root) => HnmoUpdater.ReadVersion(root);

    private string HnmoRoot => Path.GetFullPath(Path.Combine(this.SaveFullPath, ".."));

    internal async Task<DetailedLifecycleOutcome> LaunchDetailedUnlockedAsync(CancellationToken cancellationToken, bool openControlOnFailure = false)
    {
        this.PrepareWorldDataMove();
        try
        {
            var outcome = await this.LaunchInCurrentModeUnlockedAsync(cancellationToken, openControlOnFailure).ConfigureAwait(false);
            for (var changes = 0; this._startsInOtherMode && changes < 2; changes++)
            {
                this._startsInOtherMode = false;
                outcome = await this.LaunchInCurrentModeUnlockedAsync(cancellationToken, openControlOnFailure).ConfigureAwait(false);
            }

            return outcome;
        }
        finally
        {
            Volatile.Write(ref this._worldDataMovePercent, -1);
            this.ForgetUnusedWorldDataMoveTry();
        }
    }

    /// <summary>Tells the pages about a move which runs, didn't work or was made in the last days.</summary>
    /// <returns><c>null</c>, when there's nothing to tell.</returns>
    internal WorldDataMoveView? DescribeWorldDataMove()
    {
        if (Volatile.Read(ref this._worldDataMovePercent) is >= 0 and var percent)
        {
            var allClosed = this._worldDataMoveClosesAllGames;
            var (en, vi) = this._bringsWorldDataBack ? WorldDataMoveTexts.MovingBack : WorldDataMoveTexts.Moving(allClosed);
            return new WorldDataMoveView("moving", percent, allClosed, CanTryAgain: false, en, vi);
        }

        var state = WorldDataMoveState.Read(this.SaveFullPath);
        if (options.MovesWorldData && state is { State: WorldDataMoveState.Failed } failed)
        {
            var (en, vi) = WorldDataMoveTexts.Notice(failed, seasonSixIsDown: this._downReason == "failed");
            return new WorldDataMoveView("failed", 0, AllGamesClosed: false, failed.GaveUp, en, vi);
        }

        if (state is { State: WorldDataMoveState.Done, Reason: WorldDataMoveTexts.Moved } done && DateTime.UtcNow - done.AtUtc < DoneNoticeTime)
        {
            var (en, vi) = WorldDataMoveTexts.Done;
            return new WorldDataMoveView("done", 100, AllGamesClosed: false, CanTryAgain: false, en, vi);
        }

        return null;
    }

    /// <summary>Lets HNMO try the move again after it gave up.</summary>
    /// <returns><c>true</c>, when there was something to try again.</returns>
    internal bool AllowWorldDataMoveAgain()
    {
        if (WorldDataMoveState.Read(this.SaveFullPath) is not { State: WorldDataMoveState.Failed } state)
        {
            return false;
        }

        (state with { Tries = 0, Reason = state.IsMovedBack ? null : state.Reason }).Write(this.SaveFullPath);
        return true;
    }

    /// <summary>
    /// Brings the world data of Season 6.3 back into the shared database, with everything played since the move, so that an
    /// older HNMO can be installed. All games stop for it and start again afterwards. Without success nothing changes.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The outcome.</returns>
    internal async Task<DetailedLifecycleOutcome> BringWorldDataBackAsync(CancellationToken cancellationToken)
    {
        if (!this.IsStandaloneSharedHostMode())
        {
            const string En = "The Season 6.3 data is in the shared database already.";
            const string Vi = "Dữ liệu Season 6.3 vốn đang nằm trong cơ sở dữ liệu chung.";
            return DetailedLifecycleOutcome.Success() with { MessageKey = "worldDataNotMoved", MessageEn = En, MessageVi = Vi };
        }

        // In the file, because the restart stops the database too: HNMO goes on with it when it ends in between.
        var before = WorldDataMoveState.Read(this.SaveFullPath);
        this.WorldDataNotReturned = null;
        if (!this.TryWriteWorldDataMove(new WorldDataMoveState(WorldDataMoveState.Returning, 0, RunningVersion(this.HnmoRoot), AtUtc: DateTime.UtcNow)))
        {
            var text = WorldDataMoveTexts.NotReturned(new WorldDataMoveReportResult(false, WorldDataMoveTexts.StateNotWritten));
            return DetailedLifecycleOutcome.Failure(StatusCodes.Status409Conflict, "worldDataNotReturned", text.En, text.Vi);
        }

        var outcome = await this.RestartGameCoreAsync(cancellationToken).ConfigureAwait(false);
        if (!outcome.Ok)
        {
            if (before is not null && WorldDataMoveState.Read(this.SaveFullPath) is { State: WorldDataMoveState.Returning, Tries: 0 })
            {
                this.TryWriteWorldDataMove(before); // the restart was refused before it began
            }

            return outcome;
        }

        if (this.WorldDataNotReturned is { } reason)
        {
            return DetailedLifecycleOutcome.Failure(StatusCodes.Status409Conflict, "worldDataNotReturned", reason.En, reason.Vi);
        }

        var (en, vi) = WorldDataMoveTexts.Notice(new WorldDataMoveState(WorldDataMoveState.Failed, WorldDataMoveState.MaxTries, null, WorldDataMoveTexts.MovedBack));
        return outcome with { MessageKey = "worldDataReturned", MessageEn = en, MessageVi = vi };
    }

    /// <summary>
    /// After the database started and before any program of HNMO uses it: brings the data back when the host asked for it.
    /// </summary>
    /// <returns><c>true</c>, when it's back and the start begins again in the old mode.</returns>
    private async Task<bool> BringWorldDataBackAtStartUnlockedAsync(LaunchProgressReporter progress, CancellationToken cancellationToken)
    {
        if (WorldDataMoveState.Read(this.SaveFullPath) is not { State: WorldDataMoveState.Returning } state)
        {
            return false;
        }

        WorldDataMoveReportResult result;
        if (state.Tries >= WorldDataMoveState.MaxTries)
        {
            result = new WorldDataMoveReportResult(false, "failed", "HNMO ended during each try.");
        }
        else if (!this.TryWriteWorldDataMove(state with { Tries = state.Tries + 1 }))
        {
            result = new WorldDataMoveReportResult(false, WorldDataMoveTexts.StateNotWritten); // the tries have to be counted
        }
        else
        {
            this._bringsWorldDataBack = true;
            try
            {
                result = await this.RunWorldDataMoveAsync(progress, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                this._bringsWorldDataBack = false;
            }
        }

        (string En, string Vi) text;
        if (result.Ok)
        {
            this.SetSeparateMode(false);

            // As if HNMO had given up: only the host's "Try again" moves the data again.
            var returned = new WorldDataMoveState(WorldDataMoveState.Failed, WorldDataMoveState.MaxTries, state.Version, WorldDataMoveTexts.MovedBack, AtUtc: DateTime.UtcNow);
            this.TryWriteWorldDataMove(returned); // otherwise the next start does it, see PrepareWorldDataMove
            text = WorldDataMoveTexts.Notice(returned);
            this._startsInOtherMode = true;
            this.EmitWorldDataMoveNotice(LogLevel.Information, text);
        }
        else
        {
            this.RememberWorldDataMove(WorldDataMoveState.Done, new WorldDataMoveReportResult(true, "already-done"));
            text = WorldDataMoveTexts.NotReturned(result);
            this.WorldDataNotReturned = text;
            this.EmitWorldDataMoveNotice(LogLevel.Warning, text, result.Reason, result.Detail);
        }

        HostRecentEvents.Record($"{text.En} / {text.Vi}", options.SettingsFilePath);
        return result.Ok;
    }

    private void PrepareWorldDataMove()
    {
        this._triesWorldDataMove = false;
        this._startsInOtherMode = false;
        if (!options.MovesWorldData || !this.HasServerBinary() || LoadLiveHostSettings(options) is not { } settings)
        {
            return;
        }

        var version = RunningVersion(this.HnmoRoot);
        var state = WorldDataMoveState.Read(this.SaveFullPath);
        try
        {
            if (settings.StandaloneSharedHostMode && state?.State != WorldDataMoveState.Pending)
            {
                return;
            }

            if (state?.State == WorldDataMoveState.Returning)
            {
                // The data is back, but HNMO ended before it noted that, or couldn't: it stays where the host wants it.
                new WorldDataMoveState(WorldDataMoveState.Failed, WorldDataMoveState.MaxTries, state.Version, WorldDataMoveTexts.MovedBack, AtUtc: DateTime.UtcNow).Write(this.SaveFullPath);
                return;
            }

            if (!WorldDataMoveState.ShallTry(state, version))
            {
                if (state!.State == WorldDataMoveState.Pending)
                {
                    // HNMO ended during each try. The start in the old mode notices when the data was moved after all.
                    (state with { State = WorldDataMoveState.Failed, AtUtc = DateTime.UtcNow }).Write(this.SaveFullPath);
                    this.SetSeparateMode(false);
                }

                return;
            }

            new WorldDataMoveState(WorldDataMoveState.Pending, WorldDataMoveState.TriesOf(state, version) + 1, version, AtUtc: DateTime.UtcNow).Write(this.SaveFullPath);
            this.SetSeparateMode(true);
            this._triesWorldDataMove = true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            logger.LogWarning(ex, "The mode with a separate Season 6.3 isn't tried at this start, because its files couldn't be written.");
        }
    }

    // A start which ended before the move began (stopped by the host, a port in use) isn't a try.
    private void ForgetUnusedWorldDataMoveTry()
    {
        if (!this._triesWorldDataMove)
        {
            return;
        }

        this._triesWorldDataMove = false;
        try
        {
            if (WorldDataMoveState.Read(this.SaveFullPath) is { State: WorldDataMoveState.Pending } state)
            {
                (state with { Tries = Math.Max(0, state.Tries - 1) }).Write(this.SaveFullPath);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "The unused try to move the Season 6.3 data couldn't be taken back.");
        }
    }

    private void SetSeparateMode(bool separate)
    {
        var settings = LoadLiveHostSettings(options) ?? throw new IOException("The settings file can't be read.");
        settings.StandaloneSharedHostMode = separate;
        HostSettingsStore.Save(options.SettingsFilePath!, settings);
        options.StandaloneSharedHostMode = separate;
    }

    internal static string ResolveSharedDatabaseName(HostSettings? live)
    {
        var shared = live?.SharedHostDatabaseName?.Trim();
        if (!string.IsNullOrEmpty(shared) && !string.Equals(shared, MainDatabaseName, StringComparison.Ordinal))
        {
            return shared;
        }

        var db = live?.DatabaseName?.Trim();
        return !string.IsNullOrEmpty(db) ? db : MainDatabaseName;
    }

    internal string SharedDatabaseName() =>
        ResolveSharedDatabaseName(LoadLiveHostSettings(options));

    /// <summary>
    /// Checks whether Season 6.3's data already resides in its own database while starting in the older mode,
    /// switching into split mode and notifying the host in the active UI/locale language on both console and log outputs.
    /// </summary>
    internal async Task<bool> TryAdoptAlreadyMovedModeAtStartUnlockedAsync(bool standalone, CancellationToken cancellationToken)
    {
        if (standalone || !options.MovesWorldData || await this.IsWorldDataMovedAsync(this.SharedDatabaseName(), cancellationToken).ConfigureAwait(false) != true)
        {
            return false;
        }

        // The settings file is older than the data (a restored file, HNMO ended at the last step of the move).
        this.EmitWorldDataMoveNotice(LogLevel.Warning, WorldDataMoveTexts.AlreadyMoved);
        this.SetSeparateMode(true);
        this.RememberWorldDataMove(WorldDataMoveState.Done, new WorldDataMoveReportResult(true, "already-done"));
        this._startsInOtherMode = true;
        return true;
    }

    /// <summary>
    /// After the shared host started: moves the data, before any game opens. Without success the shared host is stopped, the
    /// settings say the old mode again and <see cref="_startsInOtherMode"/> is set.
    /// </summary>
    /// <returns><c>true</c>, when the games can open in the new mode.</returns>
    internal async Task<bool> MoveWorldDataAtStartUnlockedAsync(bool seasonSixStarts, LaunchProgressReporter progress, CancellationToken cancellationToken)
    {
        var shared = this.SharedDatabaseName();
        WorldDataMoveReportResult result;
        if (await this.IsWorldDataMovedAsync(shared, cancellationToken).ConfigureAwait(false) == true)
        {
            result = new WorldDataMoveReportResult(true, "already-done");
        }
        else if (await this.DoesDatabaseHaveLegacyWorldAsync(shared, cancellationToken).ConfigureAwait(false))
        {
            if (!seasonSixStarts)
            {
                // Its data is moved when Season 6.3 is switched on (StartSecondaryDetailedUnlockedAsync).
                // The other seasons need the setting at once, though: without it none of them would start.
                result = await this.AreTwoStepCommitsOffAsync(cancellationToken).ConfigureAwait(false)
                    ? new WorldDataMoveReportResult(false, WorldDataMoveTexts.NoPreparedTransactions, "max_prepared_transactions = 0")
                    : new WorldDataMoveReportResult(true, "later");
                if (result.Ok)
                {
                    this.EmitWorldDataMoveNotice(LogLevel.Information, WorldDataMoveTexts.DeferredUntilSeasonSixStarts);
                }
            }
            else if (!await this.WaitForConfirmedUpdateAsync(progress, cancellationToken).ConfigureAwait(false))
            {
                result = new WorldDataMoveReportResult(false, WorldDataMoveTexts.NotConfirmed);
            }
            else
            {
                this.EmitWorldDataMoveNotice(LogLevel.Information, WorldDataMoveTexts.StartingMove);
                result = await this.RunWorldDataMoveAsync(progress, cancellationToken).ConfigureAwait(false);
                result = result.Ok ? result with { Reason = WorldDataMoveTexts.Moved } : result;
            }
        }
        else
        {
            // Nothing to copy, but the record in the database would stop the old version too.
            result = await this.WaitForConfirmedUpdateAsync(progress, cancellationToken).ConfigureAwait(false)
                ? await this.RunWorldDataMoveAsync(progress, cancellationToken).ConfigureAwait(false)
                : new WorldDataMoveReportResult(false, WorldDataMoveTexts.NotConfirmed);
        }

        if (result.Ok)
        {
            this.RememberWorldDataMove(WorldDataMoveState.Done, result);
            return true;
        }

        await this.ReturnToOldModeUnlockedAsync(result, cancellationToken).ConfigureAwait(false);
        return false;
    }

    /// <summary>Goes on in the old mode at the same start, and says why.</summary>
    internal async Task ReturnToOldModeUnlockedAsync(WorldDataMoveReportResult result, CancellationToken cancellationToken)
    {
        await this.StopPrimaryUnlockedAsync(forRestart: true, cancellationToken).ConfigureAwait(false);
        if (this._server is { HasExited: false })
        {
            throw new InvalidOperationException("The shared host didn't stop, so the games can't open in the old mode. Restart HNMO.");
        }

        this.SetSeparateMode(false);
        var state = this.RememberWorldDataMove(WorldDataMoveState.Failed, result);
        var notice = WorldDataMoveTexts.Notice(state);
        this.EmitWorldDataMoveNotice(LogLevel.Warning, notice, result.Reason, result.Detail);
        HostRecentEvents.Record($"{notice.En} / {notice.Vi}", options.SettingsFilePath);
        this._triesWorldDataMove = false;
        this._startsInOtherMode = true;
    }

    private void EmitWorldDataMoveNotice(LogLevel level, (string En, string Vi) notice, string? reason = null, string? detail = null)
    {
        var message = WorldDataMoveTexts.Pick(notice);
        if (reason is not null)
        {
            logger.Log(level, LauncherConsoleLoggerProvider.ProgressEvent, "{Message} ({Reason}: {Detail})", message, reason, detail);
        }
        else
        {
            logger.Log(level, LauncherConsoleLoggerProvider.ProgressEvent, "{Message}", message);
        }

        Console.WriteLine(message);
    }

    private WorldDataMoveState RememberWorldDataMove(string state, WorldDataMoveReportResult result)
    {
        if (state == WorldDataMoveState.Done && result.Reason != WorldDataMoveTexts.Moved
            && WorldDataMoveState.Read(this.SaveFullPath) is { State: WorldDataMoveState.Done, Reason: WorldDataMoveTexts.Moved } before)
        {
            return before; // The host still reads when it was moved.
        }

        var version = RunningVersion(this.HnmoRoot);
        var tries = state == WorldDataMoveState.Done ? 0 : Math.Max(1, WorldDataMoveState.TriesOf(WorldDataMoveState.Read(this.SaveFullPath), version));
        var remembered = new WorldDataMoveState(state, tries, version, result.Reason, result.Detail, result.NeededMegabytes, result.FreeMegabytes, DateTime.UtcNow);
        this.TryWriteWorldDataMove(remembered);
        return remembered;
    }

    /// <summary>
    /// Writes the state. Without success HNMO goes on: which database is the right one says the record in the shared one, and
    /// the next start finds the state of before, asks the database again and corrects the file.
    /// </summary>
    private bool TryWriteWorldDataMove(WorldDataMoveState state)
    {
        try
        {
            state.Write(this.SaveFullPath);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "The state \"{State}\" of moving the Season 6.3 data couldn't be written into {File}.", state.State, WorldDataMoveState.FileName);
            return false;
        }
    }

    private bool IsUpdateConfirmed() => this.IsUpdateConfirmedForTests?.Invoke() ?? UpdateApplier.FindStartedByInstaller(this.HnmoRoot) is null;

    // Until the installer has seen this version answer, it may still go back to the old one: the data isn't touched before.
    private async Task<bool> WaitForConfirmedUpdateAsync(LaunchProgressReporter progress, CancellationToken cancellationToken)
    {
        var until = DateTime.UtcNow + InstallerConfirmLimit;
        try
        {
            while (!this.IsUpdateConfirmed())
            {
                // The installer may wait for the admin port of a season which waits here: the Shared Host answers for it.
                this._waitsForConfirmedUpdate = true;
                if (DateTime.UtcNow > until)
                {
                    return false;
                }

                progress.SetMove(0, "Waiting until the update is confirmed");
                await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken).ConfigureAwait(false);
            }

            return true;
        }
        finally
        {
            this._waitsForConfirmedUpdate = false;
        }
    }

    private async Task<WorldDataMoveReportResult> RunWorldDataMoveAsync(LaunchProgressReporter? progress, CancellationToken cancellationToken)
    {
        this.ShowWorldDataMove(0, allGamesClosed: progress is not null);
        try
        {
            return await this.RunWorldDataMoveProgramAsync(progress, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            // At a start the games are still closed: LaunchDetailedUnlockedAsync ends it.
            Volatile.Write(ref this._worldDataMovePercent, progress is null ? -1 : 99);
        }
    }

    private void ShowWorldDataMove(double fraction, bool allGamesClosed)
    {
        this._worldDataMoveClosesAllGames = allGamesClosed;
        Volatile.Write(ref this._worldDataMovePercent, (int)(Math.Clamp(fraction, 0, 1) * 100));
    }

    private async Task<WorldDataMoveReportResult> RunWorldDataMoveProgramAsync(LaunchProgressReporter? progress, CancellationToken cancellationToken)
    {
        progress?.SetMove(0, WorldDataMoveTexts.Step(null, 0, 0));
        var lastReport = DateTime.UtcNow.Ticks;
        var reports = new WorldDataMoveProgress(report =>
        {
            Interlocked.Exchange(ref lastReport, DateTime.UtcNow.Ticks);
            this.ShowWorldDataMove(report.Fraction, allGamesClosed: progress is not null);
            progress?.SetMove(report.Fraction, WorldDataMoveTexts.Step(report.Step, report.Done, report.Total));
        });
        if (this.MoveWorldDataForTests is { } forTests)
        {
            return await forTests(reports, cancellationToken).ConfigureAwait(false);
        }

        var start = this.CreateServerTaskStart(this._bringsWorldDataBack ? "--move-world-data-back" : "--move-world-data");
        WorldDataMoveReportResult? result = null;
        using var log = new RollingLogWriter(this.LogDirectory, "world-data-move.log", 10L * 1024 * 1024, 30, 50L * 1024 * 1024);
        try
        {
            using var process = Process.Start(start) ?? throw new InvalidOperationException("The server program didn't start.");
            void Read(string? line)
            {
                if (line is null)
                {
                    return;
                }

                if (WorldDataMoveReport.Parse(line) is { } report)
                {
                    result = report.Result ?? result;
                    reports.Report(report);
                    if (report.Result is null)
                    {
                        return;
                    }
                }

                log.WriteLine(line);
            }

            process.OutputDataReceived += (_, e) => Read(e.Data);
            process.ErrorDataReceived += (_, e) => Read(e.Data);
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            try
            {
                var exited = process.WaitForExitAsync(cancellationToken);
                while (await Task.WhenAny(exited, Task.Delay(TimeSpan.FromSeconds(10), cancellationToken)).ConfigureAwait(false) != exited)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (DateTime.UtcNow - new DateTime(Interlocked.Read(ref lastReport), DateTimeKind.Utc) > WorldDataMoveSilenceLimit)
                    {
                        return new WorldDataMoveReportResult(false, "failed", $"No answer for {WorldDataMoveSilenceLimit.TotalMinutes} minutes.");
                    }
                }

                await exited.ConfigureAwait(false);
            }
            finally
            {
                if (!process.HasExited)
                {
                    // Its transactions end with it. The next try starts from the beginning.
                    process.Kill(entireProcessTree: true);
                    await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
                }
            }

            return result is { } last && last.Ok == (process.ExitCode == 0)
                ? last
                : new WorldDataMoveReportResult(false, "failed", $"The server program ended with {process.ExitCode} without a result.");
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            return new WorldDataMoveReportResult(false, "failed", ex.Message);
        }
    }

    // The server program with one task instead of a season. It ends when it's done.
    private ProcessStartInfo CreateServerTaskStart(params string[] task)
    {
        var serverDirectory = this.Full(options.ServerPath);
        var (program, arguments, bundledRuntimeDirectory) = ResolveServerInvocation(serverDirectory, options.ServerProgram, gameAddress: null);
        var start = new ProcessStartInfo(program, [.. arguments, .. task])
        {
            WorkingDirectory = serverDirectory,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        if (bundledRuntimeDirectory is not null)
        {
            start.Environment["DOTNET_ROOT"] = bundledRuntimeDirectory;
        }

        ApplyBundleExtractDirectory(start.Environment, this.SaveFullPath);
        foreach (var pair in BuildRealmProcessEnvironment(HnmoSeasonInstance.SeasonSix, this.SharedHostAdminUrl(), options.HostSetupToken, sharedHostDatabaseName: this.SharedDatabaseName()))
        {
            start.Environment[pair.Key] = pair.Value;
        }

        this.ApplyChildDatabaseEnvironment(start.Environment);
        if (!string.IsNullOrWhiteSpace(options.SettingsFilePath))
        {
            start.Environment[HostSettingsStore.EnvironmentVariableName] = options.SettingsFilePath;
        }

        return start;
    }

    /// <summary>Whether PostgreSQL can't take coins in a season and in the shared database at once. HNMO's own one always can.</summary>
    private async Task<bool> AreTwoStepCommitsOffAsync(CancellationToken cancellationToken)
    {
        if (this.MoveWorldDataForTests is not null)
        {
            return this.TwoStepCommitsAreOffForTests;
        }

        try
        {
            var value = await RunPsqlAsync(this.PostgresTool("psql"), options.DatabasePort, this.CurrentDatabasePassword(), "postgres", ["-v", "ON_ERROR_STOP=1", "-t", "-A", "-c", "SHOW max_prepared_transactions;"], cancellationToken).ConfigureAwait(false);
            return value.Trim() == "0";
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or System.ComponentModel.Win32Exception)
        {
            logger.LogWarning("Couldn't read PostgreSQL's max_prepared_transactions: {Reason}", ex.Message);
            return false;
        }
    }

    /// <summary>Reads the record of the move.</summary>
    /// <returns><c>null</c>, when the database couldn't be asked.</returns>
    private async Task<bool?> IsWorldDataMovedAsync(string sharedDatabase, CancellationToken cancellationToken)
    {
        if (this.IsWorldDataMovedForTests is { } forTests)
        {
            return await forTests(sharedDatabase, cancellationToken).ConfigureAwait(false);
        }

        try
        {
            var psql = this.PostgresTool("psql");
            Task<string> AskAsync(string database, string sql) =>
                RunPsqlAsync(psql, options.DatabasePort, this.CurrentDatabasePassword(), database, ["-v", "ON_ERROR_STOP=1", "-t", "-A", "-c", sql], cancellationToken);
            // psql puts no parameters into the text of "-c", so the name is compared here.
            var databases = await AskAsync("postgres", "SELECT datname FROM pg_database;").ConfigureAwait(false);
            if (!databases.Split('\n', StringSplitOptions.TrimEntries).Contains(sharedDatabase, StringComparer.Ordinal))
            {
                // The record may be in the copy of an interrupted restore; the server puts it back at its start.
                return await this.HasCopyOfInterruptedRestoreAsync(sharedDatabase, cancellationToken).ConfigureAwait(false) ? null : false;
            }

            if ((await AskAsync(sharedDatabase, "SELECT to_regclass('hnmo.hnmo_split_migration') IS NOT NULL;").ConfigureAwait(false)).Trim() != "t")
            {
                return false;
            }

            return (await AskAsync(sharedDatabase, "SELECT EXISTS (SELECT 1 FROM hnmo.hnmo_split_migration WHERE status = 'completed');").ConfigureAwait(false)).Trim() == "t";
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or System.ComponentModel.Win32Exception)
        {
            logger.LogWarning("Couldn't read whether the Season 6.3 data has its own database: {Reason}", ex.Message);
            return null;
        }
    }

    private sealed class WorldDataMoveProgress(Action<WorldDataMoveReport> report) : IProgress<WorldDataMoveReport>
    {
        public void Report(WorldDataMoveReport value) => report(value);
    }
}
