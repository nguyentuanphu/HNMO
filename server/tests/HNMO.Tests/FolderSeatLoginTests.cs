// <copyright file="FolderSeatLoginTests.cs" company="HNMO">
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
/// A login refused for the folder's seat says so instead of "the server is full", and gets in as soon as the seat is free.
/// </summary>
[TestFixture]
[NonParallelizable]
public class FolderSeatLoginTests
{
    private const string A = "aaaaaaaaaaaaaaaa";
    private const string B = "bbbbbbbbbbbbbbbb";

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

        a.Leave();
        FolderSeat.ForgetLastLoginCheckForTests();
        await new LoginAction().LoginAsync(player, "one", "pw").ConfigureAwait(false);
        results.Verify(p => p.ShowLoginResultAsync(LoginResult.Ok), Times.Once);
    }

    private FolderSeats Seats(string folderCode, DateTime started)
        => new(Path.Combine(this._dir.FullName, "seats"), "machine1", folderCode, "/srv/" + folderCode, () => this._wall, started, () => this._tick);
}
