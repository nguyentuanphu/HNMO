// <copyright file="RaklionWaitingTimeTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Globalization;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.Raklion;
using HNMO.PlugIns;

/// <summary>
/// Tests that the waiting time of the hatchery after a battle survives a restart of the server.
/// Season 6.3 and Season 9 use the same event and map numbers.
/// </summary>
[TestFixture]
public class RaklionWaitingTimeTest
{
    /// <summary>
    /// The waiting time goes on after a restart, also when the host changed its length in the meantime.
    /// </summary>
    [Test]
    public async Task ARestartDuringTheWaitKeepsTheEndAsync()
    {
        var gameContext = CreateGameContext(true);
        using (var before = new RaklionContext(gameContext, new RaklionEventDefinition()))
        {
            await before.InitializeAsync().ConfigureAwait(false);
            await EventTestHelper.CallAsync(before, "EndBattleAsync", true).ConfigureAwait(false);
            Assert.That(before.RemainingTime, Is.EqualTo(TimeSpan.FromHours(12)).Within(TimeSpan.FromMinutes(1)));
        }

        var stored = GetStored(gameContext);
        stored.HatcheryOpenDelay = TimeSpan.FromHours(1);
        using var after = new RaklionContext(gameContext, stored);
        await after.InitializeAsync().ConfigureAwait(false);
        await after.TickAsync().ConfigureAwait(false);

        Assert.That(after.State, Is.EqualTo(RaklionState.Notify4));
        Assert.That(after.CanEnterHatchery, Is.False);
        Assert.That(after.RemainingTime, Is.EqualTo(TimeSpan.FromHours(12)).Within(TimeSpan.FromMinutes(1)));
    }

    /// <summary>
    /// The hatchery opens as before when the waiting time is over, when there is none, or when the value can't be read.
    /// </summary>
    /// <param name="value">The stored value.</param>
    [TestCase(null)]
    [TestCase("")]
    [TestCase("not a time")]
    [TestCase("2020-01-01T00:00:00.0000000Z")]
    public async Task TheHatcheryOpensWithoutARunningWaitAsync(string? value)
    {
        using var context = new RaklionContext(CreateGameContext(true), new RaklionEventDefinition { HatcheryClosedUntilUtc = value });
        await context.InitializeAsync().ConfigureAwait(false);
        await context.TickAsync().ConfigureAwait(false);

        Assert.That(context.CanEnterHatchery, Is.True);
    }

    /// <summary>
    /// Saving other settings while the wait runs keeps the end, also with a page which was opened before the battle ended.
    /// </summary>
    [Test]
    public async Task SavingOtherSettingsKeepsTheEndAsync()
    {
        var gameContext = CreateGameContext(true);
        using var context = new RaklionContext(gameContext, new RaklionEventDefinition());
        await context.InitializeAsync().ConfigureAwait(false);
        await EventTestHelper.CallAsync(context, "EndBattleAsync", true).ConfigureAwait(false);
        var end = GetStored(gameContext).HatcheryClosedUntilUtc;
        Assert.That(end, Is.Not.Null);

        var saved = new RaklionEventDefinition { SpiderEggNotifyCount = 7 };
        gameContext.Configuration.PlugInConfigurations
            .First(c => c.TypeId == typeof(RaklionPlugIn).GUID)
            .SetConfiguration(saved, gameContext.PlugInManager.CustomConfigReferenceHandler);
        context.UpdateDefinition(saved);
        await context.TickAsync().ConfigureAwait(false);

        Assert.That(context.CanEnterHatchery, Is.False);
        Assert.That(GetStored(gameContext).HatcheryClosedUntilUtc, Is.EqualTo(end));
        Assert.That(GetStored(gameContext).SpiderEggNotifyCount, Is.EqualTo(7));
    }

    /// <summary>
    /// The end of the waiting time, here by the command of a game master, opens the hatchery and clears the stored value.
    /// </summary>
    [Test]
    public async Task TheEndOfTheWaitClearsTheStoredValueAsync()
    {
        var gameContext = CreateGameContext(true);
        var definition = new RaklionEventDefinition { HatcheryClosedUntilUtc = DateTime.UtcNow.AddHours(5).ToString("O", CultureInfo.InvariantCulture) };
        using var context = new RaklionContext(gameContext, definition);
        await context.InitializeAsync().ConfigureAwait(false);
        context.SkipWaitingTime();
        await context.TickAsync().ConfigureAwait(false);
        await context.TickAsync().ConfigureAwait(false);

        Assert.That(context.CanEnterHatchery, Is.True);
        Assert.That(definition.HatcheryClosedUntilUtc, Is.Null);
        Assert.That(GetStored(gameContext).HatcheryClosedUntilUtc, Is.Null);
    }

    /// <summary>
    /// Nothing starts in a season without the event, like the Arena.
    /// </summary>
    [Test]
    public async Task NothingStartsWithoutTheEventAsync()
    {
        var definition = new RaklionEventDefinition { HatcheryClosedUntilUtc = DateTime.UtcNow.AddHours(5).ToString("O", CultureInfo.InvariantCulture) };
        using var context = new RaklionContext(CreateGameContext(false), definition);
        await context.InitializeAsync().ConfigureAwait(false);
        await context.TickAsync().ConfigureAwait(false);

        Assert.That(context.State, Is.EqualTo(RaklionState.End));
        Assert.That(context.IsEventRunning, Is.False);
    }

    private static GameContext CreateGameContext(bool hasEvent)
    {
        var gameContext = (GameContext)GameContextTestHelper.CreateGameContext();
        gameContext.Configuration.PlugInConfigurations.Add(new HNMO.Persistence.BasicModel.PlugInConfiguration { TypeId = typeof(RaklionPlugIn).GUID, IsActive = true });
        if (hasEvent)
        {
            EventTestHelper.AddMap(gameContext.Configuration, 57);
            var hatchery = EventTestHelper.AddMap(gameContext.Configuration, 58);
            EventTestHelper.AddWaveSpawn(hatchery, 460, new RaklionEventDefinition().SpiderEggWaveNumber);
            EventTestHelper.AddWaveSpawn(hatchery, 459, new RaklionEventDefinition().SelupanWaveNumber);
        }

        return gameContext;
    }

    private static RaklionEventDefinition GetStored(IGameContext gameContext)
    {
        return gameContext.Configuration.PlugInConfigurations
            .First(c => c.TypeId == typeof(RaklionPlugIn).GUID)
            .GetConfiguration<RaklionEventDefinition>(gameContext.PlugInManager.CustomConfigReferenceHandler) ?? new RaklionEventDefinition();
    }
}
