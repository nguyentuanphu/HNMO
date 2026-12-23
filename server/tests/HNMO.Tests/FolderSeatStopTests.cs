// <copyright file="FolderSeatStopTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using System.Threading;
using Moq;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.Login;
using HNMO.Interfaces;
using HNMO.Persistence;

/// <summary>
/// A folder which stops cleanly gives its seat up at once, and never while it may still have a player: two folders never
/// hold the one seat together. A login refused for the seat says so instead of "the server is full".
/// </summary>
[TestFixture]
[NonParallelizable]
public class FolderSeatStopTests
{
    private const string A = "aaaaaaaaaaaaaaaa";
    private const string B = "bbbbbbbbbbbbbbbb";
    private const string C = "cccccccccccccccc";

    private DirectoryInfo _dir = null!;
    private string? _previousHub;
    private string? _previousState;
    private DateTime _wall;
    private long _tick;

    /// <summary>A fresh directory, clocks and limit.</summary>
    [SetUp]
    public void SetUp()
    {
        this._dir = Directory.CreateTempSubdirectory("hnmo-seat-stop-");
        this._previousHub = Environment.GetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName);
        Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, "https://hub.example");
        this._previousState = DeveloperHub.StateFile;
        DeveloperHub.StateFile = null;
        DeveloperHub.ResetMemoryState();
        FolderSeat.Reset();
        LicensedPlayerLimit.Reset();
        LicensedPlayerLimit.ResetVerification();
        this._wall = new DateTime(2026, 12, 23, 1, 0, 0, DateTimeKind.Utc);
        this._tick = 1_000_000;
    }

    /// <summary>Puts everything back.</summary>
    [TearDown]
    public void TearDown()
    {
        FolderSeat.Reset();
        LicensedPlayerLimit.Reset();
        LicensedPlayerLimit.ResetVerification();
        DeveloperHub.StateFile = this._previousState;
        DeveloperHub.ResetMemoryState();
        Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, this._previousHub);
        this._dir.Delete(recursive: true);
    }

    /// <summary>A folder started right after another one stopped cleanly gets the seat with its first beat.</summary>
    [Test]
    public void ACleanStopFreesTheSeatAtOnce()
    {
        var a = this.Seats(A, this._wall.AddHours(-1));
        Assert.That(a.Refresh(1).HasSeat, Is.True);
        this.Wait(5);
        a.ReleaseAtStop();
        Assert.That(File.Exists(a.OwnFile), Is.False);
        Assert.That(this.Seats(B, this._wall).Refresh(1).HasSeat, Is.True);
    }

    /// <summary>A program which only died frees nothing before the expiry.</summary>
    [Test]
    public void ACrashStillTakesTheExpiry()
    {
        this.Seats(A, this._wall.AddHours(-1)).Refresh(1);
        var b = this.Seats(B, this._wall);
        this.Wait(110);
        Assert.That(b.Refresh(1).HasSeat, Is.False);
        this.Wait(11);
        Assert.That(b.Refresh(1).HasSeat, Is.True);
    }

    /// <summary>The folder's other season still runs: the seat stays until that one stops too.</summary>
    [Test]
    public void TheSeatStaysWhileAnotherProgramOfTheFolderRuns()
    {
        var seasonSix = this.Seats(A, this._wall.AddMinutes(-30));
        var seasonNine = this.Seats(A, this._wall.AddMinutes(-5));
        var b = this.Seats(B, this._wall.AddMinutes(-40));
        seasonSix.Refresh(1);
        seasonNine.Refresh(1);

        seasonSix.ReleaseAtStop();
        Assert.That(File.Exists(seasonNine.OwnFile), Is.True);
        this.Wait(1);
        Assert.That(this.Seats(C, this._wall).Refresh(1).HasSeat, Is.False);
        Assert.That(seasonNine.Refresh(1).HasSeat, Is.True);
        File.Delete(Path.Combine(this._dir.FullName, "seats", $"machine1.{C}.seat"));

        seasonNine.ReleaseAtStop();
        Assert.That(b.Refresh(1).HasSeat, Is.True);
    }

    /// <summary>A program of an earlier version, which doesn't name itself in the file, counts as running too.</summary>
    [Test]
    public void AProgramOfAnEarlierVersionKeepsTheSeat()
    {
        var a = this.Seats(A, this._wall.AddMinutes(-30));
        a.Refresh(1);
        this.WriteAsEarlierVersion(a, this._wall.AddMinutes(-30));
        a.ReleaseAtStop();
        Assert.That(File.Exists(a.OwnFile), Is.True, "rewritten by another program");
        a.Refresh(1);
        a.ReleaseAtStop();
        Assert.That(File.Exists(a.OwnFile), Is.True, "that program beat within the expiry");
        this.Wait(121);
        a.Refresh(1);
        a.ReleaseAtStop();
        Assert.That(File.Exists(a.OwnFile), Is.False);
    }

    /// <summary>
    /// The seat was given up and another folder has it: a program which started before that, but asks only now, waits
    /// behind it, whatever its start and whatever the clock says.
    /// </summary>
    /// <param name="folder">The folder of the late program.</param>
    /// <param name="clockJumpHours">How far the clock is set before it asks.</param>
    [TestCase(A, 0)]
    [TestCase(C, 0)]
    [TestCase(A, -24)]
    [TestCase(A, 24)]
    public void AProgramWhichAsksLateDoesNotTakeTheSeatFromItsNewHolder(string folder, int clockJumpHours)
    {
        var a = this.Seats(A, this._wall.AddMinutes(-30));
        var late = this.Seats(folder, this._wall.AddMinutes(-20));
        var later = this.Seats(folder, this._wall.AddMinutes(-25));
        a.Refresh(1);
        a.ReleaseAtStop();
        var b = this.Seats(B, this._wall);
        Assert.That(b.Refresh(1).HasSeat, Is.True);
        this.Wait(5);
        this._wall = this._wall.AddHours(clockJumpHours);

        Assert.That(late.Refresh(1).HasSeat, Is.False);
        Assert.That(late.Refresh(1).HasSeat, Is.False, "nor with its second beat");
        Assert.That(later.Refresh(1).HasSeat, Is.False, "nor its folder's next program");
        Assert.That(b.Refresh(1).HasSeat, Is.True);
        Assert.That(late.Refresh(1).HasSeat, Is.False);
    }

    /// <summary>A folder which waits already is the next one, before one which starts after the stop.</summary>
    [Test]
    public void TheFolderWhichWaitsIsNext()
    {
        var a = this.Seats(A, this._wall.AddHours(-3));
        var b = this.Seats(B, this._wall.AddHours(-1));
        a.Refresh(1);
        b.Refresh(1);
        a.ReleaseAtStop();
        this.Wait(1);
        Assert.That(this.Seats(C, this._wall).Refresh(1).HasSeat, Is.False);
        Assert.That(b.Refresh(1).HasSeat, Is.True);
    }

    /// <summary>A restart keeps the folder's seat, and the stop after it frees it.</summary>
    [Test]
    public void ARestartKeepsTheSeat()
    {
        var before = this.Seats(A, this._wall.AddHours(-1));
        before.Refresh(1);
        before.ReleaseAtStop(keepForRestart: true);
        this.Wait(10);
        Assert.That(this.Seats(B, this._wall).Refresh(1).HasSeat, Is.False);
        var after = this.Seats(A, this._wall);
        Assert.That(after.Refresh(1).HasSeat, Is.True);
        after.ReleaseAtStop();
        Assert.That(File.Exists(after.OwnFile), Is.False);
    }

    /// <summary>Without the computer's lock nothing is given up: the seat ends by itself.</summary>
    [Test]
    public void WithoutTheLockTheSeatStays()
    {
        var a = this.Seats(A, this._wall);
        a.Refresh(1);
        using var held = new FileStream(SharedStateFile.LockFileOf(a.LockFile), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        a.ReleaseAtStop();
        Assert.That(File.Exists(a.OwnFile), Is.True);
    }

    /// <summary>The seat is kept while a player is in, and once it is given up nobody gets in and no beat takes it back.</summary>
    [Test]
    public void TheProgramGivesTheSeatUpOnlyWithoutPlayersAndForGood()
    {
        var a = this.Seats(A, this._wall.AddHours(-1));
        FolderSeat.Configure(a, null);
        Assert.That(FolderSeat.Evaluate(this._wall).HasSeat, Is.True);
        Assert.That(LicensedPlayerLimit.TryAdmit(null, "one"), Is.True);
        Assert.That(FolderSeat.ReleaseForStop(), Is.False);
        Assert.That(File.Exists(a.OwnFile), Is.True, "a player is in");

        LicensedPlayerLimit.Reset();
        Assert.That(FolderSeat.ReleaseForStop(), Is.True);
        Assert.That(File.Exists(a.OwnFile), Is.False);
        Assert.That(LicensedPlayerLimit.TryAdmit(null, "two"), Is.False);
        Assert.That(FolderSeat.Evaluate(this._wall).IsBlocked, Is.True);
        Assert.That(File.Exists(a.OwnFile), Is.False);
        Assert.That(this.Seats(B, this._wall).Refresh(1).HasSeat, Is.True);
    }

    /// <summary>
    /// A login without a seat: the player reads what is going on (a client which doesn't know the notice: "busy, try again
    /// later"), and as soon as the seat is free a login gets in without waiting for the next beat.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ALoginWithoutASeatSaysWhatIsGoingOnAndTheNextOneGetsInAsync()
    {
        var a = this.Seats(A, this._wall.AddHours(-1));
        a.Refresh(1);
        FolderSeat.Configure(this.Seats(B, this._wall), null);
        Assert.That(FolderSeat.Evaluate(this._wall).IsBlocked, Is.True);

        var loginServer = new Mock<ILoginServer>();
        loginServer.Setup(l => l.TryLoginAsync(It.IsAny<string>(), It.IsAny<byte>())).ReturnsAsync(true);
        var playerContext = new Mock<IPlayerContext> { DefaultValue = DefaultValue.Mock };
        playerContext.Setup(c => c.AuthenticateAsync(It.IsAny<string>(), "pw", It.IsAny<CancellationToken>())).ReturnsAsync(DataModel.Entities.AccountState.Normal);
        playerContext.Setup(c => c.GetAccountByLoginNameAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string name, CancellationToken _) => new Persistence.BasicModel.Account { LoginName = name });
        await using var context = LoginTestSetup.CreateGameServerContext(LoginTestSetup.CreatePersistence(playerContext.Object), loginServer.Object);
        var player = new LoginTestPlayer(context);
        await context.AddPlayerAsync(player).ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
        var results = Mock.Get(player.ViewPlugIns.GetPlugIn<IShowLoginResultPlugIn>()!);
        string? notice = null;
        Mock.Get(player.ViewPlugIns.GetPlugIn<IHnmoBanNoticeViewPlugIn>()!)
            .Setup(p => p.SendBanNoticeAsync(It.IsAny<string>())).Callback((string json) => notice = json).Returns(ValueTask.CompletedTask);

        await new LoginAction().LoginAsync(player, "one", "pw").ConfigureAwait(false);
        results.Verify(p => p.ShowLoginResultAsync(LoginResult.ServerIsFull), Times.Never);
        results.Verify(p => p.ShowLoginResultAsync(LoginResult.ConnectionError), Times.Once);
        using var json = System.Text.Json.JsonDocument.Parse(notice!);
        Assert.That(json.RootElement.GetProperty("messageEn").GetString(), Does.Contain("about two minutes"));
        Assert.That(json.RootElement.GetProperty("messageVi").GetString(), Does.Contain("khoảng hai phút"));
        Assert.That(notice, Does.Not.Contain("/srv/"), "no folder of the host");

        a.ReleaseAtStop();
        FolderSeat.ForgetLastLoginCheckForTests();
        await new LoginAction().LoginAsync(player, "one", "pw").ConfigureAwait(false);
        results.Verify(p => p.ShowLoginResultAsync(LoginResult.Ok), Times.Once);
    }

    private void Wait(int seconds)
    {
        this._wall = this._wall.AddSeconds(seconds);
        this._tick += seconds * 1000L;
    }

    private void WriteAsEarlierVersion(FolderSeats seats, DateTime since)
        => File.WriteAllText(seats.OwnFile, $$"""{"folder":"{{seats.FolderCode}}","machine":"machine1","path":"/srv/x","since":"{{since:O}}","beat":"{{this._wall:O}}","tick":{{this._tick}}}""");

    private FolderSeats Seats(string folderCode, DateTime started)
        => new(Path.Combine(this._dir.FullName, "seats"), "machine1", folderCode, "/srv/" + folderCode, () => this._wall, started, () => this._tick);
}
