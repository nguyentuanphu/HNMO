// <copyright file="HostUpdateNoticeTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.HostUpdate;

using System.Globalization;
using System.IO;
using System.Resources;
using HNMO.GameLogic.PlugIns.ActivityLog;
using HNMO.Interfaces;
using HNMO.Web.AdminPanel.Auth;
using Moq;

/// <summary>
/// The admin panel's step of the launcher's host update flow (owner, 12 Dec 2026): the in-game countdown on every game
/// server, saving every player, a line in the activity log; and the EN/VI player messages it uses.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class HostUpdateNoticeTests
{
    private string _file = null!;

    /// <summary>A throwaway activity log.</summary>
    [SetUp]
    public void SetUp()
    {
        ActivityLogStore.ResetForTests();
        this._file = Path.Combine(Path.GetTempPath(), $"hnmo-hostupdate-activity-{Guid.NewGuid():N}.json");
    }

    /// <summary>Cleans up.</summary>
    [TearDown]
    public void TearDown()
    {
        ActivityLogStore.ResetForTests();
        if (File.Exists(this._file))
        {
            File.Delete(this._file);
        }
    }

    /// <summary>A countdown notice goes to every game server; the 1-minute one also saves every player.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task NoticeGoesToEveryGameServerAndSavesWhenAskedAsync()
    {
        var first = Server(players: 3, saved: 3);
        var second = Server(players: 2, saved: 1);

        var (players, saved, logged) = await HostSetupEndpoints.RunUpdateNoticeAsync([first.Object, second.Object], new HostSetupEndpoints.UpdateNoticeRequest(10, false, null), this._file).ConfigureAwait(false);
        Assert.That(players, Is.EqualTo(5));
        Assert.That(saved, Is.EqualTo(0));
        Assert.That(logged, Is.EqualTo("Restart notice (10 min) sent to 5 player(s)."));
        first.Verify(s => s.SendHostUpdateNoticeAsync(10), Times.Once);
        first.Verify(s => s.SaveAllPlayersAsync(), Times.Never);

        (players, saved, logged) = await HostSetupEndpoints.RunUpdateNoticeAsync([first.Object, second.Object], new HostSetupEndpoints.UpdateNoticeRequest(1, true, null), this._file).ConfigureAwait(false);
        Assert.That(saved, Is.EqualTo(4));
        Assert.That(logged, Does.Contain("4 saved"));
        second.Verify(s => s.SaveAllPlayersAsync(), Times.Once);
    }

    /// <summary>A log line alone tells nobody; a minutes value out of range is not sent.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task LogOnlyAndOutOfRangeSendNothingAsync()
    {
        var server = Server(players: 3, saved: 3);
        var (players, _, logged) = await HostSetupEndpoints.RunUpdateNoticeAsync([server.Object], new HostSetupEndpoints.UpdateNoticeRequest(null, false, "HNMO 1.0.6 is available"), this._file).ConfigureAwait(false);
        Assert.That(players, Is.EqualTo(0));
        Assert.That(logged, Is.EqualTo("HNMO 1.0.6 is available"));

        (players, _, logged) = await HostSetupEndpoints.RunUpdateNoticeAsync([server.Object], new HostSetupEndpoints.UpdateNoticeRequest(500, false, null), this._file).ConfigureAwait(false);
        Assert.That(players, Is.EqualTo(0));
        Assert.That(logged, Is.Null);
        server.Verify(s => s.SendHostUpdateNoticeAsync(It.IsAny<int>()), Times.Never);
    }

    /// <summary>The players' messages exist in English and Vietnamese, with the minutes.</summary>
    [Test]
    public void PlayerMessagesAreEnglishAndVietnamese()
    {
        var resources = new ResourceManager("HNMO.GameLogic.Properties.PlayerMessage", typeof(HNMO.GameLogic.Player).Assembly);
        foreach (var name in new[] { "HostUpdateRestartInMinutes", "HostUpdateRestartNow" })
        {
            var en = resources.GetString(name, CultureInfo.InvariantCulture);
            var vi = resources.GetString(name, CultureInfo.GetCultureInfo("vi"));
            Assert.That(en, Is.Not.Null.And.Not.Empty, name);
            Assert.That(vi, Is.Not.Null.And.Not.EqualTo(en), name);
        }

        Assert.That(string.Format(CultureInfo.InvariantCulture, resources.GetString("HostUpdateRestartInMinutes", CultureInfo.GetCultureInfo("vi"))!, 5), Does.Contain("5 phút"));
    }

    private static Mock<IGameServer> Server(int players, int saved)
    {
        var server = new Mock<IGameServer>();
        server.Setup(s => s.SendHostUpdateNoticeAsync(It.IsAny<int>())).Returns(ValueTask.FromResult(players));
        server.Setup(s => s.SaveAllPlayersAsync()).Returns(ValueTask.FromResult(saved));
        return server;
    }
}
