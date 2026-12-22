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
    /// must start inactive by default in <see cref="Version097d.DataInitialization"/> (C3), except the content
    /// which belongs to Classic anyway: some of 0.97p, and some of an unknown version which the owner chose.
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
        var expectedItems = new[]
        {
            "4:19 Great Reign Crossbow (Version097p)", "15:16 Scroll of Decay (Version097p)", "15:17 Scroll of Ice Storm (Version097p)", "15:18 Scroll of Nova (Version097p)",
            "13:20 Wizard's Ring (Unknown)", "13:21 Ring of Fire (Unknown)", "13:22 Ring of Earth (Unknown)", "13:23 Ring of Wind (Unknown)", "13:24 Ring of Magic (Unknown)",
            "13:25 Pendant of Ice (Unknown)", "13:26 Pendant of Wind (Unknown)", "13:27 Pendant of Water (Unknown)", "13:28 Pendant of Ability (Unknown)",
        };
        var expectedMonsters = new[]
        {
            "229 Marlon (Version097p)", "230 Alex (Unknown)", "231 Thompson the Merchant (Unknown)",
            "78 Golden Goblin (Unknown)", "80 Golden Lizard King (Unknown)", "81 Golden Vepar (Unknown)", "82 Golden Tantallos (Unknown)", "83 Golden Wheel (Unknown)",
        };

        Assert.Multiple(() =>
        {
            Assert.That(activeUnknownItems, Is.EquivalentTo(expectedItems), "Unknown or other post-0.97d items must start inactive: " + string.Join(", ", activeUnknownItems.Take(20)));
            Assert.That(activeUnknownMonsters, Is.EquivalentTo(expectedMonsters), "Unknown or other post-0.97d monsters must start inactive: " + string.Join(", ", activeUnknownMonsters.Take(20)));
            Assert.That(config.Items.Any(i => i.IsActive && i.IntroducedIn > GameVersion.Unknown && i.IntroducedIn <= GameVersion.Version097d), Is.True, "Core 0.97d items must stay active.");
            Assert.That(config.Monsters.Any(m => m.IsActive && m.IntroducedIn > GameVersion.Unknown && m.IntroducedIn <= GameVersion.Version097d), Is.True, "Core 0.97d monsters must stay active.");
        });
    }
}
