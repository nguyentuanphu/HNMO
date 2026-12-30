// <copyright file="ResetApplier.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ResetOptions;

using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.Persistence;

/// <summary>
/// Puts a reset or relife plan into a character: the reset count, the level, the stats and the free points. The same
/// for a character in the game (its attribute system) and for one in the database (the website).
/// </summary>
public static class ResetApplier
{
    /// <summary>
    /// Whether an item of the bag counts for an item cost (equipped items never do).
    /// </summary>
    /// <param name="item">The item.</param>
    /// <param name="cost">The cost.</param>
    /// <returns><c>true</c>, if it does.</returns>
    public static bool Matches(Item item, ResetItemCost cost) =>
        ItemCosts.IsInBag(item)
        && item.Definition is { } definition && definition.Group == cost.Group && definition.Number == cost.Number && item.Level >= cost.MinimumLevel;

    /// <summary>
    /// Counts the pieces of an item cost in a bag.
    /// </summary>
    /// <param name="items">The items of the bag.</param>
    /// <param name="cost">The cost.</param>
    /// <param name="isLocked">Determines whether an item is locked, so that it doesn't count.</param>
    /// <returns>The pieces.</returns>
    public static int Count(IEnumerable<Item> items, ResetItemCost cost, Func<Item, bool>? isLocked = null) => ItemCosts.Count(items, i => Matches(i, cost), isLocked);

    /// <summary>
    /// Picks the items a plan takes, or <c>null</c> when some are missing.
    /// </summary>
    /// <param name="items">The items of the bag.</param>
    /// <param name="plan">The plan.</param>
    /// <param name="isLocked">Determines whether an item is locked, so that it isn't taken.</param>
    /// <returns>The items with the pieces to take.</returns>
    public static List<ItemCostPieces>? PickItems(IEnumerable<Item> items, ResetPlan plan, Func<Item, bool>? isLocked = null)
    {
        var bag = items.ToList();
        var picked = new List<ItemCostPieces>();
        foreach (var cost in plan.Items)
        {
            var found = ItemCosts.Pick(bag, i => Matches(i, cost), cost.Count, isLocked, picked);
            if (found is null)
            {
                return null;
            }

            picked.AddRange(found);
        }

        return picked;
    }

    /// <summary>
    /// Takes the coins of a plan from an account; nothing when one coin type is short.
    /// </summary>
    /// <param name="account">The account.</param>
    /// <param name="plan">The plan.</param>
    /// <returns><c>true</c>, if they were taken.</returns>
    public static bool TryTakeCoins(Account account, ResetPlan plan)
    {
        var totals = new Dictionary<CashShopCoinType, long>();
        foreach (var coin in plan.Coins)
        {
            if (coin.Amount < 0 || !Enum.IsDefined(coin.CoinType))
            {
                return false;
            }

            var currentTotal = totals.GetValueOrDefault(coin.CoinType);
            var nextTotal = currentTotal + coin.Amount;
            if (nextTotal > int.MaxValue)
            {
                return false;
            }

            totals[coin.CoinType] = nextTotal;
        }

        foreach (var (coinType, total) in totals)
        {
            if (account.GetCashShopCoins(coinType) < total)
            {
                return false;
            }
        }

        foreach (var (coinType, total) in totals)
        {
            if (!account.TrySubtractCashShopCoins(coinType, (int)total))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// The coins of an account by type.
    /// </summary>
    /// <param name="account">The account.</param>
    /// <returns>The coins.</returns>
    public static Dictionary<CashShopCoinType, int> CoinsOf(Account? account) =>
        account is null
            ? new Dictionary<CashShopCoinType, int>()
            : Enum.GetValues<CashShopCoinType>().ToDictionary(t => t, account.GetCashShopCoins);

    /// <summary>
    /// Gets the experience at the start of a level. A character which is put on a level above 1 with less has to
    /// collect the experience of all lower levels again before its next level up.
    /// </summary>
    /// <param name="experienceTable">The experience table of the realm.</param>
    /// <param name="level">The level.</param>
    /// <returns>The experience at the start of the level.</returns>
    public static long ExperienceOfLevel(long[] experienceTable, int level) =>
        level <= 1 || experienceTable.Length == 0 ? 0 : experienceTable[Math.Min(level, experienceTable.Length - 1)];

    /// <summary>
    /// Gets the experience at the start of a master level. Master levels start at 0, so the first one needs experience as well.
    /// </summary>
    /// <param name="experienceTable">The master experience table of the realm.</param>
    /// <param name="level">The master level.</param>
    /// <returns>The experience at the start of the master level.</returns>
    public static long ExperienceOfMasterLevel(long[] experienceTable, int level) =>
        level < 1 || experienceTable.Length == 0 ? 0 : experienceTable[Math.Min(level, experienceTable.Length - 1)];

    /// <summary>
    /// Puts the reset count, level, stats and points of a plan into a character.
    /// </summary>
    /// <param name="character">The character (its class, experience and free points).</param>
    /// <param name="plan">The plan.</param>
    /// <param name="keepBuild">Whether cleared stats get the points back in the same shares.</param>
    /// <param name="experienceTable">The experience table of the realm.</param>
    /// <param name="get">Gets an attribute's value.</param>
    /// <param name="set">Sets an attribute's value.</param>
    public static void Apply(Character character, ResetPlan plan, bool keepBuild, long[] experienceTable, Func<AttributeDefinition, float> get, Action<AttributeDefinition, float> set)
    {
        set(Stats.Resets, plan.ResetsAfter);
        set(Stats.Level, plan.LevelAfter);
        character.Experience = ExperienceOfLevel(experienceTable, plan.LevelAfter);
        var invested = new List<(StatAttributeDefinition Stat, int Points)>();
        if (plan.ClearStats)
        {
            foreach (var stat in IncreasableStats(character))
            {
                invested.Add((stat, Math.Max(0, (int)get(stat.Attribute!) - (int)stat.BaseValue)));
                set(stat.Attribute!, stat.BaseValue);
            }

            character.UsedFruitPoints = 0;
        }

        switch (plan.PointsMode)
        {
            case ResetPointsMode.Total:
                var alreadyInvested = plan.ClearStats
                    ? 0L
                    : IncreasableStats(character).Sum(stat => (long)Math.Max(0, (int)get(stat.Attribute!) - (int)stat.BaseValue));
                character.LevelUpPoints = (int)Math.Max(0L, Math.Max(0, plan.Points) - alreadyInvested);
                break;
            case ResetPointsMode.Add:
                character.LevelUpPoints = (int)Math.Min((long)character.LevelUpPoints + Math.Max(0, plan.Points), int.MaxValue);
                break;
        }

        var total = invested.Sum(i => (long)i.Points);
        if (!keepBuild || total <= 0 || character.LevelUpPoints <= 0)
        {
            return;
        }

        var free = character.LevelUpPoints;
        var used = 0;
        foreach (var (stat, points) in invested)
        {
            var share = (int)(free * (long)points / total);
            var maximum = stat.Attribute!.MaximumValue is { } max ? (int)max - (int)stat.BaseValue : int.MaxValue;
            share = Math.Clamp(share, 0, Math.Max(0, maximum));
            if (share > 0)
            {
                set(stat.Attribute!, stat.BaseValue + share);
                used += share;
            }
        }

        character.LevelUpPoints = free - used;
    }

    /// <summary>
    /// Clears the stats of a character: they go back to the class's start values and the points come back as free points.
    /// </summary>
    /// <param name="character">The character.</param>
    /// <param name="get">Gets an attribute's value.</param>
    /// <param name="set">Sets an attribute's value.</param>
    /// <returns>The points which came back.</returns>
    public static int ClearStats(Character character, Func<AttributeDefinition, float> get, Action<AttributeDefinition, float> set)
    {
        var back = 0L;
        foreach (var stat in IncreasableStats(character))
        {
            back += Math.Max(0, (int)get(stat.Attribute!) - (int)stat.BaseValue);
            set(stat.Attribute!, stat.BaseValue);
        }

        back = Math.Max(0L, back - Math.Max(0, character.UsedFruitPoints));
        character.UsedFruitPoints = 0;
        character.LevelUpPoints = (int)Math.Min(character.LevelUpPoints + back, int.MaxValue);
        return (int)Math.Min(back, int.MaxValue);
    }

    /// <summary>
    /// Counts how many master skill points a character has invested across all learned master skills.
    /// </summary>
    /// <param name="character">The character.</param>
    /// <returns>Total invested master points.</returns>
    public static int CountSpentMasterPoints(Character character) =>
        character.LearnedSkills
            .Where(s => s.Skill?.MasterDefinition is not null)
            .Sum(s => Math.Max(0, (int)s.Level));

    /// <summary>
    /// Clears all learned master skills of an offline character and refunds the points to
    /// <see cref="Character.MasterLevelUpPoints"/>.
    /// </summary>
    /// <param name="character">The offline character.</param>
    /// <param name="context">The persistence context used to delete removed skill rows.</param>
    /// <returns>Refunded master skill points.</returns>
    public static async ValueTask<int> ClearMasterSkillsOfflineAsync(Character character, IContext context)
    {
        var entries = character.LearnedSkills.Where(s => s.Skill?.MasterDefinition is not null).ToList();
        if (entries.Count == 0)
        {
            return 0;
        }

        var refunded = entries.Sum(e => Math.Max(0, (int)e.Level));
        foreach (var entry in entries)
        {
            character.LearnedSkills.Remove(entry);
            await context.DeleteAsync(entry).ConfigureAwait(false);
        }

        character.MasterLevelUpPoints = (int)Math.Min((long)character.MasterLevelUpPoints + refunded, int.MaxValue);
        return refunded;
    }

    /// <summary>
    /// Undoes <see cref="ClearMasterSkillsOfflineAsync"/> of an offline character whose save failed.
    /// </summary>
    /// <param name="character">The offline character.</param>
    /// <param name="context">The persistence context which creates the skill rows again.</param>
    /// <param name="skills">The cleared master skills with their levels, taken before the clear.</param>
    /// <param name="masterPoints">The master points before the clear.</param>
    public static void RestoreMasterSkillsOffline(Character character, IContext context, IEnumerable<(Skill Skill, int Level)> skills, int masterPoints)
    {
        foreach (var (skill, level) in skills)
        {
            var entry = context.CreateNew<SkillEntry>();
            entry.Skill = skill;
            entry.Level = level;
            character.LearnedSkills.Add(entry);
        }

        character.MasterLevelUpPoints = masterPoints;
    }

    /// <summary>
    /// The stats a player may raise (strength, agility, vitality, energy and, for the lord, command).
    /// </summary>
    /// <param name="character">The character.</param>
    /// <returns>The stats.</returns>
    public static IEnumerable<StatAttributeDefinition> IncreasableStats(Character character) =>
        character.CharacterClass?.StatAttributes.Where(s => s.IncreasableByPlayer && s.Attribute is not null) ?? Enumerable.Empty<StatAttributeDefinition>();

    /// <summary>
    /// The short key of a stat for the website ("str", "agi", "vit", "ene", "cmd").
    /// </summary>
    /// <param name="attribute">The stat.</param>
    /// <returns>The key; <c>null</c> for other attributes.</returns>
    public static string? StatKey(AttributeDefinition attribute) =>
        attribute.Id == Stats.BaseStrength.Id ? "str"
        : attribute.Id == Stats.BaseAgility.Id ? "agi"
        : attribute.Id == Stats.BaseVitality.Id ? "vit"
        : attribute.Id == Stats.BaseEnergy.Id ? "ene"
        : attribute.Id == Stats.BaseLeadership.Id ? "cmd"
        : null;
}
