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

        // The golden invasion has these five, although no version is recorded for them (owner, 25 Dec 2026).
        short[] goldenMonsters = [78, 80, 81, 82, 83];
        var activeUnknownMonsters = config.Monsters
            .Where(m => !goldenMonsters.Contains(m.Number))
            .Where(m => m.IsActive && (m.IntroducedIn == GameVersion.Unknown || m.IntroducedIn > GameVersion.Version097d))
            .Select(m => $"{m.Number} {m.Designation} ({m.IntroducedIn})")
            .ToList();

        Assert.Multiple(() =>
        {
            Assert.That(activeUnknownItems, Is.Empty, "Unknown or post-0.97d items must start inactive: " + string.Join(", ", activeUnknownItems.Take(20)));
            Assert.That(activeUnknownMonsters, Is.Empty, "Unknown or post-0.97d monsters must start inactive: " + string.Join(", ", activeUnknownMonsters.Take(20)));
            Assert.That(config.Monsters.Where(m => goldenMonsters.Contains(m.Number) && m.IsActive).Select(m => m.Number), Is.EquivalentTo(goldenMonsters), "The monsters of the golden invasion must be active.");
            Assert.That(config.Items.Any(i => i.IsActive && i.IntroducedIn > GameVersion.Unknown && i.IntroducedIn <= GameVersion.Version097d), Is.True, "Core 0.97d items must stay active.");
            Assert.That(config.Monsters.Any(m => m.IsActive && m.IntroducedIn > GameVersion.Unknown && m.IntroducedIn <= GameVersion.Version097d), Is.True, "Core 0.97d monsters must stay active.");
        });
    }

    /// <summary>
    /// The ticket ingredients of closed events don't drop, the strongest monsters drop the ones of the highest open event,
    /// and Devil Square 3 and 4 have no empty places.
    /// </summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task ClosedEventsDropNoTicketsAndDevilSquaresAreFullAsync()
    {
        var contextProvider = new InMemoryPersistenceContextProvider();
        var initializer = new Version097d.DataInitialization(contextProvider, new NullLoggerFactory());
        await initializer.CreateInitialDataAsync(1, true).ConfigureAwait(false);

        using var context = contextProvider.CreateNewContext();
        var config = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();

        AssertEventData(config);
    }

    /// <summary>
    /// An existing Classic database gets the same data by the update, a second run changes nothing, and a monster which the
    /// host has chosen stays.
    /// </summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task ExistingClassicDatabasesGetTheEventDataAsync()
    {
        var contextProvider = new InMemoryPersistenceContextProvider();
        var initializer = new Version097d.DataInitialization(contextProvider, new NullLoggerFactory());
        await initializer.CreateInitialDataAsync(1, true).ConfigureAwait(false);

        using var context = contextProvider.CreateNewContext();
        var config = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();
        var update = new HNMO.Persistence.Initialization.Updates.ClassicEventDropsAndMonstersUpdatePlugIn();
        Assert.That(
            (await context.GetAsync<ConfigurationUpdate>().ConfigureAwait(false)).Any(entry => entry.Key == update.Key),
            Is.True,
            "a new database needs no update");

        // The state of a database before the update:
        var formerDrops = new (byte Group, short Number, byte HighestLevel, byte[] Levels)[]
        {
            (14, 17, 4, [70, 80, 90]), (14, 18, 4, [70, 80, 90]), (13, 16, 6, [84, 95]), (13, 17, 6, [84, 95]),
        };
        foreach (var (group, number, highestLevel, levels) in formerDrops)
        {
            var item = config.Items.Single(i => i.Group == group && i.Number == number);
            var previous = config.DropItemGroups.Single(g => g.PossibleItems.Contains(item) && g.ItemLevel == highestLevel);
            foreach (var level in levels)
            {
                previous.MaximumMonsterLevel = (byte)(level - 1);
                var added = context.CreateNew<DropItemGroup>();
                added.ItemLevel = (byte)(previous.ItemLevel!.Value + 1);
                added.MinimumMonsterLevel = level;
                added.PossibleItems.Add(item);
                config.DropItemGroups.Add(added);
                foreach (var map in config.Maps)
                {
                    map.DropItemGroups.Add(added);
                }

                previous = added;
            }
        }

        SpawnOf(config, 3, 34).MonsterDefinition = config.Monsters.Single(m => m.Number == 180);
        var chosenByHost = config.Monsters.Single(m => m.Number == 70);
        var hostSpawn = SpawnOf(config, 4, 69);
        hostSpawn.MonsterDefinition = chosenByHost;

        await update.ApplyUpdateAsync(context, config).ConfigureAwait(false);
        await update.ApplyUpdateAsync(context, config).ConfigureAwait(false);

        Assert.That(hostSpawn.MonsterDefinition, Is.SameAs(chosenByHost));
        hostSpawn.MonsterDefinition = config.Monsters.Single(m => m.Number == 69);
        AssertEventData(config);
    }

    private static MonsterSpawnArea SpawnOf(GameConfiguration config, int devilSquare, short monster) =>
        config.Maps.Single(m => m.Number == 9 && m.Discriminator == devilSquare).MonsterSpawns.Single(s => s.MonsterDefinition!.Number == monster);

    private static void AssertEventData(GameConfiguration config)
    {
        Assert.Multiple(() =>
        {
            foreach (var (group, number, highestLevel) in new[] { (14, 17, 4), (14, 18, 4), (13, 16, 6), (13, 17, 6) })
            {
                var drops = config.DropItemGroups
                    .Where(g => g.PossibleItems.Any(i => i.Group == group && i.Number == number))
                    .OrderBy(g => g.ItemLevel)
                    .ToList();
                Assert.That(drops.Select(g => (int)g.ItemLevel!.Value), Is.EqualTo(Enumerable.Range(1, highestLevel)), $"{group}-{number}");
                Assert.That(drops[^1].MaximumMonsterLevel, Is.Null, $"{group}-{number}: the strongest monsters");
                Assert.That(drops.SkipLast(1).All(g => g.MaximumMonsterLevel is not null), Is.True, $"{group}-{number}: the other monsters");
            }

            Assert.That(
                config.Maps.SelectMany(m => m.DropItemGroups).All(g => config.DropItemGroups.Contains(g)),
                Is.True,
                "no map keeps a removed drop");

            foreach (var map in config.Maps.Where(m => m.Number == 9 && m.Discriminator is >= 1 and <= 4))
            {
                Assert.That(
                    map.MonsterSpawns.Where(s => s.MonsterDefinition is not { IsActive: true }).Select(s => s.MonsterDefinition?.Number),
                    Is.Empty,
                    $"Devil Square {map.Discriminator}");
            }

            Assert.That(SpawnOf(config, 3, 34).Quantity, Is.EqualTo(35), "Cursed Wizard in Devil Square 3");
            Assert.That(SpawnOf(config, 4, 69).Quantity, Is.EqualTo(35), "Alquamos in Devil Square 4");
        });
    }
}
