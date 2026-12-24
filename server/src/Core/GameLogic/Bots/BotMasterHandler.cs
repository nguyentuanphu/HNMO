// <copyright file="BotMasterHandler.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlayerActions.Character;
using HNMO.GameLogic.PlayerActions.Quests;

/// <summary>Gives bots their later classes, and spends their master points.</summary>
/// <remarks>
/// Unconfirmed: a bot needs no quest for it. Also after the second class it comes into the world again, because only then everything of the
/// new class counts. Master points go into the skills which it has begun until the next rank is open, then into the lowest rank.
/// </remarks>
public static class BotMasterHandler
{
    /// <summary>The level for the second class.</summary>
    public const int SecondClassLevel = 200;

    /// <summary>The level for the master class.</summary>
    public const int MasterClassLevel = 400;

    /// <summary>So much of a skill opens the next rank.</summary>
    private const int LevelsForNextRank = 10;

    private static readonly AddMasterPointAction Action = new();

    /// <summary>Gives a bot its next class if its level is high enough.</summary>
    /// <param name="bot">The bot.</param>
    /// <returns><c>true</c>, if it has a new class and has to come again.</returns>
    public static async ValueTask<bool> TryEvolveAsync(BotPlayer bot)
    {
        if (bot.AwaitsMasterRestart || GetNextClass(bot) is null)
        {
            return false;
        }

        await bot.RunPersistenceExclusiveAsync(async () =>
        {
            QuestRewards.Evolve(bot, bot.SelectedCharacter!);
            await bot.SaveProgressAsync().ConfigureAwait(false);
        }).ConfigureAwait(false);
        bot.AwaitsMasterRestart = true;
        return true;
    }

    /// <summary>Spends the master points of a bot.</summary>
    /// <param name="bot">The bot.</param>
    /// <returns>The task.</returns>
    public static async ValueTask TrySpendMasterPointsAsync(BotPlayer bot)
    {
        while (bot.SelectedCharacter is { MasterLevelUpPoints: > 0 and var points, CharacterClass: { IsMasterClass: true } characterClass } character)
        {
            foreach (var skill in GetMasterSkills(bot, characterClass))
            {
                await Action.AddMasterPointAsync(bot, (ushort)skill.Number).ConfigureAwait(false);
                if (character.MasterLevelUpPoints < points)
                {
                    break;
                }
            }

            if (character.MasterLevelUpPoints >= points)
            {
                return;
            }
        }
    }

    private static CharacterClass? GetNextClass(BotPlayer bot)
    {
        var game = bot.GameContext;
        return bot is { CurrentMiniGame: null, Attributes: { } attributes, SelectedCharacter.CharacterClass.NextGenerationClass: { IsActive: true } next }
            && attributes[Stats.Level] >= (next.IsMasterClass ? MasterClassLevel : SecondClassLevel)
            && (!next.IsMasterClass || game.Leveling.Rules.MaximumMasterLevel > 0)
            && game.CharacterRules.IsClassAllowed(game.Realm, next) ? next : null;
    }

    private static List<Skill> GetMasterSkills(BotPlayer bot, CharacterClass characterClass)
        => [.. bot.GameContext.Configuration.Skills
            .Where(x => x.MasterDefinition is not null && x.QualifiedCharacters.Contains(characterClass))
            .Select(x => (Skill: x, Level: bot.SkillList?.GetSkill((ushort)x.Number)?.Level ?? 0))
            .OrderByDescending(x => x.Level is > 0 and < LevelsForNextRank)
            .ThenBy(x => x.Skill.MasterDefinition!.Rank)
            .ThenBy(x => x.Skill.Number)
            .Select(x => x.Skill)];
}
