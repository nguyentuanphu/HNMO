// <copyright file="QuestKillsDataTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using Microsoft.Extensions.Logging.Abstractions;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Quests;
using HNMO.Persistence.Initialization.Updates;
using HNMO.Persistence.InMemory;

/// <summary>Tests for the monsters which quests of the groups 15 and 18 ask for.</summary>
[TestFixture]
internal class QuestKillsDataTest
{
    /// <summary>
    /// A new database has the right monsters and counts, the update gives them to an existing one, and a requirement
    /// which the host changed stays.
    /// </summary>
    /// <param name="isClassic">Whether it's a Classic database.</param>
    /// <returns>A task.</returns>
    [TestCase(false)]
    [TestCase(true)]
    public async Task QuestsAskForTheRightMonstersAsync(bool isClassic)
    {
        var (context, configuration) = await CreateAsync(isClassic).ConfigureAwait(false);
        using var _ = context;
        var quests = configuration.Monsters.SelectMany(m => m.Quests).Where(q => q.Group is 15 or 18).Distinct().ToList();
        AssertRight();

        foreach (var (group, number, old, @new) in QuestKillsUpdatePlugInBase.Changes)
        {
            foreach (var quest in QuestsOf(group, number))
            {
                var kills = @new.Select(n => quest.RequiredMonsterKills.Single(k => k.Monster!.Number == n.Monster)).ToList();
                for (var i = 0; i < kills.Count; i++)
                {
                    if (i >= old.Length)
                    {
                        quest.RequiredMonsterKills.Remove(kills[i]);
                        continue;
                    }

                    kills[i].Monster = configuration.Monsters.Single(m => m.Number == old[i].Monster);
                    kills[i].MinimumNumber = old[i].Count;
                }
            }
        }

        var ofTheHost = QuestsOf(18, 57).First().RequiredMonsterKills.Single();
        ofTheHost.MinimumNumber = 7;
        var alsoOfTheHost = QuestsOf(15, 36).First().RequiredMonsterKills.Single(k => k.Monster!.Number == 18);
        alsoOfTheHost.MinimumNumber = 1;
        QuestKillsUpdatePlugInBase update = isClassic ? new QuestKillsUpdatePlugIn097d() : new QuestKillsUpdatePlugInSeason6();
        await update.ApplyUpdateAsync(context, configuration).ConfigureAwait(false);
        await update.ApplyUpdateAsync(context, configuration).ConfigureAwait(false);

        Assert.That(ofTheHost.MinimumNumber, Is.EqualTo(7));
        Assert.That(QuestsOf(15, 36).First().RequiredMonsterKills, Has.Count.EqualTo(2), "a quest which the host changed gets no new monster");
        ofTheHost.MinimumNumber = 50;
        alsoOfTheHost.MinimumNumber = 30;
        await update.ApplyUpdateAsync(context, configuration).ConfigureAwait(false);
        AssertRight();

        List<QuestDefinition> QuestsOf(int group, int number) => quests.Where(q => q.Group == group && q.Number == number).ToList();

        void AssertRight() => Assert.Multiple(() =>
        {
            foreach (var (group, number, quantity, expected) in new[]
                     {
                         (15, 3, 2, "20x50 423x50"), (15, 4, 2, "19x50 422x50"),
                         (15, 36, 2, "8x50 10x50 18x30"), (15, 38, 2, "8x50 10x50 18x30"),
                         (15, 96, 2, "35x30 38x20 40x50"), (15, 98, 2, "35x30 38x20 40x50"),
                         (18, 7, 1, "421x15"), (18, 37, 3, "17x50"), (18, 56, 3, "18x15"), (18, 57, 8, "8x50"),
                     })
            {
                var kills = QuestsOf(group, number).Select(q => string.Join(' ', q.RequiredMonsterKills.OrderBy(k => k.Monster!.Number).Select(k => $"{k.Monster!.Number}x{k.MinimumNumber}"))).ToList();
                Assert.That(kills, Has.Count.EqualTo(quantity), $"{group}:{number}");
                Assert.That(kills, Is.All.EqualTo(expected), $"{group}:{number}");
            }
        });
    }

    private static async Task<(IContext Context, GameConfiguration Configuration)> CreateAsync(bool isClassic)
    {
        if (!isClassic)
        {
            return await TestGameConfiguration.CreateSeason6Async().ConfigureAwait(false);
        }

        var provider = new InMemoryPersistenceContextProvider();
        await new Version097d.DataInitialization(provider, new NullLoggerFactory()).CreateInitialDataAsync(1, true).ConfigureAwait(false);
        var context = provider.CreateNewContext();
        return (context, (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).First());
    }
}
