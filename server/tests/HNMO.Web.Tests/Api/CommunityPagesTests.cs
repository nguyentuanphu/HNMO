// <copyright file="CommunityPagesTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Api;

using System.Text.Json;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns.Guilds;
using HNMO.GameLogic.PlugIns.TopRaces;
using HNMO.Integrity;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.Web.AdminPanel.API;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

/// <summary>The rankings, races and guilds on the website follow the function "community pages" of the host.</summary>
[TestFixture]
[NonParallelizable]
public sealed class CommunityPagesTests
{
    /// <summary>Gives the function back.</summary>
    [TearDown]
    public void TearDown() => HostFeatureSource.Use(null);

    /// <summary>Without a linked account it is off, in the notice time and with a switch of the Hub it is on.</summary>
    [Test]
    public void FollowsTheSameRulesAsTheOtherFunctions()
    {
        Assert.That(CommunityPages.AreShown, Is.True, "no source, like the demo");
        HostFeatureSource.Use(now => new HostFeatureRules(false, null, now));
        Assert.That(CommunityPages.AreShown, Is.False, "not linked");
        HostFeatureSource.Use(now => new HostFeatureRules(false, now.AddDays(1), now));
        Assert.That(CommunityPages.AreShown, Is.True, "notice time");
        HostFeatureSource.Use(now => new HostFeatureRules(false, null, now, hostSwitches: Switch(true)));
        Assert.That(CommunityPages.AreShown, Is.True, "switched on for this host");
        HostFeatureSource.Use(now => new HostFeatureRules(true, null, now));
        Assert.That(CommunityPages.AreShown, Is.True, "linked");
        HostFeatureSource.Use(now => new HostFeatureRules(true, null, now, kindSwitches: Switch(false)));
        Assert.That(CommunityPages.AreShown, Is.False, "switched off for this kind");
    }

    /// <summary>The website gets the rankings, or none of them; the schedule and the drops stay.</summary>
    /// <param name="isLinked">Whether the host has a linked account.</param>
    /// <returns>The task.</returns>
    [TestCase(true)]
    [TestCase(false)]
    public async Task RankingsAreOnlySentWhileShownAsync(bool isLinked)
    {
        HostFeatureSource.Use(now => new HostFeatureRules(isLinked, null, now));
        var players = new Mock<IPlayerContext>();
        players.Setup(c => c.ReadRankingOwnersAsync(It.IsAny<IEnumerable<string>>(), It.IsAny<CancellationToken>()))
            .Returns(new ValueTask<IReadOnlyList<(Guid, string, string, AccountState)>>([(Guid.NewGuid(), "Knight", "owner1", AccountState.Normal)]));
        players.Setup(c => c.ReadCharactersByIdsAsync(It.IsAny<IEnumerable<Guid>>(), It.IsAny<CancellationToken>()))
            .Returns(new ValueTask<IReadOnlyList<(Guid, string, string, AccountState)>>([]));
        var persistence = new Mock<IPersistenceContextProvider>();
        persistence.Setup(p => p.CreateNewPlayerContext(It.IsAny<GameConfiguration>())).Returns(players.Object);
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var controller = new WebsiteDetailsController(new Dictionary<int, IGameServer>(), persistence.Object, null!, cache, NullLogger<WebsiteDetailsController>.Instance) { ControllerContext = Http() };
        var data = new WebsiteDetailsController.DetailsData([new CharacterSummary("Knight", "Dark Knight", 400, 10, 2)], [], new[] { "schedule" }, new[] { "drops" });

        var answer = JsonSerializer.SerializeToElement(await controller.PublishAsync(data, new GameConfiguration(), TimeZoneInfo.Utc).ConfigureAwait(false));

        Assert.That(answer.GetProperty("shown").GetBoolean(), Is.EqualTo(isLinked));
        Assert.That(answer.GetProperty("characters").ValueKind, Is.EqualTo(isLinked ? JsonValueKind.Array : JsonValueKind.Null));
        Assert.That(answer.GetProperty("eventRankings").ValueKind, Is.EqualTo(isLinked ? JsonValueKind.Array : JsonValueKind.Null));
        Assert.That(answer.GetProperty("hallOfFame").ValueKind, Is.EqualTo(isLinked ? JsonValueKind.Array : JsonValueKind.Null));
        Assert.That(answer.GetProperty("bannedCharacters").ValueKind, Is.EqualTo(JsonValueKind.Null));
        Assert.That(answer.GetRawText().Contains("Dark Knight", StringComparison.Ordinal), Is.EqualTo(isLinked));
        Assert.That(answer.GetProperty("Upcoming")[0].GetString(), Is.EqualTo("schedule"));
        Assert.That(answer.GetProperty("Drops")[0].GetString(), Is.EqualTo("drops"));
    }

    /// <summary>Races and guilds are sent to the website of a host who has them.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task RacesAndGuildsAreOnlySentWhileShownAsync()
    {
        var provider = new InMemoryPersistenceContextProvider();
        using (var setup = provider.CreateNewContext())
        {
            foreach (var (type, settings) in new[] { (typeof(TopRacesPlugIn), "{\"FileName\":\"\"}"), (typeof(GuildsPlugIn), "{\"FileName\":\"\"}") })
            {
                var row = setup.CreateNew<HNMO.PlugIns.PlugInConfiguration>();
                (row.TypeId, row.IsActive, row.CustomConfiguration) = (type.GUID, true, settings);
            }

            await setup.SaveChangesAsync().ConfigureAwait(false);
        }

        var source = new Mock<IDataSource<GameConfiguration>>();
        source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(new GameConfiguration());
        var races = new WebsiteTopRacesController(provider, source.Object, NullLogger<WebsiteTopRacesController>.Instance) { ControllerContext = Http() };
        var guilds = new WebsiteGuildsController(provider, source.Object, NullLogger<WebsiteGuildsController>.Instance) { ControllerContext = Http() };

        foreach (var get in new[] { races.GetAsync, (Func<Task<IActionResult>>)guilds.GetAsync })
        {
            HostFeatureSource.Use(now => new HostFeatureRules(true, null, now));
            var shown = Read(await get().ConfigureAwait(false));
            Assert.That(shown.GetProperty("enabled").GetBoolean(), Is.True);
            Assert.That(shown.TryGetProperty("shown", out _), Is.False);

            HostFeatureSource.Use(now => new HostFeatureRules(false, null, now));
            Assert.That(Read(await get().ConfigureAwait(false)).GetRawText(), Is.EqualTo(CommunityPages.NotShownJson));
        }
    }

    /// <summary>The Arena's ladders follow the same lock; a program which isn't the Arena has none either way.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ArenaLaddersAreOnlySentWhileShownAsync()
    {
        using var controller = new WebsiteArenaController(new InMemoryPersistenceContextProvider()) { ControllerContext = Http() };
        HostFeatureSource.Use(now => new HostFeatureRules(false, null, now));
        Assert.That(Read(await controller.GetAsync().ConfigureAwait(false)).GetRawText(), Is.EqualTo(CommunityPages.NotShownJson));
        HostFeatureSource.Use(now => new HostFeatureRules(true, null, now));
        Assert.That(Read(await controller.GetAsync().ConfigureAwait(false)).TryGetProperty("shown", out _), Is.False);
    }

    private static HostFeatureSwitches Switch(bool isOn) => new(new Dictionary<string, bool> { [HostFeatureKeys.CommunityPages] = isOn });

    private static ControllerContext Http() => new() { HttpContext = new DefaultHttpContext() };

    private static JsonElement Read(IActionResult result) => JsonDocument.Parse(((ContentResult)result).Content!).RootElement;
}
