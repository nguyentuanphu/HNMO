// <copyright file="FolderSeatClockTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using System.Text.Json.Nodes;
using HNMO.GameLogic;
using NUnit.Framework;

/// <summary>
/// The folder seats when the computer's clock is set back or forward (a person, a time sync, a virtual machine waking
/// up). The wall clock and the steady clock are two separate fakes: <see cref="Wait"/> moves both, a jump moves only the
/// wall clock. Plus the behaviour of three open points the owner decides (their tests describe what happens today).
/// </summary>
[TestFixture]
[NonParallelizable]
public class FolderSeatClockTests
{
    private DirectoryInfo _dir = null!;
    private string _seatDir = string.Empty;
    private DateTime _wall;
    private long _tick;

    /// <summary>A fresh directory and clocks.</summary>
    [SetUp]
    public void SetUp()
    {
        this._dir = Directory.CreateTempSubdirectory("hnmo-seat-clock-");
        this._seatDir = Path.Combine(this._dir.FullName, "seats");
        this._wall = new DateTime(2026, 11, 28, 1, 0, 0, DateTimeKind.Utc);
        this._tick = 1_000_000;
    }

    /// <summary>Removes it.</summary>
    [TearDown]
    public void TearDown() => this._dir.Delete(recursive: true);

    /// <summary>The clock set back by more than the expiry: the folder running longest keeps its seat, whoever beats first.</summary>
    /// <param name="olderBeatsFirst">Whether the older folder beats first after the jump.</param>
    [TestCase(true)]
    [TestCase(false)]
    public void AClockSetBackByMoreThanTheExpiryDoesNotChangeTheHolder(bool olderBeatsFirst)
    {
        var older = this.Seats("aaaaaaaaaaaaaaaa", "/srv/A", this._wall.AddHours(-3));
        var younger = this.Seats("bbbbbbbbbbbbbbbb", "/srv/B", this._wall.AddHours(-1));
        Assert.That(older.Refresh(1).HasSeat, Is.True);
        Assert.That(younger.Refresh(1).HasSeat, Is.False);
        this.Wait(TimeSpan.FromSeconds(30));
        Assert.That(older.Refresh(1).HasSeat, Is.True);
        Assert.That(younger.Refresh(1).HasSeat, Is.False);

        this.Jump(TimeSpan.FromMinutes(-10));
        this.Wait(TimeSpan.FromSeconds(30));
        var first = olderBeatsFirst ? older : younger;
        var second = olderBeatsFirst ? younger : older;
        Assert.That(older.Refresh(1).HasSeat || younger.Refresh(1).HasSeat, Is.True);
        var firstResult = first.Refresh(1);
        var secondResult = second.Refresh(1);
        Assert.That(older.Refresh(1).HasSeat, Is.True, "the older folder still holds the seat");
        Assert.That(younger.Refresh(1).HasSeat, Is.False, "the younger folder still waits");
        Assert.That(firstResult.HasSeat == (first == older) && secondResult.HasSeat == (second == older), Is.True, "and neither saw a free seat meanwhile");
    }

    /// <summary>The younger folder, first to beat after the clock went back, must not see the older folder's seat as free.</summary>
    [Test]
    public void AFolderWaitingIsNotGivenTheSeatByAClockSetBack()
    {
        var older = this.Seats("aaaaaaaaaaaaaaaa", "/srv/A", this._wall.AddHours(-3));
        var younger = this.Seats("bbbbbbbbbbbbbbbb", "/srv/B", this._wall.AddHours(-1));
        older.Refresh(1);
        younger.Refresh(1);
        this.Jump(TimeSpan.FromMinutes(-10));
        this.Wait(TimeSpan.FromSeconds(30));

        Assert.That(younger.Refresh(1).HasSeat, Is.False, "A is running; its file is in the future of the clock, not dead");
        Assert.That(File.Exists(older.OwnFile), Is.True, "and its seat file is not removed");
    }

    /// <summary>The clock set forward by more than the expiry while both run: the older folder keeps its seat.</summary>
    /// <param name="olderBeatsFirst">Whether the older folder beats first after the jump.</param>
    [TestCase(true)]
    [TestCase(false)]
    public void AClockSetForwardWhileBothRunDoesNotChangeTheHolder(bool olderBeatsFirst)
    {
        var older = this.Seats("aaaaaaaaaaaaaaaa", "/srv/A", this._wall.AddHours(-3));
        var younger = this.Seats("bbbbbbbbbbbbbbbb", "/srv/B", this._wall.AddHours(-1));
        older.Refresh(1);
        younger.Refresh(1);

        this.Jump(TimeSpan.FromDays(1));
        this.Wait(TimeSpan.FromSeconds(30));
        var first = olderBeatsFirst ? older : younger;
        var second = olderBeatsFirst ? younger : older;
        first.Refresh(1);
        second.Refresh(1);
        Assert.That(older.Refresh(1).HasSeat, Is.True, "the older folder keeps its seat");
        Assert.That(younger.Refresh(1).HasSeat, Is.False, "the younger folder still waits");
        Assert.That(SinceOf(older), Is.EqualTo(this._wall.AddDays(-1).AddHours(-3).AddSeconds(0)).Within(TimeSpan.FromDays(2)), "the start is kept (not moved to now)");
    }

    /// <summary>A holder which died keeps its seat for the expiry in steady time, whatever the wall clock does: never longer.</summary>
    /// <param name="jumpMinutes">The jump of the wall clock after the holder's last beat.</param>
    [TestCase(0)]
    [TestCase(-600)]
    [TestCase(-60 * 24 * 365)]
    [TestCase(60 * 24 * 365)]
    public void ADeadHolderIsFreedAfterTheExpiryWhateverTheClockDoes(int jumpMinutes)
    {
        var holder = this.Seats("aaaaaaaaaaaaaaaa", "/srv/A", this._wall.AddHours(-3));
        var waiting = this.Seats("bbbbbbbbbbbbbbbb", "/srv/B", this._wall.AddHours(-1));
        holder.Refresh(1);
        Assert.That(waiting.Refresh(1).HasSeat, Is.False);

        this.Jump(TimeSpan.FromMinutes(jumpMinutes));
        this.Wait(TimeSpan.FromSeconds(60));
        Assert.That(waiting.Refresh(1).HasSeat, Is.False, "the holder beat 60 seconds ago");
        this.Wait(TimeSpan.FromSeconds(70));
        Assert.That(waiting.Refresh(1).HasSeat, Is.True, "130 seconds without a beat: the seat is free");
        Assert.That(File.Exists(holder.OwnFile), Is.False, "and the dead seat file is removed");
    }

    /// <summary>A holder which keeps beating through a jump back is never taken for dead (its newest beat is in the future).</summary>
    [Test]
    public void ABeatingHolderStaysAliveThroughSeveralBackwardJumps()
    {
        var holder = this.Seats("aaaaaaaaaaaaaaaa", "/srv/A", this._wall.AddHours(-3));
        var waiting = this.Seats("bbbbbbbbbbbbbbbb", "/srv/B", this._wall.AddHours(-1));
        for (var i = 0; i < 4; i++)
        {
            this.Jump(TimeSpan.FromMinutes(-5));
            this.Wait(TimeSpan.FromSeconds(30));
            Assert.That(holder.Refresh(1).HasSeat, Is.True, $"round {i}");
            Assert.That(waiting.Refresh(1).HasSeat, Is.False, $"round {i}");
        }
    }

    /// <summary>
    /// Open point 1 (described, not changed): the switch Off/On is each folder's own. A folder which sees the limit
    /// switched off releases its seat and, switched on again, lines up by its process start; another folder which still sees
    /// it on keeps beating. So the folders can disagree until their next beats.
    /// </summary>
    [Test]
    public void SwitchOffAndOnIsPerFolderAndReleasedFolderLinesUpByItsStartAgain()
    {
        var older = this.Seats("aaaaaaaaaaaaaaaa", "/srv/A", this._wall.AddHours(-3));
        var younger = this.Seats("bbbbbbbbbbbbbbbb", "/srv/B", this._wall.AddHours(-1));
        older.Refresh(1);
        Assert.That(younger.Refresh(1).HasSeat, Is.False);

        older.Release();
        this.Wait(TimeSpan.FromSeconds(30));
        Assert.That(younger.Refresh(1).HasSeat, Is.True, "B still sees the limit on and takes the free seat");
        older.Refresh(1);
        Assert.That(older.Refresh(1).HasSeat, Is.True, "A back on: older start, so the seat goes back to A");
        Assert.That(younger.Refresh(1).HasSeat, Is.False, "and B waits again");
    }

    /// <summary>
    /// Open point 2 (described, not changed): Release removes the folder's one shared seat file, though another program of
    /// the same folder may still run; that program's next beat writes it again (up to one heartbeat without a seat file).
    /// </summary>
    [Test]
    public void ReleaseRemovesTheFoldersSharedSeatFileUntilTheOtherProgramBeats()
    {
        var seasonNine = this.Seats("aaaaaaaaaaaaaaaa", "/srv/A", this._wall.AddMinutes(-5));
        var seasonSix = this.Seats("aaaaaaaaaaaaaaaa", "/srv/A", this._wall.AddMinutes(-30));
        var other = this.Seats("bbbbbbbbbbbbbbbb", "/srv/B", this._wall.AddMinutes(-20));
        seasonSix.Refresh(1);
        seasonNine.Refresh(1);

        seasonNine.Release();
        Assert.That(File.Exists(seasonSix.OwnFile), Is.False, "one program's release removed the file both share");
        Assert.That(other.Refresh(1).HasSeat, Is.True, "so B sees a free seat meanwhile");
        Assert.That(seasonSix.Refresh(1).HasSeat, Is.True, "the other program's next beat: A is older and takes it back");
        Assert.That(File.Exists(seasonSix.OwnFile), Is.True);
        Assert.That(other.Refresh(1).HasSeat, Is.False);
    }

    /// <summary>
    /// Open point 3 (described): when the computer's lock can't be had within its wait, Refresh goes on without it (fail
    /// open). Two programs doing so both write their own file: with different folders no file is lost, with one folder the
    /// last rename wins. The lock is not part of what is written, only of what is read first.
    /// </summary>
    [Test]
    public void WithoutTheLockTheSeatsStillWorkForDifferentFolders()
    {
        var a = this.Seats("aaaaaaaaaaaaaaaa", "/srv/A", this._wall.AddHours(-3));
        var b = this.Seats("bbbbbbbbbbbbbbbb", "/srv/B", this._wall.AddHours(-1));
        Directory.CreateDirectory(this._seatDir);
        using var held = new FileStream(SharedStateLock(a), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);

        var timer = System.Diagnostics.Stopwatch.StartNew();
        var resultA = a.Refresh(1);
        var resultB = b.Refresh(1);
        timer.Stop();
        Assert.That(resultA.HasSeat, Is.True, "the older folder: seat, though the lock was held by someone else");
        Assert.That(resultB.HasSeat, Is.False);
        Assert.That(Directory.GetFiles(this._seatDir, "*.seat"), Has.Length.EqualTo(2), "each folder wrote its own file");
        TestContext.Out.WriteLine($"two refreshes with the lock held elsewhere: {timer.ElapsedMilliseconds} ms");
    }

    private static string SharedStateLock(FolderSeats seats)
        => HNMO.Interfaces.SharedStateFile.LockFileOf(seats.LockFile);

    private static DateTime SinceOf(FolderSeats seats)
        => JsonNode.Parse(File.ReadAllText(seats.OwnFile))!["since"]!.GetValue<DateTime>();

    private void Wait(TimeSpan time)
    {
        this._wall += time;
        this._tick += (long)time.TotalMilliseconds;
    }

    private void Jump(TimeSpan time) => this._wall += time;

    private FolderSeats Seats(string folderCode, string path, DateTime started)
        => new(this._seatDir, "machine1", folderCode, path, () => this._wall, started, () => this._tick);
}
