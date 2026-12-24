// <copyright file="BotSkillHandler.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlayerActions.ItemConsumeActions;

/// <summary>Lets bots learn skills from the scrolls and orbs which they find.</summary>
/// <remarks>
/// Unconfirmed: a bot keeps what it can't use yet until it's strong enough. It isn't interested in summoning.
/// </remarks>
public static class BotSkillHandler
{
    private static readonly ItemConsumeAction Action = new();

    /// <summary>Determines whether a bot takes an item because it could learn a new skill from it, now or later.</summary>
    /// <param name="bot">The bot.</param>
    /// <param name="item">The item.</param>
    /// <returns><c>true</c>, if it could, and has no such item yet.</returns>
    public static bool WantsSkillItem(BotPlayer bot, Item item)
        => IsUseful(bot, item) && bot.Inventory?.Items.Any(x => x != item && x.Definition == item.Definition) is false;

    /// <summary>Lets a bot learn all skills which its scrolls and orbs can teach it now.</summary>
    /// <param name="bot">The bot.</param>
    /// <returns>The task.</returns>
    public static ValueTask TryLearnSkillsAsync(BotPlayer bot) => bot.RunPersistenceExclusiveAsync(async () =>
    {
        foreach (var item in bot.Inventory?.Items.ToList() ?? [])
        {
            if (IsUseful(bot, item) && bot.CanWear(item))
            {
                await Action.HandleConsumeRequestAsync(bot, item.ItemSlot, item.ItemSlot, FruitUsage.Undefined).ConfigureAwait(false);
            }
        }
    });

    /// <summary>Determines whether a bot could learn a new skill from an item, now or later.</summary>
    /// <param name="bot">The bot.</param>
    /// <param name="item">The item.</param>
    /// <returns><c>true</c>, if it could.</returns>
    internal static bool IsUseful(BotPlayer bot, Item item)
        => item.Definition is { ItemSlot: null, Skill: { SkillType: not SkillType.SummonMonster } skill } definition
            && bot is { SkillList: { } skills, SelectedCharacter.CharacterClass: { } characterClass }
            && !skills.ContainsSkill((ushort)skill.Number)
            && definition.QualifiedCharacters.Contains(characterClass)
            && (skill.QualifiedCharacters.Count == 0 || skill.QualifiedCharacters.Contains(characterClass));
}
