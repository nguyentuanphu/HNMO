// <copyright file="WebsiteHallOfFameTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Api;

using System.IO;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns;
using HNMO.GameServer;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Web.AdminPanel.API;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

/// <summary>Checks permanent monthly Hall of Fame snapshots and public ban list projection.</summary>
[TestFixture]
public sealed class WebsiteHallOfFameTests
{
    private string _tempDir = string.Empty;

    /// <summary>Creates a fresh temp directory for each test.</summary>
    [SetUp]
    public void SetUp()
    {
        this._tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-hof-{Guid.NewGuid():N}");
        Directory.CreateDirectory(this._tempDir);
    }

    /// <summary>Removes the temp directory after each test.</summary>
    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(this._tempDir))
        {
            Directory.Delete(this._tempDir, recursive: true);
        }
    }

    /// <summary>
    /// Updating the running month replaces its leader (e.g. on the 20th), excludes the running month from win counts,
    /// and freezes finished months permanently once the month rolls over.
    /// </summary>
    [Test]
    public void UpdatesRunningMonthExcludesItFromWinsAndFreezesWhenMonthEnds()
    {
        var statePath = Path.Combine(this._tempDir, "hnmo-state.json");
        var store = new WebsiteHallOfFameStore(HnmoPlayerStateRowStoreRegistry.GetBackend(statePath));
        var tz = TimeZoneInfo.Utc;

        var decFirst = new DateTime(2026, 12, 1, 1, 0, 0, DateTimeKind.Utc);
        var decTwentieth = new DateTime(2026, 12, 20, 12, 0, 0, DateTimeKind.Utc);
        var janFirst = new DateTime(2027, 1, 1, 1, 0, 0, DateTimeKind.Utc);

        Assert.That(store.TryRecordMonth(decFirst, new("Alpha", "Blade Knight", 400, 10, 5), tz), Is.True);
        var midDec = store.ReadAll(showNames: true, utcNow: decFirst, timeZone: tz);
        Assert.That(midDec, Has.Count.EqualTo(1));
        Assert.That(midDec[0].Name, Is.EqualTo("Alpha"));
        Assert.That(midDec[0].InProgress, Is.True);
        Assert.That(midDec[0].Wins, Is.EqualTo(0));

        Assert.That(store.TryRecordMonth(decTwentieth, new("Beta", "Soul Master", 400, 20, 6), tz), Is.True);
        var afterLeadChange = store.ReadAll(showNames: true, utcNow: decTwentieth, timeZone: tz);
        Assert.That(afterLeadChange, Has.Count.EqualTo(1));
        Assert.That(afterLeadChange[0].Name, Is.EqualTo("Beta"));
        Assert.That(afterLeadChange[0].InProgress, Is.True);
        Assert.That(afterLeadChange[0].Wins, Is.EqualTo(0));

        Assert.That(store.TryRecordMonth(janFirst, new("Alpha", "Blade Knight", 400, 50, 10), tz), Is.True);
        var inJan = store.ReadAll(showNames: true, utcNow: janFirst, timeZone: tz);
        Assert.That(inJan, Has.Count.EqualTo(2));
        Assert.That(inJan[0].Month, Is.EqualTo("2027-01"));
        Assert.That(inJan[0].Name, Is.EqualTo("Alpha"));
        Assert.That(inJan[0].InProgress, Is.True);
        Assert.That(inJan[0].Wins, Is.EqualTo(0));
        Assert.That(inJan[1].Month, Is.EqualTo("2026-12"));
        Assert.That(inJan[1].Name, Is.EqualTo("Beta"));
        Assert.That(inJan[1].InProgress, Is.False);
        Assert.That(inJan[1].Wins, Is.EqualTo(1));

        var masked = store.ReadAll(showNames: false, utcNow: janFirst, timeZone: tz);
        Assert.That(masked.All(r => r.Name is null), Is.True);
        Assert.That(masked[1].Wins, Is.EqualTo(1));
    }

    /// <summary>A host in another time zone uses its own server time zone at the turn of the month.</summary>
    [Test]
    public void UsesConfiguredServerTimeZoneAtTurnOfMonth()
    {
        var vietnam = TimeZoneInfo.CreateCustomTimeZone("VN+7", TimeSpan.FromHours(7), "Vietnam", "Vietnam");
        var utc = TimeZoneInfo.Utc;
        var turnUtc = new DateTime(2026, 12, 31, 18, 0, 0, DateTimeKind.Utc); // 2027-01-01 01:00 in VN, 2026-12-31 18:00 in UTC

        var vnStore = new WebsiteHallOfFameStore(HnmoPlayerStateRowStoreRegistry.GetBackend(Path.Combine(this._tempDir, "vn-state.json")));
        var utcStore = new WebsiteHallOfFameStore(HnmoPlayerStateRowStoreRegistry.GetBackend(Path.Combine(this._tempDir, "utc-state.json")));

        vnStore.TryRecordMonth(turnUtc, new("VnChamp", "Blade Knight", 400, 10, 5), vietnam);
        utcStore.TryRecordMonth(turnUtc, new("UtcChamp", "Blade Knight", 400, 10, 5), utc);

        var vnRows = vnStore.ReadAll(showNames: true, utcNow: turnUtc, timeZone: vietnam);
        var utcRows = utcStore.ReadAll(showNames: true, utcNow: turnUtc, timeZone: utc);
        Assert.That(vnRows[0].Month, Is.EqualTo("2027-01"));
        Assert.That(utcRows[0].Month, Is.EqualTo("2026-12"));
    }

    /// <summary>The periodic server job records the monthly leader even when nobody opens the website.</summary>
    [Test]
    public async Task BackgroundServiceRecordsLeaderWithoutWebsiteVisitsAsync()
    {
        var statePath = Path.Combine(this._tempDir, "job-state.json");
        var store = new WebsiteHallOfFameStore(HnmoPlayerStateRowStoreRegistry.GetBackend(statePath));
        var tz = TimeZoneInfo.CreateCustomTimeZone("VN+7", TimeSpan.FromHours(7), "Vietnam", "Vietnam");
        var now = new DateTime(2026, 12, 31, 18, 30, 0, DateTimeKind.Utc); // 2027-01-01 01:30 in VN

        var config = new GameConfiguration();
        var gameServer = new Mock<IGameServer>();
        var gameContext = new Mock<IGameServerContext>();
        gameContext.SetupGet(c => c.Configuration).Returns(config);
        gameServer.SetupGet(s => s.ServerState).Returns(ServerState.Started);
        gameServer.As<IGameServerContextProvider>().SetupGet(s => s.Context).Returns(gameContext.Object);

        var playerContext = new Mock<IPlayerContext>();
        playerContext.Setup(c => c.GetCharacterRankingAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([new CharacterSummary("JobChamp", "Soul Master", 400, 25, 9)]);
        var charId = Guid.NewGuid();
        playerContext.Setup(c => c.ReadRankingOwnersAsync(It.IsAny<IEnumerable<string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([(charId, "JobChamp", "player1", AccountState.Normal)]);

        var persistence = new Mock<IPersistenceContextProvider>();
        persistence.Setup(p => p.CreateNewPlayerContext(config)).Returns(playerContext.Object);

        // Use a real GameServer? No, WebsiteHallOfFameService checks GameServer, or we can check IGameServer!
        var servers = new Dictionary<int, IGameServer> { [0] = gameServer.Object };
        var service = new WebsiteHallOfFameService(servers, persistence.Object, () => tz, NullLogger<WebsiteHallOfFameService>.Instance, store);
        var recorded = await service.RunOnceAsync(now, CancellationToken.None).ConfigureAwait(false);

        Assert.That(recorded, Is.True);
        var rows = store.ReadAll(showNames: true, utcNow: now, timeZone: tz);
        Assert.That(rows, Has.Count.EqualTo(1));
        Assert.That(rows[0].Month, Is.EqualTo("2027-01"));
        Assert.That(rows[0].Name, Is.EqualTo("JobChamp"));
        Assert.That(rows[0].InProgress, Is.True);
    }

    /// <summary>Public ban list is off by default and ban rows carry only character name, reasons, and expiry.</summary>
    [Test]
    public void PublicBanListIsOffByDefaultAndExposesOnlyCharacterReasonAndEnd()
    {
        Assert.That(new WebsiteConfiguration().PublishBannedCharacters, Is.False);
        var expiry = new DateTime(2027, 2, 1, 12, 0, 0, DateTimeKind.Utc);
        var ban = new WebsiteDetailsController.PublicCharacterBan("RuleBreaker", "Speed hack", "Hack tốc độ", expiry);
        Assert.That(ban.Name, Is.EqualTo("RuleBreaker"));
        Assert.That(ban.ReasonEn, Is.EqualTo("Speed hack"));
        Assert.That(ban.ReasonVi, Is.EqualTo("Hack tốc độ"));
        Assert.That(ban.ExpiresAtUtc, Is.EqualTo(expiry));
    }

    /// <summary>A past champion who opts out later keeps their Hall of Fame row without their name.</summary>
    [Test]
    public void PastChampionWhoOptsOutLaterKeepsRowWithoutName()
    {
        var statePath = Path.Combine(this._tempDir, "hnmo-state.json");
        var store = new WebsiteHallOfFameStore(HnmoPlayerStateRowStoreRegistry.GetBackend(statePath));

        store.TryRecordMonth(new DateTime(2026, 11, 1, 1, 0, 0, DateTimeKind.Utc), new("OptedOutChamp", "Blade Knight", 400, 10, 5));
        store.TryRecordMonth(new DateTime(2026, 12, 1, 1, 0, 0, DateTimeKind.Utc), new("PublicChamp", "Soul Master", 400, 20, 6));

        var rows = store.ReadAll(showNames: true, isNameVisible: name => !string.Equals(name, "OptedOutChamp", StringComparison.OrdinalIgnoreCase));
        Assert.That(rows, Has.Count.EqualTo(2));
        Assert.That(rows[0].Month, Is.EqualTo("2026-12"));
        Assert.That(rows[0].Name, Is.EqualTo("PublicChamp"));
        Assert.That(rows[1].Month, Is.EqualTo("2026-11"));
        Assert.That(rows[1].Name, Is.Null);
        Assert.That(rows[1].ClassName, Is.EqualTo("Blade Knight"));
        Assert.That(rows[1].Wins, Is.EqualTo(1));
    }

    /// <summary>A renamed character keeps its historical Hall of Fame wins under the new name.</summary>
    [Test]
    public void RenamedCharacterKeepsWinsUnderNewName()
    {
        var statePath = Path.Combine(this._tempDir, "hnmo-state.json");
        var store = new WebsiteHallOfFameStore(HnmoPlayerStateRowStoreRegistry.GetBackend(statePath));
        var charId = Guid.NewGuid();

        store.TryRecordMonth(new DateTime(2026, 11, 1, 1, 0, 0, DateTimeKind.Utc), new("OldName", "Blade Knight", 400, 10, 5, charId));
        store.TryRecordMonth(new DateTime(2026, 12, 1, 1, 0, 0, DateTimeKind.Utc), new("NewName", "Blade Knight", 400, 50, 10, charId));

        var rows = store.ReadAll(
            showNames: true,
            currentNamesById: new Dictionary<Guid, string> { [charId] = "NewName" },
            utcNow: new DateTime(2027, 1, 5, 0, 0, 0, DateTimeKind.Utc));
        Assert.That(rows, Has.Count.EqualTo(2));
        Assert.That(rows[0].Name, Is.EqualTo("NewName"));
        Assert.That(rows[0].Wins, Is.EqualTo(2));
        Assert.That(rows[1].Name, Is.EqualTo("NewName"));
        Assert.That(rows[1].Wins, Is.EqualTo(2));
    }

    /// <summary>Each season keeps and reads back its own monthly Hall of Fame independently.</summary>
    [Test]
    public void KeepsSeparateHallOfFamePerSeason()
    {
        var s6Store = new WebsiteHallOfFameStore(HnmoPlayerStateRowStoreRegistry.GetBackend(Path.Combine(this._tempDir, "s6-state.json")));
        var s9Store = new WebsiteHallOfFameStore(HnmoPlayerStateRowStoreRegistry.GetBackend(Path.Combine(this._tempDir, "s9-state.json")));
        var month = new DateTime(2026, 12, 1, 1, 0, 0, DateTimeKind.Utc);

        s6Store.TryRecordMonth(month, new("S6Champ", "Blade Knight", 400, 10, 5));
        s9Store.TryRecordMonth(month, new("S9Champ", "Rage Fighter", 400, 30, 8));

        var s6Rows = s6Store.ReadAll(showNames: true);
        var s9Rows = s9Store.ReadAll(showNames: true);
        Assert.That(s6Rows.Select(r => r.Name), Is.EqualTo(new[] { "S6Champ" }));
        Assert.That(s9Rows.Select(r => r.Name), Is.EqualTo(new[] { "S9Champ" }));
    }
}
