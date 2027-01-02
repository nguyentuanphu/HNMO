// <copyright file="LiveSessionFacts.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.LiveView;

using HNMO.DataModel;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.MuHelper;
using HNMO.GameLogic.Offline;
using HNMO.GameLogic.PlugIns.Vip;
using HNMO.Interfaces;

/// <summary>
/// Looks up what the live view shows and reports about a character.
/// </summary>
public static class LiveSessionFacts
{
    /// <summary>The remaining time is an estimate: how long the zen of the character pays the fee.</summary>
    public const string ZenRunway = "zen_runway";

    /// <summary>The remaining time is the end of the allowed time.</summary>
    public const string TimeLimit = "time_limit";

    /// <summary>
    /// Gets the VIP level of the account of a player in the game.
    /// </summary>
    /// <param name="gameContext">The game context.</param>
    /// <param name="player">The player.</param>
    /// <param name="loginName">The login name of the account.</param>
    /// <returns>The VIP level; 0 without VIP.</returns>
    public static int GetVipLevel(IGameContext gameContext, Player player, string loginName)
        => GetVipLevel(VipPlugIn.Get(gameContext)?.Configuration, player.Account, loginName, DateTime.UtcNow);

    /// <summary>
    /// Gets the VIP level of an account, in the game or not: its membership, otherwise the VIP which the host gave to the account.
    /// </summary>
    /// <param name="settings">The settings of the VIP memberships; <see langword="null"/>, if they are switched off.</param>
    /// <param name="account">The account in the database of the season.</param>
    /// <param name="loginName">The login name of the account.</param>
    /// <param name="nowUtc">The current time.</param>
    /// <returns>The VIP level; 0 without VIP.</returns>
    public static int GetVipLevel(VipConfiguration? settings, Account? account, string loginName, DateTime nowUtc)
    {
        if (ClassicRules.Active && settings is not { ClassicOptIn: true })
        {
            return 0;
        }

        if (settings is { Enabled: true }
            && VipStateStore.OpenHost().GetActiveMembership(loginName, nowUtc) is { LevelId: > 0 } membership)
        {
            return membership.LevelId;
        }

        return account?.GetAccountAttributeValue(Stats.IsVip, nowUtc) is { } vip && vip > 0 ? Math.Max(1, (int)vip) : 0;
    }

    /// <summary>
    /// Gets the time which is left for an offline session.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="nowUtc">The current time.</param>
    /// <returns>The seconds which are left, or <see langword="null"/> without a limit; and where the value comes from.</returns>
    public static (int? Seconds, string Source) GetRemainingTime(Player player, DateTimeOffset nowUtc)
    {
        if (player is not OfflinePlayer offline)
        {
            return (null, ZenRunway);
        }

        if (offline.IsOffTrade)
        {
            return offline.OffTradeExpiresAtUtc is { } expiresAt
                ? ((int)Math.Clamp((expiresAt - nowUtc.UtcDateTime).TotalSeconds, 0, int.MaxValue), TimeLimit)
                : (null, TimeLimit);
        }

        var configuration = player.GameContext.FeaturePlugIns.GetPlugIn<MuHelperFeaturePlugIn>()?.Configuration ?? new MuHelperConfiguration();
        var fee = offline.Account?.IsBot is true ? 0 : MuHelperZenCostCalculator.Calculate(offline, configuration, offline.StartTimestamp);
        return (LiveCharacterSessionTracker.ComputeZenRunwaySeconds(offline.Money, fee, configuration.PayInterval), ZenRunway);
    }

    /// <summary>
    /// Counts the free cells of the bag with its extensions.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <returns>The free cells, or <see langword="null"/> without an inventory.</returns>
    public static int? CountFreeBagCells(Player player)
    {
        if (player.Inventory is not { } inventory || player.SelectedCharacter is not { } character)
        {
            return null;
        }

        var end = InventoryConstants.GetInventorySize(character.InventoryExtensions);
        var used = inventory.Items
            .Where(item => item.ItemSlot >= InventoryConstants.EquippableSlotsCount && item.ItemSlot < end)
            .Sum(item => (item.Definition?.Width ?? 1) * (item.Definition?.Height ?? 1));
        return Math.Max(0, end - InventoryConstants.EquippableSlotsCount - used);
    }

    /// <summary>
    /// Counts the healing potions which the auto play drinks.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <returns>The number of potions; a stack counts with its size.</returns>
    public static int CountHealingPotions(Player player)
        => player.Inventory?.Items
            .Where(item => item.ItemSlot >= InventoryConstants.EquippableSlotsCount
                && item.Definition is { } definition
                && HealingHandler.HealthPotionPriority.Contains(new ItemIdentifier(definition.Number, definition.Group)))
            .Sum(item => Math.Max(1, (int)item.Durability)) ?? 0;

    /// <summary>
    /// Gets how much of the current level is done.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <returns>0 to 100, or <see langword="null"/> at the highest level.</returns>
    public static double? GetExperiencePercent(Player player)
    {
        if (player.SelectedCharacter is not { } character || player.Attributes is not { } attributes)
        {
            return null;
        }

        var configuration = player.GameContext.Configuration;
        var level = (int)attributes[Stats.Level];
        if (level < configuration.MaximumLevel)
        {
            return CalculateExperiencePercent(player.GameContext.ExperienceTable, level, character.Experience);
        }

        var masterLevel = (int)attributes[Stats.MasterLevel];
        return character.CharacterClass?.IsMasterClass is true && masterLevel < configuration.MaximumMasterLevel
            ? CalculateExperiencePercent(player.GameContext.MasterExperienceTable, masterLevel, character.MasterExperience)
            : null;
    }

    /// <summary>
    /// Calculates how much of a level is done.
    /// </summary>
    /// <param name="experienceTable">The cumulative experience, indexed by level.</param>
    /// <param name="level">The current level.</param>
    /// <param name="experience">The experience of the character.</param>
    /// <returns>0 to 100, or <see langword="null"/> without a next level.</returns>
    public static double? CalculateExperiencePercent(long[] experienceTable, int level, long experience)
    {
        if (level < 0 || !experienceTable.HasNextLevel(level))
        {
            return null;
        }

        var start = experienceTable[level];
        var needed = experienceTable[level + 1] - start;
        return needed <= 0 ? null : Math.Round(Math.Clamp((experience - start) * 100.0 / needed, 0, 100), 2);
    }

    /// <summary>
    /// Gets where the auto play of an offline character looks for monsters.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <returns>The area, or <see langword="null"/>, if the character doesn't hunt offline.</returns>
    public static LiveHuntingArea? GetHuntingArea(Player player)
        => player is OfflinePlayer { IsOffTrade: false } offline
            ? new LiveHuntingArea(offline.HuntingOrigin.X, offline.HuntingOrigin.Y, CombatHandler.CalculateHuntingRange(offline.MuHelperSettings))
            : null;

    /// <summary>
    /// Determines whether the auto play fights for the character, online or offline.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <returns><c>true</c>, if the auto play runs.</returns>
    public static bool IsAutoPlayActive(Player player)
        => player is OfflinePlayer offline ? !offline.IsOffTrade : player.Attributes?[Stats.IsMuHelperActive] > 0;
}
