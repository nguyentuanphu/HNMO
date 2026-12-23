// <copyright file="Version097dDataInitializationTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using System.Linq;
using System.Threading.Tasks;
using HNMO.DataModel.Configuration;
using HNMO.Persistence.InMemory;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>
/// Verifies that <see cref="Version097d.DataInitialization"/> seeds an isolated Classic 0.97d
/// <see cref="GameConfiguration"/> enforcing 0.97d caps, 4 classic classes (+ evolutions),
/// classic Blood Castle 1-6 / Devil Square 1-4 events, and Classic-only maps.
/// </summary>
[TestFixture]
internal class Version097dDataInitializationTests
{
    /// <summary>Classic 0.97d seed restricts classes, levels, maps, and mini-games cleanly.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Version097dInitializerAppliesClassicRestrictionsAsync()
    {
        var contextProvider = new InMemoryPersistenceContextProvider();
        var initializer = new Version097d.DataInitialization(contextProvider, new NullLoggerFactory());
        await initializer.CreateInitialDataAsync(1, true).ConfigureAwait(false);

        using var context = contextProvider.CreateNewContext();
        var config = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();

        Assert.Multiple(() =>
        {
            Assert.That(Version097d.DataInitialization.Id, Is.EqualTo("0.97d"));
            Assert.That(config.MaximumLevel, Is.EqualTo(350));
            Assert.That(config.MaximumMasterLevel, Is.EqualTo(0));
            Assert.That(config.MasterExperienceRate, Is.EqualTo(0f));

            var activeClasses = config.CharacterClasses.Where(c => c.IsActive).Select(c => c.Number).ToList();
            Assert.That(activeClasses, Is.Not.Empty);
            // DL (16/17), SUM (20/21/22), RF (24/25), GL/RW/etc. must not be active in Classic 0.97d.
            Assert.That(activeClasses.Any(n => n >= 16), Is.False, "Post-0.97d character classes must stay inactive.");

            var activeMiniGames = config.MiniGameDefinitions.Where(m => m.IsActive).ToList();
            Assert.That(activeMiniGames, Is.Not.Empty);
            Assert.That(
                activeMiniGames.All(m =>
                    (m.Type == MiniGameType.BloodCastle && m.GameLevel is >= 1 and <= 6)
                    || (m.Type == MiniGameType.DevilSquare && m.GameLevel is >= 1 and <= 4)),
                Is.True,
                "Only Blood Castle 1-6 and Devil Square 1-4 may be active in 0.97d.");

            var bc6 = activeMiniGames.Single(m => m.Type == MiniGameType.BloodCastle && m.GameLevel == 6);
            Assert.That(bc6.MinimumCharacterLevel, Is.EqualTo(281));
            Assert.That(bc6.MinimumSpecialCharacterLevel, Is.EqualTo(261));
            Assert.That(bc6.MaximumCharacterLevel, Is.EqualTo(350));
            Assert.That(bc6.MaximumSpecialCharacterLevel, Is.EqualTo(350));

            var ds4 = activeMiniGames.Single(m => m.Type == MiniGameType.DevilSquare && m.GameLevel == 4);
            Assert.That(ds4.MinimumCharacterLevel, Is.EqualTo(231));
            Assert.That(ds4.MinimumSpecialCharacterLevel, Is.EqualTo(211));
            Assert.That(ds4.MaximumCharacterLevel, Is.EqualTo(350));
            Assert.That(ds4.MaximumSpecialCharacterLevel, Is.EqualTo(350));

            var castleSiegePlugIn = config.PlugInConfigurations
                .Single(p => p.TypeId == typeof(HNMO.GameLogic.CastleSiege.CastleSiegePlugIn).GUID);
            Assert.That(castleSiegePlugIn.IsActive, Is.False, "CastleSiegePlugIn must be inactive by default in 0.97d.");

            var activeMaps = config.Maps.Where(m => m.IsActive).Select(m => m.Number).ToHashSet();
            Assert.That(activeMaps, Does.Contain((short)0), "Lorencia active");
            Assert.That(activeMaps, Does.Contain((short)2), "Devias active");
            Assert.That(activeMaps, Does.Contain((short)3), "Noria active");
            Assert.That(activeMaps, Does.Not.Contain((short)34), "Crywolf inactive");
            Assert.That(activeMaps, Does.Not.Contain((short)51), "Elbeland inactive");
            Assert.That(activeMaps, Does.Not.Contain((short)91), "Acheron inactive");
        });
    }

    /// <summary>
    /// The crafting additions of Season 6 stay out of Classic: no Lord's Mix or Gladiator's Honor for players, while the
    /// fruits, which Classic has, keep the chances of their levels.
    /// </summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Version097dHasOnlyTheFruitLevelsOfTheCraftingAdditionsAsync()
    {
        var contextProvider = new InMemoryPersistenceContextProvider();
        await new Version097d.DataInitialization(contextProvider, new NullLoggerFactory()).CreateInitialDataAsync(1, true).ConfigureAwait(false);
        using var context = contextProvider.CreateNewContext();
        var config = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();

        Assert.Multiple(() =>
        {
            Assert.That(config.Monsters.Where(m => m.IsActive).SelectMany(m => m.ItemCraftings).Any(c => c.Number == 18), Is.False, "Lord's Mix");
            Assert.That(config.Items.Any(i => i is { Group: 13, Number: 95, IsActive: true }), Is.False, "Gladiator's Honor");
            var activeCraftings = config.Monsters.Where(m => m.IsActive).SelectMany(m => m.ItemCraftings).ToList();
            var fruits = activeCraftings.Single(c => c.Number == 6 && c.SimpleCraftingSettings is not null).SimpleCraftingSettings!;
            Assert.That(fruits.ResultItemLevelTable?.Values.Select(v => v.Value), Is.EquivalentTo(new[] { 0, 1, 2, 3, 4 }));
        });
    }

    /// <summary>
    /// Fruits of an existing Classic database get the table with the chances of their levels by an update of Classic,
    /// because the updates of Season 6 don't run there. Running it again changes nothing.
    /// </summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task ExistingClassicDatabaseGetsTheFruitLevelTableAsync()
    {
        var contextProvider = new InMemoryPersistenceContextProvider();
        await new Version097d.DataInitialization(contextProvider, new NullLoggerFactory()).CreateInitialDataAsync(1, true).ConfigureAwait(false);
        using var context = contextProvider.CreateNewContext();
        var config = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();
        var settings = config.Monsters.Where(m => m.IsActive).SelectMany(m => m.ItemCraftings).Single(c => c.Number == 6 && c.SimpleCraftingSettings is not null).SimpleCraftingSettings!;
        settings.ResultItemLevelTable = null;
        config.WeightedValueTables.Clear();
        foreach (var result in settings.ResultItems)
        {
            result.RandomMaximumLevel = 0;
        }

        var update = new Updates.ClassicFruitLevelTableUpdatePlugIn();
        await update.ApplyUpdateAsync(context, config).ConfigureAwait(false);
        await update.ApplyUpdateAsync(context, config).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(update.DataInitializationKey, Is.EqualTo(Version097d.DataInitialization.Id));
            Assert.That(config.WeightedValueTables, Has.Count.EqualTo(1));
            Assert.That(settings.ResultItemLevelTable, Is.SameAs(config.WeightedValueTables.Single()));
            Assert.That(settings.ResultItems.Single().RandomMaximumLevel, Is.EqualTo(4));
        });
    }

    /// <summary>
    /// The update of the fruit levels does nothing in a Classic database which has no chaos machine anymore.
    /// </summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task ClassicFruitUpdateSupportsAMissingChaosMachineAsync()
    {
        var contextProvider = new InMemoryPersistenceContextProvider();
        await new Version097d.DataInitialization(contextProvider, new NullLoggerFactory()).CreateInitialDataAsync(1, true).ConfigureAwait(false);
        using var context = contextProvider.CreateNewContext();
        var config = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();
        config.WeightedValueTables.Clear();
        foreach (var machine in config.Monsters.Where(m => m.NpcWindow == NpcWindow.ChaosMachine))
        {
            machine.NpcWindow = NpcWindow.Undefined;
        }

        Assert.That(async () => await new Updates.ClassicFruitLevelTableUpdatePlugIn().ApplyUpdateAsync(context, config).ConfigureAwait(false), Throws.Nothing);
        Assert.That(config.WeightedValueTables, Is.Empty);
    }

    /// <summary>
    /// Unknown-version (<see cref="GameVersion.Unknown"/>) and post-0.97d items and monsters
    /// must start inactive by default in <see cref="Version097d.DataInitialization"/> (C3).
    /// </summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task Version097dInitializerHidesUnknownAndPost097dItemsAndMonstersByDefaultAsync()
    {
        var contextProvider = new InMemoryPersistenceContextProvider();
        var initializer = new Version097d.DataInitialization(contextProvider, new NullLoggerFactory());
        await initializer.CreateInitialDataAsync(1, true).ConfigureAwait(false);

        using var context = contextProvider.CreateNewContext();
        var config = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();

        var activeUnknownItems = config.Items
            .Where(i => i.IsActive && (i.IntroducedIn == GameVersion.Unknown || i.IntroducedIn > GameVersion.Version097d))
            .Select(i => $"{i.Group}:{i.Number} {i.Name} ({i.IntroducedIn})")
            .ToList();
        var activeUnknownMonsters = config.Monsters
            .Where(m => m.IsActive && (m.IntroducedIn == GameVersion.Unknown || m.IntroducedIn > GameVersion.Version097d))
            .Select(m => $"{m.Number} {m.Designation} ({m.IntroducedIn})")
            .ToList();

        Assert.Multiple(() =>
        {
            Assert.That(activeUnknownItems, Is.Empty, "Unknown or post-0.97d items must start inactive: " + string.Join(", ", activeUnknownItems.Take(20)));
            Assert.That(activeUnknownMonsters, Is.Empty, "Unknown or post-0.97d monsters must start inactive: " + string.Join(", ", activeUnknownMonsters.Take(20)));
            Assert.That(config.Items.Any(i => i.IsActive && i.IntroducedIn > GameVersion.Unknown && i.IntroducedIn <= GameVersion.Version097d), Is.True, "Core 0.97d items must stay active.");
            Assert.That(config.Monsters.Any(m => m.IsActive && m.IntroducedIn > GameVersion.Unknown && m.IntroducedIn <= GameVersion.Version097d), Is.True, "Core 0.97d monsters must stay active.");
        });
    }
}
