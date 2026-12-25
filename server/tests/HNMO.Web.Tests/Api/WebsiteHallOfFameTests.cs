// <copyright file="WebsiteHallOfFameTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Api;

using System.IO;
using HNMO.GameLogic.PlugIns;
using HNMO.Persistence;
using HNMO.Web.AdminPanel.API;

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

    /// <summary>The first champion recorded in each Sydney month is kept permanently and repeat wins are counted.</summary>
    [Test]
    public void KeepsFirstOfEachMonthForeverAndCountsWins()
    {
        var statePath = Path.Combine(this._tempDir, "hnmo-state.json");
        var store = new WebsiteHallOfFameStore(HnmoPlayerStateRowStoreRegistry.GetBackend(statePath));

        var decFirst = new DateTime(2026, 12, 1, 1, 0, 0, DateTimeKind.Utc);
        var decLater = new DateTime(2026, 12, 15, 1, 0, 0, DateTimeKind.Utc);
        var janFirst = new DateTime(2027, 1, 1, 1, 0, 0, DateTimeKind.Utc);

        Assert.That(store.TryRecordMonth(decFirst, new("Alpha", "Blade Knight", 400, 10, 5)), Is.True);
        Assert.That(store.TryRecordMonth(decLater, new("Beta", "Soul Master", 400, 20, 6)), Is.False);
        Assert.That(store.TryRecordMonth(janFirst, new("Alpha", "Blade Knight", 400, 50, 10)), Is.True);

        var rows = store.ReadAll(showNames: true);
        Assert.That(rows, Has.Count.EqualTo(2));
        Assert.That(rows[0].Month, Is.EqualTo("2027-01"));
        Assert.That(rows[0].Name, Is.EqualTo("Alpha"));
        Assert.That(rows[0].Wins, Is.EqualTo(2));
        Assert.That(rows[1].Month, Is.EqualTo("2026-12"));
        Assert.That(rows[1].Name, Is.EqualTo("Alpha"));
        Assert.That(rows[1].Wins, Is.EqualTo(2));

        var masked = store.ReadAll(showNames: false);
        Assert.That(masked.All(r => r.Name is null), Is.True);
        Assert.That(masked[0].Wins, Is.EqualTo(2));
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

        var rows = store.ReadAll(showNames: true, currentNamesById: new Dictionary<Guid, string> { [charId] = "NewName" });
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
