// <copyright file="WebsiteRankingsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Api;

using System.Text.Json;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns;
using HNMO.GameServer;
using HNMO.Integrity;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Web.AdminPanel.API;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

/// <summary>Checks the public ranking and character-ban visibility policy.</summary>
[TestFixture]
public sealed class WebsiteRankingsTests
{
    /// <summary>Both outputs honor account privacy and the ranking excludes banned accounts.</summary>
    [Test]
    public void AppliesCurrentVisibilityAndBanState()
    {
        var optedOut = new HashSet<string> { WebsiteTrackerPrivacyStore.Key("HiddenAccount") };
        Assert.That(new WebsiteConfiguration().PublishBannedCharacters, Is.False);
        Assert.That(WebsiteDetailsController.IsPublicCandidate("Knight", "Owner", AccountState.Normal, optedOut, true), Is.True);
        Assert.That(WebsiteDetailsController.IsPublicCandidate("Knight", "Owner", AccountState.Banned, optedOut, true), Is.False);
        Assert.That(WebsiteDetailsController.IsPublicCandidate("Knight", "Owner", AccountState.TemporarilyBanned, optedOut, true), Is.False);
        Assert.That(WebsiteDetailsController.IsPublicCandidate("Knight", "Owner", AccountState.Banned, optedOut, false), Is.True);
        Assert.That(WebsiteDetailsController.IsPublicCandidate("Knight", "hiddenaccount", AccountState.Normal, optedOut, false), Is.False);
        Assert.That(WebsiteDetailsController.IsPublicCandidate("Owner", "owner", AccountState.Normal, optedOut, true), Is.False);
        Assert.That(WebsiteDetailsController.IsPublicCandidate("Knight", "", AccountState.Normal, optedOut, true), Is.False);
    }

    /// <summary>
    /// When <c>IncludeBots</c> is <c>true</c>, bots appear on the public character ranking JSON with zero <c>isBot</c>
    /// field or marker, and <see cref="IPlayerContext.ReadRankingOwnersAsync"/> stays non-bot only.
    /// </summary>
    /// <returns>Async task.</returns>
    [Test]
    public async Task WebsiteCharacterBoardIncludesBotsWithoutBotMarkerWhenEnabledAsync()
    {
        HostFeatureSource.Use(now => new HostFeatureRules(isLinked: true, null, now));
        var players = new Mock<IPlayerContext>();
        players.Setup(c => c.ReadRankingOwnersAsync(It.IsAny<IEnumerable<string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([(Guid.NewGuid(), "RealOne", "real_acc", AccountState.Normal)]);
        players.Setup(c => c.ReadCharacterRankingOwnersAsync(It.IsAny<IEnumerable<string>>(), true, It.IsAny<CancellationToken>()))
            .ReturnsAsync([
                (Guid.NewGuid(), "SilentPeer", "bot_acc", AccountState.Normal),
                (Guid.NewGuid(), "RealOne", "real_acc", AccountState.Normal),
            ]);
        players.Setup(c => c.ReadCharactersByIdsAsync(It.IsAny<IEnumerable<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([]);

        var persistence = new Mock<IPersistenceContextProvider>();
        persistence.Setup(p => p.CreateNewPlayerContext(It.IsAny<GameConfiguration>())).Returns(players.Object);
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var controller = new WebsiteDetailsController(new Dictionary<int, IGameServer>(), persistence.Object, null!, cache, NullLogger<WebsiteDetailsController>.Instance)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
        };

        var data = new WebsiteDetailsController.DetailsData(
            [
                new CharacterSummary("SilentPeer", "Blade Knight", 400, 50, 9),
                new CharacterSummary("RealOne", "Dark Wizard", 350, 10, 2),
            ],
            [],
            null,
            null,
            IncludeBots: true);

        var json = JsonSerializer.Serialize(await controller.PublishAsync(data, new GameConfiguration(), TimeZoneInfo.Utc).ConfigureAwait(false));
        Assert.That(json, Does.Not.Contain("isBot").IgnoreCase);

        using var doc = JsonDocument.Parse(json);
        var chars = doc.RootElement.GetProperty("characters").EnumerateArray().ToArray();
        Assert.That(chars, Has.Length.EqualTo(2));
        Assert.That(chars[0].GetProperty("rank").GetInt32(), Is.EqualTo(1));
        Assert.That(chars[0].GetProperty("resets").GetInt32(), Is.EqualTo(9));
        Assert.That(chars[1].GetProperty("rank").GetInt32(), Is.EqualTo(2));
        Assert.That(chars[1].GetProperty("resets").GetInt32(), Is.EqualTo(2));
    }
}
