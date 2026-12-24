// <copyright file="WebsiteMilestoneUnpaidCoinsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.IO;
using System.Text.Json;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.Missions;
using HNMO.GameLogic.PlugIns.TopUpMilestones;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.API;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

/// <summary>The coins of a top-up milestone which is claimed on the website don't get lost when they can't be saved.</summary>
[TestFixture]
[NonParallelizable]
public sealed class WebsiteMilestoneUnpaidCoinsTests
{
    /// <summary>The claim is kept and its coins wait on the list of unpaid grants.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TheCoinsOfAClaimWaitWhenTheyCannotBeSavedAsync()
    {
        var directory = Directory.CreateTempSubdirectory("hnmo-milestone-");
        UnpaidCoinGrantStore.CurrentForTests = new UnpaidCoinGrantStore(null);
        try
        {
            var settings = new TopUpMilestonesConfiguration
            {
                FileName = Path.Combine(directory.FullName, "milestones.json"),
                Steps = [new TopUpMilestoneStep { Id = "first", ThresholdVnd = 100_000, Coins = 70 }],
            };
            new TopUpMilestoneEngine(settings, TopUpMilestoneStore.Open(settings.FileName)).RecordTopUp("buyer", 100_000, "test:1", null, DateTime.UtcNow);

            var database = new InMemoryPersistenceContextProvider();
            using (var context = database.CreateNewTypedContext(typeof(PlugInConfiguration), false))
            {
                var row = context.CreateNew<PlugInConfiguration>();
                row.TypeId = typeof(TopUpMilestonesPlugIn).GUID;
                row.IsActive = true;
                row.CustomConfiguration = JsonSerializer.Serialize(settings);
                await context.SaveChangesAsync().ConfigureAwait(false);
            }

            var login = new Mock<IPlayerContext>();
            login.Setup(c => c.GetAccountByLoginNameAsync("buyer", "secret", It.IsAny<CancellationToken>())).ReturnsAsync(new Account { LoginName = "buyer" });
            var shared = new Mock<ISharedPersistenceContextProvider>();
            shared.SetupSequence(s => s.CreateNewPlayerContext(It.IsAny<GameConfiguration>()))
                .Returns(login.Object)
                .Throws(new InvalidOperationException("The database is away."));
            var source = new Mock<IDataSource<GameConfiguration>>();
            source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(new GameConfiguration());

            var controller = new WebsiteTopUpMilestonesController(database, source.Object, NullLogger<WebsiteTopUpMilestonesController>.Instance, shared.Object)
            {
                ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
            };
            var answer = await controller.ClaimAsync(new TopUpMilestoneClaimRequest("buyer", "secret", "first")).ConfigureAwait(false);

            Assert.That(answer, Is.InstanceOf<ContentResult>());
            var unpaid = UnpaidCoinGrantStore.Current.All().Single();
            Assert.That((unpaid.LoginName, unpaid.Amount), Is.EqualTo(("buyer", 70)));
        }
        finally
        {
            UnpaidCoinGrantStore.CurrentForTests = null;
            directory.Delete(true);
        }
    }
}
