// <copyright file="ClassicRealmFeatureTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using HNMO.GameLogic.MuHelper;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.SeasonNineSystems;
using HNMO.GameServer;
using HNMO.GameServer.RemoteView;
using HNMO.Interfaces;
using HNMO.Network.PlugIns;

/// <summary>
/// Regression tests for Classic 0.97d independent realm wiring: <c>+300</c> port offset, <c>_classic</c> DB naming,
/// <see cref="HostSettings.ClassicEnabled"/> default-off compatibility, <c>[MinimumClient(0, 97)]</c> VIP support,
/// and <see cref="SeasonNineSystemsPlugIn.BuildRealmClientStateJson"/> v2 feature flags.
/// </summary>
[TestFixture]
public sealed class ClassicRealmFeatureTests
{
    /// <summary>
    /// Verifies Classic 0.97d constants, <c>+300</c> port offset, <c>_classic</c> DB naming,
    /// and that <see cref="HostSettings.ClassicEnabled"/> defaults to <see langword="false"/>.
    /// </summary>
    [Test]
    public void SeasonDescriptorAndHostSettingsPreserveDefaultCompatibility()
    {
        var defaults = new HostSettings();
        var descriptor = HnmoSeasonInstance.Describe(HnmoSeasonInstance.Classic);

        Assert.Multiple(() =>
        {
            Assert.That(defaults.ClassicEnabled, Is.False);
            Assert.That(HnmoSeasonInstance.IsEnabled(defaults, HnmoSeasonInstance.Classic), Is.False);
            Assert.That(HnmoSeasonInstance.ClassicPortOffset, Is.EqualTo(300));
            Assert.That(HnmoSeasonInstance.PortOffsetFor(HnmoSeasonInstance.Classic), Is.EqualTo(300));
            Assert.That(HnmoSeasonInstance.AdminPortOffsetFor(HnmoSeasonInstance.Classic), Is.EqualTo(3));
            Assert.That(descriptor.ShortBadge, Is.EqualTo("0.97d"));
            Assert.That(descriptor.IsSecondary, Is.True);
            Assert.That(HnmoSeasonInstance.DatabaseNameFor(HnmoSeasonInstance.Classic, "hnmo"), Is.EqualTo("hnmo_classic"));
            Assert.That(HnmoSeasonInstance.SharedDatabaseName("hnmo_classic"), Is.EqualTo("hnmo"));
            Assert.That(ClassicRules.MaximumLevel, Is.EqualTo(350));
            Assert.That(DatabaseConnectionLimits.ProgramsPerServer, Is.EqualTo(4));
            Assert.That(
                DatabaseConnectionLimits.AllProgramsConnections,
                Is.LessThanOrEqualTo(DatabaseConnectionLimits.ServerMaxConnections - DatabaseConnectionLimits.ReservedConnections));
        });

        HnmoSeasonInstance.SetEnabled(defaults, HnmoSeasonInstance.Classic, true);
        Assert.That(defaults.ClassicEnabled, Is.True);
        Assert.That(HnmoSeasonInstance.IsEnabled(defaults, HnmoSeasonInstance.Classic), Is.True);
    }

    /// <summary>
    /// Verifies both VIP packet/view plugins allow client version <c>0.97</c> so Classic 0.97d players can use VIP.
    /// </summary>
    [Test]
    public void VipRequestAndViewPlugInsUnlockZeroPointNinetySevenClients()
    {
        var requestHandlerType = typeof(HnmoVipViewPlugIn).Assembly
            .GetType("HNMO.GameServer.MessageHandler.HnmoVipRequestHandlerPlugIn", throwOnError: true)!;

        foreach (var type in new[] { typeof(HnmoVipViewPlugIn), requestHandlerType })
        {
            var attr = type.GetCustomAttributesData()
                .Single(d => d.AttributeType == typeof(MinimumClientAttribute));
            var major = Convert.ToInt32(attr.ConstructorArguments[0].Value);
            var minor = Convert.ToInt32(attr.ConstructorArguments[1].Value);
            Assert.Multiple(() =>
            {
                Assert.That(major, Is.EqualTo(0), type.Name);
                Assert.That(minor, Is.EqualTo(97), type.Name);
            });
        }
    }

    /// <summary>
    /// Verifies <see cref="SeasonNineSystemsPlugIn.BuildRealmClientStateJson"/> emits v2 payload and reflects
    /// <see cref="MuHelperConfiguration.Enabled"/> changes cleanly.
    /// </summary>
    [Test]
    public void BuildRealmClientStateJsonReflectsMuHelperEnabledAndMasterCap()
    {
        var gameContext = GameContextTestHelper.CreateGameContext(maximumLevel: 350);
        var muHelper = gameContext.FeaturePlugIns.GetPlugIn<MuHelperFeaturePlugIn>()!;
        muHelper.Configuration ??= new MuHelperConfiguration();

        Assert.That(muHelper.Configuration.Enabled, Is.True, "Existing S6/S9 setups keep MU Helper enabled by default.");

        using (var docDefault = JsonDocument.Parse(SeasonNineSystemsPlugIn.BuildRealmClientStateJson(gameContext)))
        {
            var root = docDefault.RootElement;
            Assert.Multiple(() =>
            {
                Assert.That(root.GetProperty("v").GetInt32(), Is.EqualTo(2));
                Assert.That(root.GetProperty("season").GetString(), Is.EqualTo(HnmoSeasonInstance.SeasonSix));
                Assert.That(root.GetProperty("isClassic").GetBoolean(), Is.False);
                Assert.That(root.GetProperty("muHelper").GetBoolean(), Is.True);
                Assert.That(root.GetProperty("masterLevel").GetBoolean(), Is.False);
                Assert.That(root.GetProperty("sdShield").GetBoolean(), Is.True);
                Assert.That(root.GetProperty("sockets").GetBoolean(), Is.True);
            });
        }

        muHelper.Configuration.Enabled = false;
        using var docDisabled = JsonDocument.Parse(SeasonNineSystemsPlugIn.BuildRealmClientStateJson(gameContext));
        Assert.That(docDisabled.RootElement.GetProperty("muHelper").GetBoolean(), Is.False);
    }
}
