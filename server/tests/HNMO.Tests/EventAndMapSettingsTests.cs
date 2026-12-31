// <copyright file="EventAndMapSettingsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Globalization;
using System.Reflection;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.GameplayRules;
using HNMO.GameLogic.PlugIns.PeriodicTasks;
using HNMO.GameLogic.PlugIns.SeasonNineEvents;
using HNMO.GameLogic.Views;
using HNMO.Interfaces;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using NUnit.Framework;

/// <summary>
/// Unit tests for Row 32 (Happy Hour end announcement EN/VI), Row 24 (Dark Elf 412 respawn default 3h),
/// and Row 52 (per-map speed multiplier in <see cref="MapRulesPlugIn"/>).
/// </summary>
[TestFixture]
public sealed class EventAndMapSettingsTests
{
    /// <summary>Row 32: HappyHourPlugIn sends localized EN and VI GoldenCenter messages on finish.</summary>
    [Test]
    public async Task HappyHourOnFinished_SendsEnAndViEndMessagesAsync()
    {
        var enPlayer = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        enPlayer.Account!.LanguageIsoCode = "en";
        var enShowMock = Mock.Get(enPlayer.ViewPlugIns.GetPlugIn<IShowMessagePlugIn>()!);

        var viPlayer = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        viPlayer.Account!.LanguageIsoCode = "vi";
        var viShowMock = Mock.Get(viPlayer.ViewPlugIns.GetPlugIn<IShowMessagePlugIn>()!);

        var contextMock = new Mock<IGameContext>();
        contextMock
            .Setup(c => c.ForEachPlayerAsync(It.IsAny<Func<Player, Task>>()))
            .Returns<Func<Player, Task>>(async action =>
            {
                await action(enPlayer).ConfigureAwait(false);
                await action(viPlayer).ConfigureAwait(false);
            });

        var plugin = new HappyHourPlugIn
        {
            Configuration = HappyHourConfiguration.Default,
        };
        var state = new PeriodicTaskGameServerState(contextMock.Object);

        var onFinished = typeof(HappyHourPlugIn).GetMethod("OnFinishedAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var result = (ValueTask)onFinished.Invoke(plugin, [state])!;
        await result.ConfigureAwait(false);

        enShowMock.Verify(p => p.ShowMessageAsync("Happy Hour event has ended!", MessageType.GoldenCenter), Times.Once);
        viShowMock.Verify(p => p.ShowMessageAsync(
            It.Is<string>(s => !string.IsNullOrWhiteSpace(s)),
            MessageType.GoldenCenter), Times.Once);

        var fallbackVi = HNMO.GameLogic.Properties.PlayerMessage.ResourceManager.GetString(
            nameof(HNMO.GameLogic.Properties.PlayerMessage.HappyHourEventHasBeenEnded),
            CultureInfo.GetCultureInfo("vi"));
        Assert.That(fallbackVi, Is.EqualTo("Sự kiện giờ vàng đã kết thúc!"));
    }

    /// <summary>Row 24: Dark Elf 412 respawn defaults to 3 hours (180 minutes) and honors host changes.</summary>
    [Test]
    public void DarkElfRespawn_DefaultsToThreeHours_AndHonorsHostSetting()
    {
        var defaultCfg = new SeasonNineEventsConfiguration();
        Assert.That(defaultCfg.DarkElfRespawnMinutes, Is.EqualTo(180));

        var plugInCfg = new PlugInConfiguration
        {
            TypeId = typeof(SeasonNineEventsPlugIn).GUID,
            IsActive = true,
        };
        plugInCfg.SetConfiguration(defaultCfg, null);
        var manager = new PlugInManager([plugInCfg], new NullLoggerFactory(), null, null);
        var contextMock = new Mock<IGameContext>();
        contextMock.Setup(c => c.PlugInManager).Returns(manager);

        // Disabled or SeasonNineOnly outside S9 -> null (keeps S6.3 10-second definition).
        Assert.That(SeasonNineEventsPlugIn.GetDarkElfRespawnDelay(contextMock.Object), Is.Null);

        var activePlugin = manager.GetActivePlugInsOf<IPeriodicTaskPlugIn>().OfType<SeasonNineEventsPlugIn>().First();
        activePlugin.Configuration!.Enabled = true;
        activePlugin.Configuration.SeasonNineOnly = false;
        Assert.That(SeasonNineEventsPlugIn.GetDarkElfRespawnDelay(contextMock.Object), Is.EqualTo(TimeSpan.FromHours(3)));

        activePlugin.Configuration.DarkElfRespawnMinutes = 45;
        Assert.That(SeasonNineEventsPlugIn.GetDarkElfRespawnDelay(contextMock.Object), Is.EqualTo(TimeSpan.FromMinutes(45)));
    }

    /// <summary>Row 52: Per-map speed defaults to 1.0 (unchanged) and scales delays only when enabled and changed.</summary>
    [Test]
    public void MapRulesSpeedMultiplier_DefaultsToOne_AndScalesWhenEnabled()
    {
        var entry = new MapRuleEntry { MapNumber = 0 };
        Assert.That(entry.SpeedMultiplier, Is.EqualTo(1.0));

        var config = new MapRulesConfiguration
        {
            Enabled = false,
            Rules = [new MapRuleEntry { MapNumber = 0, SpeedMultiplier = 2.0 }],
        };
        var plugInCfg = new PlugInConfiguration
        {
            TypeId = typeof(MapRulesPlugIn).GUID,
            IsActive = true,
        };
        plugInCfg.SetConfiguration(config, null);
        var manager = new PlugInManager([plugInCfg], new NullLoggerFactory(), null, null);
        var featurePlugIns = new FeaturePlugInContainer(manager);
        var contextMock = new Mock<IGameContext>();
        contextMock.Setup(c => c.PlugInManager).Returns(manager);
        contextMock.Setup(c => c.FeaturePlugIns).Returns(featurePlugIns);

        var activePlugin = manager.GetActivePlugInsOf<IExperienceCalculationPlugIn>().OfType<MapRulesPlugIn>().First();
        var map = new GameMap(new GameMapDefinition { Number = 0, TerrainData = new byte[65538] }, TimeSpan.FromSeconds(10), 8);
        var normal = TimeSpan.FromMilliseconds(1000);
        var min = TimeSpan.FromMilliseconds(100);

        // Disabled -> 1.0 (unchanged, and ScaleDelay reads map.MapSpeedMultiplier directly without Observers)
        Assert.That(MapRulesPlugIn.GetSpeedMultiplierOfMap(contextMock.Object, 0), Is.EqualTo(1.0));
        map.MapSpeedMultiplier = MapRulesPlugIn.GetSpeedMultiplierOfMap(contextMock.Object, 0);
        Assert.That(MapRulesPlugIn.ScaleDelay(map, normal, min), Is.EqualTo(normal));

        // Enabled with 2.0x -> 500ms, clamped at minimum
        activePlugin.Configuration!.Enabled = true;
        Assert.That(MapRulesPlugIn.GetSpeedMultiplierOfMap(contextMock.Object, 0), Is.EqualTo(2.0));
        map.MapSpeedMultiplier = MapRulesPlugIn.GetSpeedMultiplierOfMap(contextMock.Object, 0);
        Assert.That(MapRulesPlugIn.ScaleDelay(map, normal, min), Is.EqualTo(TimeSpan.FromMilliseconds(500)));
        Assert.That(MapRulesPlugIn.ScaleDelay(map, TimeSpan.FromMilliseconds(120), min), Is.EqualTo(min));
    }
}
