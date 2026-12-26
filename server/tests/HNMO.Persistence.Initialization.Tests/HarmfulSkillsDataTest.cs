// <copyright file="HarmfulSkillsDataTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using Microsoft.Extensions.Logging.Abstractions;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlayerActions.Skills;
using HNMO.Persistence.InMemory;

/// <summary>
/// The skills of the game data which are defined as a buff, but harm their target. Without PvP they must not reach players.
/// </summary>
[TestFixture]
internal class HarmfulSkillsDataTest
{
    /// <summary>Sleep, Weakness, Innovation, their three strengtheners and the Weakening Curse.</summary>
    private static readonly short[] Curses = [219, 221, 222, 454, 459, 460, 722];

    /// <summary>Season 6.3, Season 9 and the Arena share this data: only the curses of the summoner are harmful buffs.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SeasonSixDataAsync()
    {
        var (context, gameConfiguration) = await TestGameConfiguration.CreateSeason6Async().ConfigureAwait(false);
        using var _ = context;

        Assert.That(HarmfulBuffs(gameConfiguration), Is.EquivalentTo(Curses));
    }

    /// <summary>The data of Classic holds the same skills.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ClassicDataAsync()
    {
        var provider = new InMemoryPersistenceContextProvider();
        await new Version097d.DataInitialization(provider, new NullLoggerFactory()).CreateInitialDataAsync(1, true).ConfigureAwait(false);
        using var context = provider.CreateNewContext();
        var gameConfiguration = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();

        Assert.That(HarmfulBuffs(gameConfiguration), Is.EquivalentTo(Curses));
    }

    private static List<short> HarmfulBuffs(GameConfiguration gameConfiguration)
        => gameConfiguration.Skills.Where(s => s.SkillType == SkillType.Buff && AttackActionValidator.IsHarmfulSkill(s)).Select(s => s.Number).ToList();
}
