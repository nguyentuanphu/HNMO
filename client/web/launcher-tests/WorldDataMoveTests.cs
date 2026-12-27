// <copyright file="WorldDataMoveTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Launcher.Tests;

using System.Text.Json;
using HNMO.Interfaces;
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
}
