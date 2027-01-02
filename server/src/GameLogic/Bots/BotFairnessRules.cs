// <copyright file="BotFairnessRules.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots;

using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Offline;
using HNMO.GameLogic.PlugIns.MountChain;
using HNMO.GameLogic.PlugIns.WorldBosses;
using HNMO.Interfaces;

/// <summary>
/// Centralizes bot fairness caps, target restrictions, gear limits, ammunition matching, and public-listing visibility.
/// </summary>
public static class BotFairnessRules
{
    /// <summary>
    /// Item number for Bolts (Group 4, used by crossbows).
    /// </summary>
    public const short BoltItemNumber = 7;

    /// <summary>
    /// Item number for Arrows (Group 4, used by bows).
    /// </summary>
    public const short ArrowsItemNumber = 15;

    private const int UnlimitedItemLevel = byte.MaxValue;
    private static readonly HashSet<int> DefaultGoldenMonsterNumbers = new(new MountChainConfiguration().GoldenMonsterNumbers);

    /// <summary>
    /// Returns whether <paramref name="player"/> belongs to a bot account.
    /// </summary>
    /// <param name="player">The player to check.</param>
    /// <returns><c>true</c> if the player is a bot.</returns>
    public static bool IsBot(Player? player) => player?.Account?.IsBot == true;

    /// <summary>
    /// Returns the effective maximum item level bots are allowed to equip or upgrade to.
    /// Returns <see cref="UnlimitedItemLevel"/> when <see cref="BotFeaturePlugIn"/> is not registered
    /// so isolated unit tests without the plug-in retain unrestricted defaults.
    /// </summary>
    /// <param name="gameContext">The game context.</param>
    /// <returns>Maximum allowed item level.</returns>
    public static int GetEffectiveMaxWearItemLevel(IGameContext? gameContext)
        => gameContext is not null && BotFeaturePlugIn.GetConfiguration(gameContext) is { } cfg
            ? cfg.GetGearCeiling().EffectiveMaxItemLevel
            : UnlimitedItemLevel;

    /// <summary>
    /// Returns the highest tier of milestone wings (1..3) which the gear tier of the host allows.
    /// </summary>
    /// <param name="gameContext">The game context.</param>
    /// <returns>The highest wing tier.</returns>
    public static int GetMaxWingTier(IGameContext? gameContext)
        => gameContext is not null && BotFeaturePlugIn.GetConfiguration(gameContext) is { } cfg
            ? cfg.GetGearCeiling().EffectiveMaxWingTier
            : BotGearTierPresets.GetPreset().MaxWingTierAllowed;

    /// <summary>
    /// Returns whether <paramref name="item"/> complies with the configured gear upgrade, excellent, and ancient caps.
    /// </summary>
    /// <param name="player">The bot player.</param>
    /// <param name="item">The item to check.</param>
    /// <param name="targetLevel">Optional target upgrade level (defaults to <paramref name="item"/>'s current level).</param>
    /// <returns><c>true</c> if the bot is allowed to equip or upgrade the item.</returns>
    public static bool IsGearAllowed(Player? player, Item? item, int? targetLevel = null)
    {
        if (player is null || item is null)
        {
            return false;
        }

        if (BotFeaturePlugIn.GetConfiguration(player.GameContext) is not { } cfg)
        {
            return true;
        }

        var effectiveLevel = targetLevel ?? item.Level;
        var ceiling = cfg.GetGearCeiling();
        if (effectiveLevel > ceiling.EffectiveMaxItemLevel)
        {
            return false;
        }

        if (!ceiling.EffectiveExcellentAllowed && item.IsExcellent())
        {
            return false;
        }

        if (!cfg.AllowAncientGear && item.IsAncient())
        {
            return false;
        }

        return true;
    }

    /// <summary>
    /// Returns whether milestone wings should be auto-equipped for <paramref name="player"/>.
    /// </summary>
    /// <param name="player">The bot player.</param>
    /// <returns><c>true</c> when milestone wings are enabled (or plug-in is absent).</returns>
    public static bool ShouldAutoEquipMilestoneWings(Player? player)
        => player is null
           || BotFeaturePlugIn.GetConfiguration(player.GameContext) is not { } cfg
           || cfg.AutoEquipMilestoneWings;

    /// <summary>
    /// Returns whether <paramref name="definition"/> (and optional live <paramref name="monster"/>) is a World Boss
    /// or Golden Monster.
    /// </summary>
    /// <param name="gameContext">The game context.</param>
    /// <param name="definition">The monster definition.</param>
    /// <param name="monster">The live monster instance, if available.</param>
    /// <returns><c>true</c> if the monster is a World Boss or Golden Monster.</returns>
    public static bool IsForbiddenBossOrGoldenMonster(IGameContext? gameContext, MonsterDefinition? definition, Monster? monster = null)
    {
        if (WorldBossesPlugIn.IsWorldBoss(monster))
        {
            return true;
        }

        if (definition is null)
        {
            return false;
        }

        if (DefaultGoldenMonsterNumbers.Contains(definition.Number))
        {
            return true;
        }

        var mountChain = gameContext is not null ? MountChainPlugIn.Get(gameContext) : null;
        if (mountChain is not null && mountChain.GetEngine().IsGoldenBoss(definition.Number, definition.Designation))
        {
            return true;
        }

        if (gameContext is not null
            && WorldBossesPlugIn.Get(gameContext) is { } worldBosses
            && worldBosses.GetEngine().Configuration.EnabledBosses().Any(b => b.MonsterNumber == definition.Number))
        {
            return true;
        }

        var designation = definition.Designation.Value;
        return !string.IsNullOrEmpty(designation)
               && designation.Contains("Golden", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Returns whether a bot is permitted to attack <paramref name="definition"/> / <paramref name="monster"/> under
    /// <see cref="BotConfiguration.ForbidBossAndGoldenTargets"/>.
    /// </summary>
    /// <param name="player">The bot player.</param>
    /// <param name="definition">The monster definition.</param>
    /// <param name="monster">The live monster instance, if available.</param>
    /// <returns><c>true</c> if targeting is allowed.</returns>
    public static bool IsTargetAllowedForBot(Player? player, MonsterDefinition? definition, Monster? monster = null)
    {
        if (!IsBot(player))
        {
            return true;
        }

        var cfg = player!.GameContext is { } ctx ? BotFeaturePlugIn.GetConfiguration(ctx) : null;
        if (cfg is not { ForbidBossAndGoldenTargets: true })
        {
            return true;
        }

        return !IsForbiddenBossOrGoldenMonster(player.GameContext, definition, monster);
    }

    /// <summary>
    /// Returns whether bots should skip bosses/golden monsters and yield hunting spots to nearby human players.
    /// </summary>
    /// <param name="gameContext">The game context.</param>
    /// <returns><c>true</c> if enabled.</returns>
    public static bool ShouldYieldHuntingSpotsToHumans(IGameContext? gameContext)
        => gameContext is not null && (BotFeaturePlugIn.GetConfiguration(gameContext)?.ForbidBossAndGoldenTargets ?? true);

    /// <summary>
    /// Returns whether bots should be included in public load indicators and server connection counts.
    /// </summary>
    /// <param name="gameContext">The game context.</param>
    /// <returns><c>true</c> if bots count toward load.</returns>
    public static bool ShouldIncludeBotsInLoadIndicators(IGameContext? gameContext)
        => gameContext is not null && (BotFeaturePlugIn.GetConfiguration(gameContext)?.IncludeBotsInLoadIndicators ?? false);

    /// <summary>
    /// Returns whether bots should be shown on public level, reset, class, and online ranking boards.
    /// </summary>
    /// <param name="gameContext">The game context.</param>
    /// <returns><c>true</c> if bots appear on those ranking boards; otherwise <c>false</c>.</returns>
    public static bool ShouldShowBotsOnRankings(IGameContext? gameContext)
        => gameContext is not null && (BotFeaturePlugIn.GetConfiguration(gameContext)?.ShowBotsOnRankings ?? false);

    /// <summary>
    /// Returns whether a Group 4 weapon is a Crossbow (LeftHand weapon using Bolts) rather than a Bow (RightHand weapon using Arrows).
    /// </summary>
    /// <param name="weapon">The weapon definition.</param>
    /// <returns><c>true</c> for Crossbows.</returns>
    public static bool IsCrossbow(ItemDefinition weapon)
    {
        if (weapon.BasePowerUpAttributes.Any(a => a.TargetAttribute == Stats.IsCrossBowEquipped))
        {
            return true;
        }

        if (weapon.ItemSlot is { ItemSlots: { } slots }
            && slots.Contains(InventoryConstants.LeftHandSlot)
            && !slots.Contains(InventoryConstants.RightHandSlot))
        {
            return true;
        }

        var itemName = weapon.Name.Value;
        return !string.IsNullOrEmpty(itemName)
               && itemName.Contains("Crossbow", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Returns the required Group 4 ammunition item number for <paramref name="weapon"/> (<c>7</c> = Bolt, <c>15</c> = Arrows).
    /// </summary>
    /// <param name="weapon">The bow or crossbow definition.</param>
    /// <returns>The item number (<see cref="BoltItemNumber"/> or <see cref="ArrowsItemNumber"/>).</returns>
    public static short GetRequiredAmmunitionNumber(ItemDefinition weapon)
        => IsCrossbow(weapon) ? BoltItemNumber : ArrowsItemNumber;

    /// <summary>
    /// Maximum distance (in cells) within which a party bot relaxes its solo safe-target check to assist a live human party member.
    /// </summary>
    public const int HumanPartyAssistRange = 14;

    /// <summary>
    /// Returns <c>true</c> when <paramref name="bot"/> is in a party with an alive, non-offline human member
    /// on the same map within <see cref="HumanPartyAssistRange"/> cells.
    /// </summary>
    /// <param name="bot">The bot player.</param>
    /// <returns><c>true</c> when assisting a nearby live human party member.</returns>
    public static bool IsAssistingHumanPartyMember(Player bot)
    {
        if (bot.Party is not { } party || bot.CurrentMap is not { } map)
        {
            return false;
        }

        foreach (var member in party.PartyList)
        {
            if (member is Player player
                && player is not OfflinePlayer
                && player.IsAlive
                && ReferenceEquals(player.CurrentMap, map)
                && player.IsInRange(bot.Position, HumanPartyAssistRange))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Returns the inventory slot where ammunition goes opposite <paramref name="weapon"/>.
    /// </summary>
    /// <param name="weapon">The bow or crossbow definition.</param>
    /// <returns><see cref="InventoryConstants.RightHandSlot"/> for crossbows; <see cref="InventoryConstants.LeftHandSlot"/> for bows.</returns>
    public static byte GetAmmunitionSlot(ItemDefinition weapon)
        => IsCrossbow(weapon) ? InventoryConstants.RightHandSlot : InventoryConstants.LeftHandSlot;
}
