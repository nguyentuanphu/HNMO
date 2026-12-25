// <copyright file="EventLevelCapsUpdatePlugInTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using HNMO.DataModel.Configuration;
using HNMO.Persistence.Initialization.Updates;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>
/// Verifies that <see cref="IllusionTempleFiveLevelCapUpdatePlugIn"/> and
/// <see cref="ClassicEventLevelCapsUpdatePlugIn"/> upgrade existing databases to the new event caps
/// while preserving minimums and remaining idempotent.
/// </summary>
[TestFixture]
internal class EventLevelCapsUpdatePlugInTests
{
    /// <summary>
    /// Existing Season 6.3 / Season 9 databases with Illusion Temple 5 capped at 399 are updated to 400.
    /// </summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task IllusionTempleFiveLevelCapUpdateUpdatesOldDatabaseAsync()
    {
        var contextProvider = new InMemoryPersistenceContextProvider();
        var initializer = new VersionSeasonSix.DataInitialization(contextProvider, new NullLoggerFactory());
        await initializer.CreateInitialDataAsync(1, true).ConfigureAwait(false);

        using var context = contextProvider.CreateNewContext();
        var gameConfiguration = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();

        var it5 = gameConfiguration.MiniGameDefinitions
            .Single(d => d.Type == MiniGameType.IllusionTemple && d.GameLevel == 5);
        it5.MaximumCharacterLevel = 399;
        it5.MaximumSpecialCharacterLevel = 399;

        var update = new IllusionTempleFiveLevelCapUpdatePlugIn();
        var installedEntry = (await context.GetAsync<ConfigurationUpdate>().ConfigureAwait(false))
            .Single(entry => entry.Key == update.Key);
        installedEntry.Version = 0;

        var service = CreateUpdateService(contextProvider, update);
        var mandatory = await service.DetermineMandatoryUpdatesAsync().ConfigureAwait(false);
        Assert.That(mandatory.Select(u => u.Key), Does.Contain(update.Key));

        await update.ApplyUpdateAsync(context, gameConfiguration).ConfigureAwait(false);
        await update.ApplyUpdateAsync(context, gameConfiguration).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(it5.MinimumCharacterLevel, Is.EqualTo(381));
            Assert.That(it5.MinimumSpecialCharacterLevel, Is.EqualTo(381));
            Assert.That(it5.MaximumCharacterLevel, Is.EqualTo(400));
            Assert.That(it5.MaximumSpecialCharacterLevel, Is.EqualTo(400));
        });
    }

    /// <summary>
    /// Existing Classic 0.97d databases with old BC6 (330/310) and DS4 (280/260) caps are updated to 350,
    /// leaving Classic minimums untouched.
    /// </summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task ClassicEventLevelCapsUpdateUpdatesOldDatabaseAsync()
    {
        var contextProvider = new InMemoryPersistenceContextProvider();
        var initializer = new Version097d.DataInitialization(contextProvider, new NullLoggerFactory());
        await initializer.CreateInitialDataAsync(1, true).ConfigureAwait(false);

        using var context = contextProvider.CreateNewContext();
        var gameConfiguration = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();

        var bc6 = gameConfiguration.MiniGameDefinitions
            .Single(d => d.Type == MiniGameType.BloodCastle && d.GameLevel == 6);
        bc6.MaximumCharacterLevel = 330;
        bc6.MaximumSpecialCharacterLevel = 310;

        var ds4 = gameConfiguration.MiniGameDefinitions
            .Single(d => d.Type == MiniGameType.DevilSquare && d.GameLevel == 4);
        ds4.MaximumCharacterLevel = 280;
        ds4.MaximumSpecialCharacterLevel = 260;

        var update = new ClassicEventLevelCapsUpdatePlugIn();
        var installedEntry = (await context.GetAsync<ConfigurationUpdate>().ConfigureAwait(false))
            .Single(entry => entry.Key == update.Key);
        installedEntry.Version = 0;

        var service = CreateUpdateService(contextProvider, update);
        var mandatory = await service.DetermineMandatoryUpdatesAsync().ConfigureAwait(false);
        Assert.That(mandatory.Select(u => u.Key), Does.Contain(update.Key));

        await update.ApplyUpdateAsync(context, gameConfiguration).ConfigureAwait(false);
        await update.ApplyUpdateAsync(context, gameConfiguration).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(bc6.MinimumCharacterLevel, Is.EqualTo(281));
            Assert.That(bc6.MinimumSpecialCharacterLevel, Is.EqualTo(261));
            Assert.That(bc6.MaximumCharacterLevel, Is.EqualTo(350));
            Assert.That(bc6.MaximumSpecialCharacterLevel, Is.EqualTo(350));

            Assert.That(ds4.MinimumCharacterLevel, Is.EqualTo(231));
            Assert.That(ds4.MinimumSpecialCharacterLevel, Is.EqualTo(211));
            Assert.That(ds4.MaximumCharacterLevel, Is.EqualTo(350));
            Assert.That(ds4.MaximumSpecialCharacterLevel, Is.EqualTo(350));
        });
    }

    private static DataUpdateService CreateUpdateService(IPersistenceContextProvider contextProvider, IConfigurationUpdatePlugIn update)
    {
        var manager = new PlugInManager(null, new NullLoggerFactory(), null, null);
        manager.RegisterPlugInAtPlugInPoint<IConfigurationUpdatePlugIn>(update);
        return new DataUpdateService(contextProvider, manager);
    }
}
