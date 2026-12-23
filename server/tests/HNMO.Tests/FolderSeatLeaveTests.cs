// <copyright file="FolderSeatLeaveTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using System.Text.Json.Nodes;
using HNMO.GameLogic;
using NUnit.Framework;

/// <summary>
/// A folder which stops completely gives its seat back at once, so that another HNMO folder of the computer can start
/// without waiting; as long as one of its seasons may still run, the seat stays.
/// </summary>
[TestFixture]
[NonParallelizable]
public class FolderSeatLeaveTests
{
    private const string First = "aaaaaaaaaaaaaaaa";
    private const string Second = "bbbbbbbbbbbbbbbb";

    private DirectoryInfo _dir = null!;
    private DateTime _now;

    /// <summary>A fresh directory and clock.</summary>
    [SetUp]
    public void SetUp()
    {
        this._dir = Directory.CreateTempSubdirectory("hnmo-seat-leave-");
        this._now = new DateTime(2026, 12, 23, 1, 0, 0, DateTimeKind.Utc);
    }

    /// <summary>Removes it.</summary>
    [TearDown]
    public void TearDown()
    {
        FolderSeat.Reset();
        this._dir.Delete(recursive: true);
    }

    /// <summary>The next folder gets the seat at once after a clean stop.</summary>
    [Test]
    public void ACleanStopFreesTheSeatAtOnce()
    {
        var stopping = this.Program(First, "s6");
        var starting = this.Program(Second, "s6");
        Assert.That(stopping.Refresh(1).HasSeat, Is.True);
        Assert.That(starting.Refresh(1).HasSeat, Is.False);

        stopping.Leave();

        Assert.That(File.Exists(stopping.OwnFile), Is.False);
        Assert.That(starting.Refresh(1).HasSeat, Is.True);
    }

    /// <summary>While one of the four seasons runs, the folder keeps its seat; the last one gives it back.</summary>
    [Test]
    public void TheSeatStaysUntilTheLastSeasonStops()
    {
        var seasons = new[] { "s6", "s9", "arena", "classic" }.Select(s => this.Program(First, s)).ToList();
        var waiting = this.Program(Second, "s6");
        foreach (var season in seasons)
        {
            season.Refresh(1);
        }

        foreach (var season in seasons)
        {
            Assert.That(waiting.Refresh(1).HasSeat, Is.False);
            season.Leave();
        }

        Assert.That(waiting.Refresh(1).HasSeat, Is.True);
    }

    /// <summary>A season which crashed doesn't say goodbye: its last heartbeat holds the seat for the usual time, not longer.</summary>
    [Test]
    public void ACrashedSeasonHoldsTheSeatForItsOwnExpiryOnly()
    {
        var crashed = this.Program(First, "s9");
        var stopping = this.Program(First, "s6");
        var waiting = this.Program(Second, "s6");
        crashed.Refresh(1);
        this._now += TimeSpan.FromSeconds(60);
        stopping.Refresh(1);
        stopping.Leave();

        Assert.That(waiting.Refresh(1).HasSeat, Is.False, "the season may still run");
        this._now += TimeSpan.FromSeconds(59);
        Assert.That(waiting.Refresh(1).HasSeat, Is.False);
        this._now += TimeSpan.FromSeconds(1);
        Assert.That(waiting.Refresh(1).HasSeat, Is.True);
    }

    /// <summary>A program of an earlier version isn't in the list, so its seat isn't given away; it ends by the expiry.</summary>
    /// <param name="hasSteadyClock">Whether that version wrote the steady clock.</param>
    [Test]
    public void ASeatFileOfAnEarlierVersionIsKept([Values] bool hasSteadyClock)
    {
        var stopping = this.Program(First, "s6");
        stopping.Refresh(1);
        var file = JsonNode.Parse(File.ReadAllText(stopping.OwnFile))!.AsObject();
        file.Remove("programs");
        if (!hasSteadyClock)
        {
            file.Remove("tick");
        }

        File.WriteAllText(stopping.OwnFile, file.ToJsonString());
        stopping.Leave();
        Assert.That(File.Exists(stopping.OwnFile), Is.True, "nothing says that this program was the only one");

        stopping.Refresh(1);
        stopping.Leave();
        Assert.That(this.Program(Second, "s6").Refresh(1).HasSeat, Is.False);
        this._now += FolderSeats.Expiry;
        Assert.That(this.Program(Second, "s6").Refresh(1).HasSeat, Is.True);
    }

    /// <summary>Stopping a folder which only waits doesn't touch the folder which has the seat.</summary>
    [Test]
    public void AWaitingFolderWhichStopsChangesNothingForTheOthers()
    {
        var holder = this.Program(First, "s6");
        var waiting = this.Program(Second, "s6");
        holder.Refresh(1);
        waiting.Refresh(1);

        waiting.Leave();

        Assert.That(File.Exists(waiting.OwnFile), Is.False);
        Assert.That(holder.Refresh(1).HasSeat, Is.True);
        Assert.That(this.Program(Second, "s6").Refresh(1).HasSeat, Is.False);
    }

    private FolderSeats Program(string folder, string season)
        => new(this._dir.FullName, "machine1", folder, "/srv/" + folder[..1], () => this._now, this._now, program: season);
}
