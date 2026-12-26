// <copyright file="GuideFeaturesTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.Text.Json;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns.Missions;
using HNMO.GameLogic.PlugIns.WorldBosses;
using HNMO.GameServer;
using HNMO.Interfaces;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Moq;
using NUnit.Framework;

/// <summary>Verifies <see cref="WebsiteController.GetGuideFeaturesAsync"/>.</summary>
[TestFixture]
public class GuideFeaturesTests
{
    /// <summary>Returns 503 when persistence is unavailable.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Returns503WhenPersistenceIsNullAsync()
    {
        var controller = new WebsiteController(new Dictionary<int, IGameServer>());
        var result = await controller.GetGuideFeaturesAsync(CancellationToken.None).ConfigureAwait(false);
        Assert.That(result, Is.TypeOf<StatusCodeResult>());
        Assert.That(((StatusCodeResult)result).StatusCode, Is.EqualTo(StatusCodes.Status503ServiceUnavailable));
    }

    /// <summary>Respects both plug-in active switches and the feature gate, returning only booleans.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task RespectsPlugInSwitchAndFeatureGateAsync()
    {
        var provider = new InMemoryPersistenceContextProvider();
        using (var context = provider.CreateNewContext())
        {
            var gameConfig = context.CreateNew<GameConfiguration>();
            var missionsOff = context.CreateNew<PlugInConfiguration>();
            missionsOff.TypeId = typeof(MissionsPlugIn).GUID;
            missionsOff.IsActive = false;
            gameConfig.PlugInConfigurations.Add(missionsOff);

            var bossesOn = context.CreateNew<PlugInConfiguration>();
            bossesOn.TypeId = typeof(WorldBossesPlugIn).GUID;
            bossesOn.IsActive = true;
            gameConfig.PlugInConfigurations.Add(bossesOn);
            await context.SaveChangesAsync().ConfigureAwait(false);
        }

        var gate = new Mock<IHubFeatureGate>();
        gate.Setup(g => g.IsFeatureAllowed(It.IsAny<string>())).Returns<string>(id => id != "payments-vip:cashshop");
        gate.Setup(g => g.IsFeatureClosing(It.IsAny<string>())).Returns(false);

        var controller = new WebsiteController(
            new Dictionary<int, IGameServer>(),
            persistence: provider,
            featureGate: gate.Object);

        var result = await controller.GetGuideFeaturesAsync(CancellationToken.None).ConfigureAwait(false) as OkObjectResult;
        Assert.That(result, Is.Not.Null);

        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(result!.Value));
        var features = doc.RootElement.GetProperty("features");
        Assert.Multiple(() =>
        {
            Assert.That(features.GetProperty("cashShop").GetBoolean(), Is.False);
            Assert.That(features.GetProperty("freeCoins").GetBoolean(), Is.False);
            Assert.That(features.GetProperty("missions").GetBoolean(), Is.False);
            Assert.That(features.GetProperty("worldBosses").GetBoolean(), Is.True);
            foreach (var prop in features.EnumerateObject())
            {
                Assert.That(prop.Value.ValueKind, Is.AnyOf(JsonValueKind.True, JsonValueKind.False), prop.Name);
            }
        });
    }
}
