// <copyright file="BotStatHandler.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots;

using HNMO.AttributeSystem;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Resets;
using HNMO.GameLogic.Views.Character;

/// <summary>Spends the points of the bots.</summary>
public static class BotStatHandler
{
    /// <summary>A bot prepares for items which it can wear so many levels later.</summary>
    private const int LevelsAhead = 20;

    /// <summary>Spends all points which a bot has: first for the items which it wants, then by its build.</summary>
    /// <param name="bot">The bot.</param>
    /// <returns>The task.</returns>
    public static ValueTask SpendPointsAsync(BotPlayer bot) => bot.RunPersistenceExclusiveAsync(() =>
    {
        if (bot is not { Attributes: { } attributes, SelectedCharacter: { LevelUpPoints: > 0, CharacterClass: { } characterClass } character })
        {
            return default;
        }

        var game = bot.GameContext;
        var build = BotBuild.Get(bot.Name, characterClass.Number);
        var stats = characterClass.StatAttributes.Where(x => x is { IncreasableByPlayer: true, Attribute: not null }).ToDictionary(x => x.Attribute!);
        var invested = stats.ToDictionary(x => x.Key, x => Math.Max(0, (int)attributes[x.Key] - (int)x.Value.BaseValue));
        var points = character.LevelUpPoints;
        var all = (int)Math.Min(int.MaxValue, points + invested.Values.Sum(x => (long)x));
        var gear = new BotStarterGear(game.Configuration, game.ItemStatSettings, characterClass, (int)attributes[Stats.Level] + LevelsAhead, all);
        gear.Select(build, 0, true);
        var hasResets = ResetFeaturePlugIn.Find(game)?.Configuration is not null;
        var capacities = build.Weights.Select(x => x.Stat).Union(gear.Minimums.Keys)
            .ToDictionary(x => x, x => stats.TryGetValue(x, out var stat) ? BotProgression.GetCapacity(bot.Name, stat, hasResets) - invested[x] : 0);
        var shares = BotProgression.SplitPoints(points, build.Weights, invested, capacities, gear.Minimums);
        foreach (var (stat, amount) in shares)
        {
            attributes[stat] += amount;
            character.LevelUpPoints -= amount;
        }

        return default;
    });
}
