// <copyright file="WorldBossExtraPrizePagesTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlugIns.WorldBosses;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.Components.EasyForm;

/// <summary>
/// Verifies that <see cref="EventScheduleBook"/> exposes <see cref="WorldBossDefinition.ExtraPrize"/> on Timetable.
/// </summary>
[TestFixture]
public class WorldBossExtraPrizePagesTests
{
    /// <summary>
    /// Verifies world bosses in Timetable expose ExtraPrize with winner choice and hide it in Arena.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TimetableExposesWorldBossExtraPrizeAndHidesInArenaAsync()
    {
        var persistence = new InMemoryPersistenceContextProvider();
        GameConfiguration game;
        using (var context = persistence.CreateNewContext())
        {
            game = context.CreateNew<GameConfiguration>();
            var monster = context.CreateNew<MonsterDefinition>();
            monster.Number = 561;
            monster.Designation = "Medusa";
            game.Monsters.Add(monster);

            var cfg = context.CreateNew<PlugInConfiguration>();
            cfg.TypeId = typeof(WorldBossesPlugIn).GUID;
            cfg.IsActive = true;
            cfg.SetConfiguration(
                new WorldBossesConfiguration
                {
                    Bosses =
                    [
                        new WorldBossDefinition
                        {
                            Id = "medusa",
                            NameEn = "Medusa",
                            NameVi = "Medusa",
                            MonsterNumber = 561,
                            Enabled = true,
                        },
                    ],
                },
                null);
            game.PlugInConfigurations.Add(cfg);
            await context.SaveChangesAsync().ConfigureAwait(false);
        }

        var book = new EventScheduleBook(persistence, game, "UTC");
        await book.LoadAsync().ConfigureAwait(false);
        var entry = book.Events.Single(e => e.Id == "boss-medusa");
        Assert.That(entry.ExtraPrize, Is.Not.Null);
        Assert.That(entry.ExtraPrize!.Enabled, Is.False);
        Assert.That(entry.HasWinnerChoice, Is.True);

        EventScheduleBook.IsArenaForTests.Value = true;
        try
        {
            var arenaBook = new EventScheduleBook(persistence, game, "UTC");
            await arenaBook.LoadAsync().ConfigureAwait(false);
            var arenaEntry = arenaBook.Events.Single(e => e.Id == "boss-medusa");
            Assert.That(arenaEntry.ExtraPrize, Is.Null);
        }
        finally
        {
            EventScheduleBook.IsArenaForTests.Value = null;
        }
    }
}
