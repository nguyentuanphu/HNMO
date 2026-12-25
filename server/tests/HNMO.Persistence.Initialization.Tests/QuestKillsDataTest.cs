// <copyright file="QuestKillsDataTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using Microsoft.Extensions.Logging.Abstractions;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Quests;
using HNMO.Persistence.Initialization.Updates;
using HNMO.Persistence.InMemory;

/// <summary>Tests for the monsters which quests of the group 18 ask for.</summary>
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
        var quests = configuration.Monsters.SelectMany(m => m.Quests).Where(q => q.Group == 18).Distinct().ToList();
        AssertRight();

        foreach (var (number, oldMonster, oldCount, _, _) in QuestKillsUpdatePlugInBase.Changes)
        {
            foreach (var kills in KillsOf(number))
            {
                kills.Monster = configuration.Monsters.Single(m => m.Number == oldMonster);
                kills.MinimumNumber = oldCount;
            }
        }

        var ofTheHost = KillsOf(57).First();
        ofTheHost.MinimumNumber = 7;
        QuestKillsUpdatePlugInBase update = isClassic ? new QuestKillsUpdatePlugIn097d() : new QuestKillsUpdatePlugInSeason6();
        await update.ApplyUpdateAsync(context, configuration).ConfigureAwait(false);
        await update.ApplyUpdateAsync(context, configuration).ConfigureAwait(false);

        Assert.That(ofTheHost.MinimumNumber, Is.EqualTo(7));
        ofTheHost.MinimumNumber = 50;
        AssertRight();

        List<QuestMonsterKillRequirement> KillsOf(short number) => quests.Where(q => q.Number == number).Select(q => q.RequiredMonsterKills.Single()).ToList();

        void AssertRight() => Assert.Multiple(() =>
        {
            foreach (var (number, quantity, monster, count) in new[] { (7, 1, 421, 15), (37, 3, 17, 50), (56, 3, 18, 15), (57, 8, 8, 50) })
            {
                var kills = KillsOf((short)number);
                Assert.That(kills, Has.Count.EqualTo(quantity), $"{number}");
                Assert.That(kills.Select(k => ((int)k.Monster!.Number, k.MinimumNumber)), Is.All.EqualTo((monster, count)), $"{number}");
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
