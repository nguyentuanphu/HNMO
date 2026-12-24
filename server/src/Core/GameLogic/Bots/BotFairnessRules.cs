// <copyright file="BotFairnessRules.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Bridge;
using HNMO.GameLogic.Items;
using HNMO.GameLogic.NPC;

/// <summary>What bots leave to the players, and which items they wear.</summary>
public static class BotFairnessRules
{
    /// <summary>The number of the bolts for crossbows.</summary>
    public const short BoltItemNumber = 7;

    /// <summary>The number of the arrows for bows.</summary>
    public const short ArrowsItemNumber = 15;

    private const int NoLimit = 255;

    /// <summary>The monsters of the golden invasion.</summary>
    private static readonly HashSet<short> GoldenMonsters = [43, 53, 54, 78, 79, 80, 81, 82, 83, 493, 494, 495, 496, 497, 498, 499, 500, 501, 502];

    /// <summary>Determines whether bots count in the shown number of players.</summary>
    /// <param name="gameContext">The running game.</param>
    /// <returns><c>true</c>, if they do. That's also so without any settings.</returns>
    public static bool ShouldIncludeBotsInLoadIndicators(IGameContext? gameContext) => Get(gameContext)?.IncludeBotsInLoadIndicators is not false;

    /// <summary>Determines whether a player is a bot.</summary>
    /// <param name="player">The player.</param>
    /// <returns><c>true</c>, if it is.</returns>
    public static bool IsBot(Player? player) => player?.Account?.IsBot is true;

    /// <summary>Gets the highest level of the items which bots wear.</summary>
    /// <param name="gameContext">The running game.</param>
    /// <returns>The level; 255 without any settings.</returns>
    public static int GetEffectiveMaxWearItemLevel(IGameContext? gameContext) => Get(gameContext)?.GetEffectiveMaxWearItemLevel() ?? NoLimit;

    /// <summary>Determines whether a character may wear an item. Only bots are restricted.</summary>
    /// <param name="player">The player.</param>
    /// <param name="item">The item.</param>
    /// <param name="targetLevel">The level which the item would get; by default the one which it has.</param>
    /// <returns><c>true</c>, if it may.</returns>
    /// <remarks>Unconfirmed: no item is never allowed.</remarks>
    public static bool IsGearAllowed(Player? player, Item? item, int? targetLevel = null)
    {
        if (item is null)
        {
            return false;
        }

        if (!IsBot(player) || Get(player!.GameContext) is not { } settings)
        {
            return true;
        }

        var facts = new ItemFacts(item, player.GameContext.ItemStatSettings);
        return (targetLevel ?? item.Level) <= settings.GetEffectiveMaxWearItemLevel()
            && (settings.AllowExcellentGear || !facts.IsExcellent)
            && (settings.AllowAncientGear || !facts.IsAncient);
    }

    /// <summary>Determines whether a character gets wings at certain levels.</summary>
    /// <param name="player">The player.</param>
    /// <returns><c>true</c> for bots, if that's set.</returns>
    public static bool ShouldAutoEquipMilestoneWings(Player? player) => IsBot(player) && Get(player!.GameContext)?.AutoEquipMilestoneWings is true;

    /// <summary>Determines whether bots leave a monster to the players.</summary>
    /// <param name="gameContext">The running game.</param>
    /// <param name="definition">The kind of monster.</param>
    /// <param name="monster">The monster, if it's a certain one.</param>
    /// <returns><c>true</c>, if they do.</returns>
    /// <remarks>Unconfirmed: without settings, it's forbidden.</remarks>
    public static bool IsForbiddenBossOrGoldenMonster(IGameContext? gameContext, MonsterDefinition? definition, Monster? monster = null)
        => definition is not null
            && Get(gameContext)?.ForbidBossAndGoldenTargets is not false
            && (GoldenMonsters.Contains(definition.Number)
                || definition.Designation.ToString()?.Contains("Golden", StringComparison.OrdinalIgnoreCase) is true
                || gameContext?.BossRules.IsBoss(definition, monster) is true);

    /// <summary>Determines whether a character may attack a monster. Only bots are restricted.</summary>
    /// <param name="player">The player.</param>
    /// <param name="definition">The kind of monster.</param>
    /// <param name="monster">The monster, if it's a certain one.</param>
    /// <returns><c>true</c>, if it may.</returns>
    public static bool IsTargetAllowedForBot(Player? player, MonsterDefinition? definition, Monster? monster = null)
        => !IsBot(player) || !IsForbiddenBossOrGoldenMonster(player!.GameContext, definition, monster);

    /// <summary>Determines whether bots go somewhere else when a player hunts at their place.</summary>
    /// <param name="gameContext">The running game.</param>
    /// <returns><c>true</c>, if they do; <c>false</c> without any settings.</returns>
    public static bool ShouldYieldHuntingSpotsToHumans(IGameContext? gameContext) => Get(gameContext)?.ForbidBossAndGoldenTargets is true;

    /// <summary>Determines whether a bow is a crossbow.</summary>
    /// <param name="weapon">The kind of bow.</param>
    /// <returns><c>true</c>, if it is.</returns>
    public static bool IsCrossbow(ItemDefinition weapon)
        => weapon.BasePowerUpAttributes.Any(x => x.TargetAttribute == Stats.IsCrossBowEquipped)
            || (weapon.FitsSlot(x => x == EquipmentSlots.LeftHandSlot) && !weapon.FitsSlot(x => x != EquipmentSlots.LeftHandSlot))
            || weapon.Name.ToString()?.Contains("Crossbow", StringComparison.OrdinalIgnoreCase) is true;

    /// <summary>Gets the number of the ammunition for a bow.</summary>
    /// <param name="weapon">The kind of bow.</param>
    /// <returns>The number in the group of the bows.</returns>
    public static short GetRequiredAmmunitionNumber(ItemDefinition weapon) => IsCrossbow(weapon) ? BoltItemNumber : ArrowsItemNumber;

    /// <summary>Gets the slot of the ammunition for a bow, which is the other hand.</summary>
    /// <param name="weapon">The kind of bow.</param>
    /// <returns>The slot.</returns>
    public static byte GetAmmunitionSlot(ItemDefinition weapon) => IsCrossbow(weapon) ? EquipmentSlots.RightHandSlot : EquipmentSlots.LeftHandSlot;

    private static BotConfiguration? Get(IGameContext? gameContext) => gameContext is null ? null : BotFeaturePlugIn.GetConfiguration(gameContext);
}
