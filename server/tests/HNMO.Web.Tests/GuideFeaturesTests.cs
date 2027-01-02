// <copyright file="GuideFeaturesTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.Text.Json;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.Escrow;
using HNMO.GameLogic.PlugIns.ItemMarket;
using HNMO.GameLogic.PlugIns.Missions;
using HNMO.GameLogic.PlugIns.Vip;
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

    /// <summary>Publishes market, escrow, and vip using the same host switch, closing gate, and Classic opt-in rules as the game.</summary>
    /// <param name="isClassic">Whether the realm is Classic 0.97d.</param>
    /// <param name="classicOptIn">Whether Classic opt-in is enabled on each configuration.</param>
    /// <param name="marketClosing">Whether the Hub gate marks Market as closing.</param>
    /// <returns>The task.</returns>
    [TestCase(false, false, false)]
    [TestCase(true, false, false)]
    [TestCase(true, true, false)]
    [TestCase(true, true, true)]
    public async Task MarketEscrowAndVipFollowHostAndClassicOptInAsync(bool isClassic, bool classicOptIn, bool marketClosing)
    {
        var previousOverride = ClassicRules.ActiveOverride;
        ClassicRules.ActiveOverride = isClassic;
        try
        {
            var provider = new InMemoryPersistenceContextProvider();
            using (var context = provider.CreateNewContext())
            {
                var gameConfig = context.CreateNew<GameConfiguration>();

                var market = context.CreateNew<PlugInConfiguration>();
                market.TypeId = typeof(MarketPlugIn).GUID;
                market.IsActive = true;
                market.CustomConfiguration = JsonSerializer.Serialize(new MarketConfiguration { ClassicOptIn = classicOptIn });
                gameConfig.PlugInConfigurations.Add(market);

                var escrow = context.CreateNew<PlugInConfiguration>();
                escrow.TypeId = typeof(EscrowContractsPlugIn).GUID;
                escrow.IsActive = true;
                escrow.CustomConfiguration = JsonSerializer.Serialize(new EscrowConfiguration { Enabled = true, ClassicOptIn = classicOptIn });
                gameConfig.PlugInConfigurations.Add(escrow);

                var vip = context.CreateNew<PlugInConfiguration>();
                vip.TypeId = typeof(VipPlugIn).GUID;
                vip.IsActive = true;
                vip.CustomConfiguration = JsonSerializer.Serialize(new VipConfiguration { Enabled = true, ClassicOptIn = classicOptIn });
                gameConfig.PlugInConfigurations.Add(vip);

                await context.SaveChangesAsync().ConfigureAwait(false);
            }

            var gate = new Mock<IHubFeatureGate>();
            gate.Setup(g => g.IsFeatureAllowed(It.IsAny<string>())).Returns(true);
            gate.Setup(g => g.IsFeatureClosing(It.IsAny<string>())).Returns<string>(id => marketClosing && id == "payments-vip:market");

            var controller = new WebsiteController(
                new Dictionary<int, IGameServer>(),
                persistence: provider,
                featureGate: gate.Object);

            var result = await controller.GetGuideFeaturesAsync(CancellationToken.None).ConfigureAwait(false) as OkObjectResult;
            Assert.That(result, Is.Not.Null);

            using var doc = JsonDocument.Parse(JsonSerializer.Serialize(result!.Value));
            var features = doc.RootElement.GetProperty("features");
            var expectedOn = !isClassic || classicOptIn;
            Assert.Multiple(() =>
            {
                Assert.That(features.GetProperty("market").GetBoolean(), Is.EqualTo(expectedOn && !marketClosing));
                Assert.That(features.GetProperty("escrow").GetBoolean(), Is.EqualTo(expectedOn));
                Assert.That(features.GetProperty("vip").GetBoolean(), Is.EqualTo(expectedOn));
            });
        }
        finally
        {
            ClassicRules.ActiveOverride = previousOverride;
        }
    }
}
