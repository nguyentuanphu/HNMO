// <copyright file="LuckyNumberControllerTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.IO;
using System.Text.Json;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns.LuckyNumber;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.API;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

/// <summary>
/// Tests for <see cref="WebsiteLuckyNumberController"/>.
/// </summary>
[TestFixture]
public sealed class LuckyNumberControllerTests
{
    /// <summary>Public endpoint reports <c>enabled: false</c> until the plug-in is activated.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task ReturnsDisabledUntilActivatedAsync()
    {
        var persistence = new InMemoryPersistenceContextProvider();
        var gameConfig = new Mock<IDataSource<GameConfiguration>>();
        gameConfig.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new GameConfiguration());

        var controller = new WebsiteLuckyNumberController(persistence, gameConfig.Object, NullLogger<WebsiteLuckyNumberController>.Instance);
        controller.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() };

        var res = await controller.GetAsync().ConfigureAwait(false) as ContentResult;
        Assert.That(res, Is.Not.Null);
        using var doc = JsonDocument.Parse(res!.Content!);
        Assert.That(doc.RootElement.GetProperty("enabled").GetBoolean(), Is.False);
    }

    /// <summary>Activated plug-in exposes public odds, prizes, and drawn numbers.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task ReturnsOddsPrizesAndDrawsWhenActiveAsync()
    {
        var file = Path.Combine(Path.GetTempPath(), $"hnmo-lucky-web-{Guid.NewGuid():N}.json");
        try
        {
            var cfg = new LuckyNumberConfiguration { FileName = file, ExactMatchCoins = 333 };
            var engine = new LuckyNumberEngine(cfg, LuckyNumberStore.Open(file), true);
            engine.Pick("p1", "Hero1", 12, DateTime.UtcNow.AddDays(-1), "game");
            engine.DrawNow(DateTime.UtcNow, overrideWinningNumber: 12);

            var persistence = new InMemoryPersistenceContextProvider();
            using (var ctx = persistence.CreateNewConfigurationContext())
            {
                var row = ctx.CreateNew<PlugInConfiguration>();
                row.TypeId = typeof(LuckyNumberPlugIn).GUID;
                row.IsActive = true;
                row.SetConfiguration(cfg, null);
                await ctx.SaveChangesAsync().ConfigureAwait(false);
            }

            var gameConfig = new Mock<IDataSource<GameConfiguration>>();
            gameConfig.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new GameConfiguration());

            var controller = new WebsiteLuckyNumberController(persistence, gameConfig.Object, NullLogger<WebsiteLuckyNumberController>.Instance);
            controller.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() };

            var res = await controller.GetAsync().ConfigureAwait(false) as ContentResult;
            Assert.That(res, Is.Not.Null);
            using var doc = JsonDocument.Parse(res!.Content!);
            Assert.That(doc.RootElement.GetProperty("enabled").GetBoolean(), Is.True);
            Assert.That(doc.RootElement.GetProperty("prizes").GetProperty("exact").GetProperty("coins").GetInt32(), Is.EqualTo(333));
            Assert.That(doc.RootElement.GetProperty("recentDraws").GetArrayLength(), Is.GreaterThanOrEqualTo(1));
        }
        finally
        {
            if (File.Exists(file))
            {
                File.Delete(file);
            }

            if (File.Exists(file + ".bak"))
            {
                File.Delete(file + ".bak");
            }
        }
    }

    /// <summary>Website picks work when price is 0, and are refused without consuming a pick when price exceeds 0.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task PickAsyncAllowsFreePicksAndRefusesPaidPicksWithoutConsumingTurnAsync()
    {
        var freeFile = Path.Combine(Path.GetTempPath(), $"hnmo-lucky-free-{Guid.NewGuid():N}.json");
        var paidFile = Path.Combine(Path.GetTempPath(), $"hnmo-lucky-paid-{Guid.NewGuid():N}.json");
        try
        {
            var (freeController, _) = await CreateControllerWithAccountAsync(freeFile, entryCostZen: 0).ConfigureAwait(false);
            var freeResult = await freeController.PickAsync(new LuckyNumberPickRequest("ann", "secret", 25)).ConfigureAwait(false) as ContentResult;
            Assert.That(freeResult, Is.Not.Null);
            using (var freeDoc = JsonDocument.Parse(freeResult!.Content!))
            {
                Assert.That(freeDoc.RootElement.GetProperty("myPicks").GetArrayLength(), Is.EqualTo(1));
                Assert.That(freeDoc.RootElement.GetProperty("myPicks")[0].GetProperty("number").GetInt32(), Is.EqualTo(25));
                Assert.That(freeDoc.RootElement.GetProperty("event").GetProperty("result").GetString(), Is.EqualTo("Success"));
            }

            var (paidController, _) = await CreateControllerWithAccountAsync(paidFile, entryCostZen: 50000).ConfigureAwait(false);
            var paidActionResult = await paidController.PickAsync(new LuckyNumberPickRequest("ann", "secret", 25)).ConfigureAwait(false);
            Assert.That(paidActionResult, Is.InstanceOf<ObjectResult>());
            var refused = (ObjectResult)paidActionResult;
            Assert.That(refused.StatusCode, Is.EqualTo(StatusCodes.Status503ServiceUnavailable));

            using (var errorDoc = JsonDocument.Parse(JsonSerializer.Serialize(refused.Value)))
            {
                Assert.That(errorDoc.RootElement.GetProperty("error").GetString(), Is.EqualTo("unavailable"));
                Assert.That(errorDoc.RootElement.GetProperty("messageEn").GetString(), Is.EqualTo("Paid website picks are unavailable right now. Please pick in the game."));
                Assert.That(errorDoc.RootElement.GetProperty("messageVi").GetString(), Is.EqualTo("Chưa thể chọn số có phí trên website lúc này. Hãy chọn trong game."));
            }

            var accountResult = await paidController.AccountAsync(new LuckyNumberAccountRequest("ann", "secret")).ConfigureAwait(false) as ContentResult;
            Assert.That(accountResult, Is.Not.Null);
            using var stateDoc = JsonDocument.Parse(accountResult!.Content!);
            Assert.That(stateDoc.RootElement.GetProperty("myPicks").GetArrayLength(), Is.EqualTo(0));
            Assert.That(stateDoc.RootElement.GetProperty("totalPicksToday").GetInt32(), Is.EqualTo(0));
        }
        finally
        {
            foreach (var file in new[] { freeFile, freeFile + ".bak", paidFile, paidFile + ".bak" })
            {
                if (File.Exists(file))
                {
                    File.Delete(file);
                }
            }
        }
    }

    private static async Task<(WebsiteLuckyNumberController Controller, GameConfiguration GameConfig)> CreateControllerWithAccountAsync(string file, int entryCostZen)
    {
        var persistence = new InMemoryPersistenceContextProvider();
        GameConfiguration gameConfig;
        using (var setup = persistence.CreateNewContext())
        {
            gameConfig = setup.CreateNew<GameConfiguration>();
            var row = setup.CreateNew<PlugInConfiguration>();
            row.TypeId = typeof(LuckyNumberPlugIn).GUID;
            row.IsActive = true;
            row.SetConfiguration(new LuckyNumberConfiguration { FileName = file, EntryCostZen = entryCostZen, AllowWebsite = true, MaxPicksPerAccountPerDay = 2 }, null);
            await setup.SaveChangesAsync().ConfigureAwait(false);
        }

        using (var players = persistence.CreateNewPlayerContext(gameConfig))
        {
            var account = players.CreateNew<Account>();
            account.LoginName = "ann";
            account.PasswordHash = BCrypt.Net.BCrypt.HashPassword("secret", 4);
            await players.SaveChangesAsync().ConfigureAwait(false);
        }

        var source = new Mock<IDataSource<GameConfiguration>>();
        source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(gameConfig);

        var controller = new WebsiteLuckyNumberController(persistence, source.Object, NullLogger<WebsiteLuckyNumberController>.Instance)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
        };
        return (controller, gameConfig);
    }
}
