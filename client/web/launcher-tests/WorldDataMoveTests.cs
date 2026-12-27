// <copyright file="WorldDataMoveTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Launcher.Tests;

using System.Globalization;
using System.Text.Json;
using HNMO.Interfaces;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NUnit.Framework;

/// <summary>
/// The rules, the file and the texts of the move of the Season 6.3 data into its own database.
/// </summary>
[TestFixture]
public class WorldDataMoveTests
{
    /// <summary>Three tries per version, and a new version starts counting again.</summary>
    [Test]
    public void ThreeTriesPerVersion()
    {
        Assert.Multiple(() =>
        {
            Assert.That(WorldDataMoveState.ShallTry(null, "1.0.9"), Is.True);
            Assert.That(WorldDataMoveState.ShallTry(new("failed", 2, "1.0.9"), "1.0.9"), Is.True);
            Assert.That(WorldDataMoveState.ShallTry(new("failed", 3, "1.0.9"), "1.0.9"), Is.False);
            Assert.That(WorldDataMoveState.ShallTry(new("pending", 3, "1.0.9"), "1.0.9"), Is.False, "HNMO ended in each try.");
            Assert.That(WorldDataMoveState.ShallTry(new("failed", 3, "1.0.9"), "1.1.0"), Is.True);
            Assert.That(WorldDataMoveState.ShallTry(new("failed", 3, "1.0.9", WorldDataMoveTexts.MovedBack), "1.1.0"), Is.False, "The host brought the data back, so only the host moves it again.");
            Assert.That(WorldDataMoveState.ShallTry(new("done", 0, "1.0.9"), "1.0.9"), Is.True, "An old backup was restored afterwards.");
            Assert.That(new WorldDataMoveState("failed", 2, "1.0.9").GaveUp, Is.False);
            Assert.That(new WorldDataMoveState("failed", 3, "1.0.9").GaveUp, Is.True);
        });
    }

    /// <summary>The file keeps everything, and a damaged one counts as none.</summary>
    [Test]
    public void TheFileKeepsEverything()
    {
        var folder = Directory.CreateTempSubdirectory("hnmo-move-state").FullName;
        try
        {
            var state = new WorldDataMoveState("failed", 2, "1.0.9", "disk-full", "a detail", 900, 12, new DateTime(2026, 12, 22, 1, 2, 3, DateTimeKind.Utc));
            Assert.That(WorldDataMoveState.Read(folder), Is.Null);
            state.Write(folder);
            Assert.That(WorldDataMoveState.Read(folder), Is.EqualTo(state));
            File.WriteAllText(Path.Combine(folder, WorldDataMoveState.FileName), "{ damaged");
            Assert.That(WorldDataMoveState.Read(folder), Is.Null);
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    /// <summary>A program which holds the file for a moment doesn't stop HNMO; one which keeps it does, and the old state stays.</summary>
    [Test]
    public async Task ABusyFileIsWrittenALittleLaterAsync()
    {
        var folder = Directory.CreateTempSubdirectory("hnmo-move-state").FullName;
        try
        {
            // A folder in its place refuses the file on every system.
            var path = Path.Combine(folder, WorldDataMoveState.FileName);
            Directory.CreateDirectory(path);
            var state = new WorldDataMoveState("done", 0, "1.0.9");
            Assert.That(() => state.Write(folder), Throws.InstanceOf<IOException>().Or.InstanceOf<UnauthorizedAccessException>());

            var release = Task.Run(async () =>
            {
                await Task.Delay(500).ConfigureAwait(false);
                Directory.Delete(path);
            });
            state.Write(folder);
            await release.ConfigureAwait(false);
            Assert.That(WorldDataMoveState.Read(folder), Is.EqualTo(state));
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    /// <summary>Every reason has its own text in both languages, and only the last failure asks for "Try again".</summary>
    [Test]
    public void EveryReasonIsExplained()
    {
        string[] reasons = ["disk-full", "no-rights", WorldDataMoveTexts.FolderNoRights, "open-coin-transfers", "in-use", WorldDataMoveTexts.StateNotWritten, "no-prepared-transactions", "changed-twice", "shared-host-failed", "not-confirmed", "account-without-partner", "account-with-two-partners", "unknown-table", "failed"];
        var texts = reasons.Select(reason => WorldDataMoveTexts.Explain(new("failed", 1, "1", reason, "save/s6", 900, 12))).ToList();
        var again = WorldDataMoveTexts.Notice(new("failed", 1, "1", "in-use"));
        var gaveUp = WorldDataMoveTexts.Notice(new("failed", 3, "1", "in-use"));
        var folderDeniedWithName = WorldDataMoveTexts.Explain(new("failed", 1, "1", WorldDataMoveTexts.FolderNoRights, "save/s6"));
        var folderDeniedNoName = WorldDataMoveTexts.Explain(new("failed", 1, "1", WorldDataMoveTexts.FolderNoRights));
        var folderDeniedNotice = WorldDataMoveTexts.Notice(new("failed", 3, "1", WorldDataMoveTexts.FolderNoRights, "save/s6"));
        Assert.Multiple(() =>
        {
            Assert.That(texts.Select(t => t.En).Distinct().Count(), Is.EqualTo(reasons.Length));
            Assert.That(texts.Select(t => t.Vi).Distinct().Count(), Is.EqualTo(reasons.Length));
            Assert.That(texts[0].En, Does.Contain("900").And.Contain("12"));
            Assert.That(WorldDataMoveTexts.Explain(new("failed", 1, "1", "disk-full")).En, Is.EqualTo("The disk is full."));
            Assert.That(folderDeniedWithName.En, Is.EqualTo("HNMO may not write into this folder (save/s6)."));
            Assert.That(folderDeniedWithName.Vi, Is.EqualTo("HNMO không có quyền ghi vào thư mục này (save/s6)."));
            Assert.That(folderDeniedNoName.En, Is.EqualTo("HNMO may not write into this folder."));
            Assert.That(folderDeniedNoName.Vi, Is.EqualTo("HNMO không có quyền ghi vào thư mục này."));
            Assert.That(folderDeniedNotice.En, Does.Contain("HNMO may not write into this folder (save/s6).").And.Contain("Try again"));
            Assert.That(folderDeniedNotice.Vi, Does.Contain("HNMO không có quyền ghi vào thư mục này (save/s6).").And.Contain("Thử lại"));
            Assert.That(again.En, Does.Not.Contain("Try again").And.Contain("restart"));
            Assert.That(gaveUp.En, Does.Contain("Try again"));
            Assert.That(gaveUp.Vi, Does.Contain("Thử lại"));
        });
    }

    /// <summary>The lines are read as the server program writes them; other lines are left alone.</summary>
    [Test]
    public void TheLinesOfTheServerProgramAreRead()
    {
        var copying = WorldDataMoveReport.Parse("""HNMO-MOVE {"step":"copying","done":5,"total":10}""");
        var last = WorldDataMoveReport.Parse("""HNMO-MOVE {"step":"done","done":0,"total":0,"result":{"ok":false,"reason":"disk-full","detail":"x","neededMegabytes":900,"freeMegabytes":12}}""");
        Assert.Multiple(() =>
        {
            Assert.That(copying!.Fraction, Is.EqualTo(0.375).Within(0.001));
            Assert.That(copying.Result, Is.Null);
            Assert.That(last!.Result, Is.EqualTo(new WorldDataMoveReportResult(false, "disk-full", "x", 900, 12)));
            Assert.That(WorldDataMoveReport.Parse("info: something else"), Is.Null);
            Assert.That(WorldDataMoveReport.Parse("HNMO-MOVE not json"), Is.Null);
        });
    }

    /// <summary>The bar never goes back while the data is moved, and ends below the ports' step.</summary>
    [Test]
    public void TheBarMovesWithTheData()
    {
        using var output = new StringWriter();
        using var progress = new LaunchProgressReporter(output, interactive: false);
        progress.Begin(false);
        progress.ExpectMove();
        progress.SetPhase(LaunchPhase.StartingServer, "Setting up the shared host");
        var before = progress.Snapshot().Percent;
        progress.SetMove(0, "preparing");
        var start = progress.Snapshot().Percent;
        progress.SetMove(0.5, "copying");
        var half = progress.Snapshot().Percent;
        progress.SetMove(0.2, "copying");
        var back = progress.Snapshot().Percent;
        progress.SetMove(1, "finishing");
        var end = progress.Snapshot().Percent;
        progress.SetPhase(LaunchPhase.WaitingPorts, "ports");
        var ports = progress.Snapshot().Percent;
        Assert.Multiple(() =>
        {
            Assert.That(before, Is.LessThanOrEqualTo(LaunchProgress.MoveFloor));
            Assert.That(start, Is.EqualTo(LaunchProgress.MoveFloor));
            Assert.That(half, Is.InRange(60, 70));
            Assert.That(back, Is.EqualTo(half));
            Assert.That(end, Is.EqualTo(94));
            Assert.That(ports, Is.GreaterThanOrEqualTo(95));
        });
    }

    /// <summary>
    /// Verifies <see cref="WorldDataMoveTexts.Pick"/> resolves English and Vietnamese cleanly from both
    /// <see cref="CultureInfo.CurrentUICulture"/> and Unix <c>LC_ALL</c>/<c>LANG</c> when running with invariant globalization.
    /// </summary>
    [Test]
    [NonParallelizable]
    public void WorldDataMoveTextsResolveCultureAndLocaleFallback()
    {
        var originalUiCulture = CultureInfo.CurrentUICulture;
        var originalLcAll = Environment.GetEnvironmentVariable("LC_ALL");
        var originalLang = Environment.GetEnvironmentVariable("LANG");
        try
        {
            Environment.SetEnvironmentVariable("LC_ALL", null);
            Environment.SetEnvironmentVariable("LANG", null);
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-US");
            Assert.That(WorldDataMoveTexts.IsVietnamese(), Is.False);
            Assert.That(WorldDataMoveTexts.Pick(WorldDataMoveTexts.DeferredUntilSeasonSixStarts), Is.EqualTo(WorldDataMoveTexts.DeferredUntilSeasonSixStarts.En));

            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi-VN");
            Assert.That(WorldDataMoveTexts.IsVietnamese(), Is.True);
            Assert.That(WorldDataMoveTexts.Pick(WorldDataMoveTexts.DeferredUntilSeasonSixStarts), Is.EqualTo(WorldDataMoveTexts.DeferredUntilSeasonSixStarts.Vi));

            // Packaged launcher runs with InvariantGlobalization (CurrentUICulture.Name == ""), falling back to LC_ALL/LANG.
            CultureInfo.CurrentUICulture = CultureInfo.InvariantCulture;
            Environment.SetEnvironmentVariable("LANG", "vi_VN.UTF-8");
            Assert.That(WorldDataMoveTexts.IsVietnamese(), Is.True);
            Assert.That(WorldDataMoveTexts.Pick(WorldDataMoveTexts.AlreadyMoved), Is.EqualTo(WorldDataMoveTexts.AlreadyMoved.Vi));

            Environment.SetEnvironmentVariable("LC_ALL", "en_US.UTF-8");
            Assert.That(WorldDataMoveTexts.IsVietnamese(), Is.False);
            Assert.That(WorldDataMoveTexts.Pick(WorldDataMoveTexts.StartingMove), Is.EqualTo(WorldDataMoveTexts.StartingMove.En));
        }
        finally
        {
            CultureInfo.CurrentUICulture = originalUiCulture;
            Environment.SetEnvironmentVariable("LC_ALL", originalLcAll);
            Environment.SetEnvironmentVariable("LANG", originalLang);
        }
    }

    /// <summary>
    /// Verifies all Season 6.3 data-move startup notices are localized in English and Vietnamese
    /// and emitted to both <see cref="Console.Out"/> and <see cref="ILogger"/>.
    /// </summary>
    [Test]
    [NonParallelizable]
    public async Task StartupDataMoveNoticesAreLocalizedAndEmittedToBothConsoleAndLoggerAsync()
    {
        var originalUiCulture = CultureInfo.CurrentUICulture;
        var originalLcAll = Environment.GetEnvironmentVariable("LC_ALL");
        var originalLang = Environment.GetEnvironmentVariable("LANG");
        var originalOut = Console.Out;
        var root = Directory.CreateTempSubdirectory("hnmo-move-notices-");
        try
        {
            var cases = new[]
            {
                ("en-US", (string?)null, (string?)null, false),
                ("vi-VN", (string?)null, (string?)null, true),
                (string.Empty, (string?)null, "vi_VN.UTF-8", true),
            };

            for (var i = 0; i < cases.Length; i++)
            {
                var (uiCulture, lcAll, lang, expectVi) = cases[i];
                CultureInfo.CurrentUICulture = string.IsNullOrEmpty(uiCulture)
                    ? CultureInfo.InvariantCulture
                    : CultureInfo.GetCultureInfo(uiCulture);
                Environment.SetEnvironmentVariable("LC_ALL", lcAll);
                Environment.SetEnvironmentVariable("LANG", lang);

                var caseRoot = Path.Combine(root.FullName, $"case-{i}");
                var webDir = Path.Combine(caseRoot, "web");
                var saveDir = Path.Combine(caseRoot, "save");
                var settingsPath = Path.Combine(saveDir, "hnmo-settings.json");
                Directory.CreateDirectory(webDir);
                Directory.CreateDirectory(saveDir);
                HostSettingsStore.Save(settingsPath, new HostSettings());

                var consoleOut = new StringWriter();
                Console.SetOut(consoleOut);
                var logger = new CapturingLogger<GameLauncher>();
                var options = new LauncherOptions
                {
                    Enabled = true,
                    SavePath = saveDir,
                    ServerPath = Path.Combine(caseRoot, "server"),
                    SettingsFilePath = settingsPath,
                    MovesWorldData = true,
                };
                var launcher = new GameLauncher(options, webDir, new NoopLifetime(), logger)
                {
                    IsUpdateConfirmedForTests = () => true,
                    IsWorldDataMovedForTests = (_, _) => Task.FromResult<bool?>(false),
                    DoesDatabaseHaveLegacyWorldForTests = (_, _) => Task.FromResult(true),
                    MoveWorldDataForTests = (_, _) => Task.FromResult(new WorldDataMoveReportResult(true, "ok")),
                };
                using var progress = new LaunchProgressReporter(TextWriter.Null, interactive: false);

                // 1. Season 6.3 off -> deferred move notice (previously EN-only & log-only).
                Assert.That(await launcher.MoveWorldDataAtStartUnlockedAsync(seasonSixStarts: false, progress, CancellationToken.None).ConfigureAwait(false), Is.True);
                var expectedDeferred = expectVi ? WorldDataMoveTexts.DeferredUntilSeasonSixStarts.Vi : WorldDataMoveTexts.DeferredUntilSeasonSixStarts.En;
                var unexpectedDeferred = expectVi ? WorldDataMoveTexts.DeferredUntilSeasonSixStarts.En : WorldDataMoveTexts.DeferredUntilSeasonSixStarts.Vi;
                AssertConsoleAndLoggerContain(consoleOut, logger, expectedDeferred, unexpectedDeferred);

                // 2. Starting move notice (previously EN-only & Console-only).
                ClearCaptured(consoleOut, logger);
                Assert.That(await launcher.MoveWorldDataAtStartUnlockedAsync(seasonSixStarts: true, progress, CancellationToken.None).ConfigureAwait(false), Is.True);
                var expectedStart = expectVi ? WorldDataMoveTexts.StartingMove.Vi : WorldDataMoveTexts.StartingMove.En;
                var unexpectedStart = expectVi ? WorldDataMoveTexts.StartingMove.En : WorldDataMoveTexts.StartingMove.Vi;
                AssertConsoleAndLoggerContain(consoleOut, logger, expectedStart, unexpectedStart);

                // 3. Already moved at startup -> adopts split mode (previously EN-only & log-only).
                ClearCaptured(consoleOut, logger);
                launcher.IsWorldDataMovedForTests = (_, _) => Task.FromResult<bool?>(true);
                Assert.That(await launcher.TryAdoptAlreadyMovedModeAtStartUnlockedAsync(standalone: false, CancellationToken.None).ConfigureAwait(false), Is.True);
                var expectedAlreadyMoved = expectVi ? WorldDataMoveTexts.AlreadyMoved.Vi : WorldDataMoveTexts.AlreadyMoved.En;
                var unexpectedAlreadyMoved = expectVi ? WorldDataMoveTexts.AlreadyMoved.En : WorldDataMoveTexts.AlreadyMoved.Vi;
                AssertConsoleAndLoggerContain(consoleOut, logger, expectedAlreadyMoved, unexpectedAlreadyMoved, expectedLevel: LogLevel.Warning);

                // 4. Return to old mode failure notice -> localized EN/VI on both Console and ILogger (previously logged EN-only and printed both).
                ClearCaptured(consoleOut, logger);
                var failure = new WorldDataMoveReportResult(false, "disk-full", "space-check", 900, 12);
                await launcher.ReturnToOldModeUnlockedAsync(failure, CancellationToken.None).ConfigureAwait(false);
                var expectedFailurePair = WorldDataMoveTexts.Notice(new WorldDataMoveState(WorldDataMoveState.Failed, 1, null, failure.Reason, failure.Detail, failure.NeededMegabytes, failure.FreeMegabytes));
                var expectedFailure = expectVi ? expectedFailurePair.Vi : expectedFailurePair.En;
                var unexpectedFailure = expectVi ? expectedFailurePair.En : expectedFailurePair.Vi;
                AssertConsoleAndLoggerContain(consoleOut, logger, expectedFailure, unexpectedFailure, expectedLevel: LogLevel.Warning);
            }
        }
        finally
        {
            Console.SetOut(originalOut);
            CultureInfo.CurrentUICulture = originalUiCulture;
            Environment.SetEnvironmentVariable("LC_ALL", originalLcAll);
            Environment.SetEnvironmentVariable("LANG", originalLang);
            if (root.Exists)
            {
                root.Delete(recursive: true);
            }
        }
    }

    private static void ClearCaptured(StringWriter consoleOut, CapturingLogger<GameLauncher> logger)
    {
        consoleOut.GetStringBuilder().Clear();
        logger.Entries.Clear();
    }

    private static void AssertConsoleAndLoggerContain(
        StringWriter consoleOut,
        CapturingLogger<GameLauncher> logger,
        string expectedText,
        string unexpectedOtherLanguageText,
        LogLevel expectedLevel = LogLevel.Information)
    {
        var consoleText = consoleOut.ToString();
        Assert.That(consoleText, Does.Contain(expectedText));
        Assert.That(consoleText, Does.Not.Contain(unexpectedOtherLanguageText));
        Assert.That(
            logger.Entries.Any(e => e.Level == expectedLevel && e.EventId.Id == LauncherConsoleLoggerProvider.ProgressEvent.Id && e.Message.Contains(expectedText, StringComparison.Ordinal)),
            Is.True,
            $"Expected {expectedLevel} ProgressEvent log entry containing: {expectedText}");
        Assert.That(
            logger.Entries.Any(e => e.Message.Contains(unexpectedOtherLanguageText, StringComparison.Ordinal)),
            Is.False,
            $"Did not expect log entry in the other language: {unexpectedOtherLanguageText}");
    }

    private sealed class NoopLifetime : IHostApplicationLifetime
    {
        public CancellationToken ApplicationStarted => CancellationToken.None;

        public CancellationToken ApplicationStopping => CancellationToken.None;

        public CancellationToken ApplicationStopped => CancellationToken.None;

        public void StopApplication()
        {
        }
    }

    private sealed class CapturingLogger<T> : ILogger<T>
    {
        public List<(LogLevel Level, EventId EventId, string Message)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
            => this.Entries.Add((logLevel, eventId, formatter(state, exception)));
    }
}
