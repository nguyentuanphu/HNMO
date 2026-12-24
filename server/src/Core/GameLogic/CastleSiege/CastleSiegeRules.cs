// <copyright file="CastleSiegeRules.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CastleSiege;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Views.CastleSiege;

/// <summary>The formulas and limits of the castle siege.</summary>
public static class CastleSiegeRules
{
    /// <summary>The number of the gates.</summary>
    public const short GateNumber = 277;

    /// <summary>The number of the guardian statues.</summary>
    public const short StatueNumber = 283;

    /// <summary>The highest tax of merchants and the chaos machine, in percent.</summary>
    public const int MaximumTaxPercent = 3;

    /// <summary>The highest price for the hunting zone.</summary>
    public const int MaximumHuntZonePrice = 300_000;

    /// <summary>The step of the price for the hunting zone.</summary>
    public const int HuntZonePriceStep = 10_000;

    /// <summary>What the owner can take out of the treasury on one day.</summary>
    public const long MaximumDailyWithdrawal = 50_000_000;

    /// <summary>The highest number of alliances which attack.</summary>
    public const int MaximumAttackers = 3;

    /// <summary>Gets the score by which the attackers are chosen.</summary>
    /// <param name="marks">The number of marks.</param>
    /// <param name="memberCount">The number of members.</param>
    /// <param name="masterTotalLevel">The level and the master level of the guild master.</param>
    /// <returns>The score.</returns>
    public static int GetScore(int marks, int memberCount, int masterTotalLevel) => (int)Math.Clamp((5L * marks) + memberCount + (masterTotalLevel / 4), 0, int.MaxValue);

    /// <summary>Gets the tax for a price.</summary>
    /// <param name="price">The price without tax.</param>
    /// <param name="percent">The rate. More than the highest one doesn't count.</param>
    /// <returns>The tax.</returns>
    public static long GetTax(long price, int percent) => price * Math.Clamp(percent, 0, MaximumTaxPercent) / 100;

    /// <summary>Gets what a repair costs.</summary>
    /// <param name="settings">The settings.</param>
    /// <param name="structure">The gate or statue.</param>
    /// <param name="maximumHealth">Its highest health.</param>
    /// <returns>The price.</returns>
    public static long GetRepairPrice(CastleSiegeConfiguration settings, CastleSiegeNpcState structure, int maximumHealth)
    {
        var (perPoint, levels) = structure.MonsterNumber == GateNumber
            ? (settings.GateRepairCostPerHealthPoint, structure.DefenseLevel)
            : (settings.StatueRepairCostPerHealthPoint, structure.DefenseLevel + structure.RegenLevel);
        return ((long)Math.Max(0, maximumHealth - structure.CurrentHp) * perPoint) + ((long)levels * settings.RepairCostPerUpgradeLevel);
    }

    /// <summary>Determines whether a tax is possible.</summary>
    /// <param name="type">The kind of tax.</param>
    /// <param name="value">The rate, or the price for the hunting zone.</param>
    /// <returns><c>true</c> if it is.</returns>
    public static bool IsTaxValid(CastleSiegeTaxType type, uint value) => type switch
    {
        CastleSiegeTaxType.ChaosMachine or CastleSiegeTaxType.Store => value <= MaximumTaxPercent,
        CastleSiegeTaxType.HuntingZoneEntranceFee => value <= MaximumHuntZonePrice && value % HuntZonePriceStep == 0,
        _ => false,
    };

    /// <summary>Gets the upgrades of a kind of structure.</summary>
    /// <param name="settings">The settings.</param>
    /// <param name="number">The number of the structure.</param>
    /// <param name="type">The kind of upgrade.</param>
    /// <returns>The upgrades; <c>null</c> if the structure doesn't have this kind.</returns>
    public static IEnumerable<CastleSiegeUpgradeDefinition>? GetUpgrades(CastleSiegeConfiguration settings, short number, CastleSiegeUpgradeType type) => (number, type) switch
    {
        (GateNumber, CastleSiegeUpgradeType.Defense) => settings.GateDefenseUpgrades,
        (GateNumber, CastleSiegeUpgradeType.Life) => settings.GateLifeUpgrades,
        (StatueNumber, CastleSiegeUpgradeType.Defense) => settings.StatueDefenseUpgrades,
        (StatueNumber, CastleSiegeUpgradeType.Life) => settings.StatueLifeUpgrades,
        (StatueNumber, CastleSiegeUpgradeType.Regen) => settings.StatueRegenUpgrades,
        _ => null,
    };

    /// <summary>Gets the highest health of a structure.</summary>
    /// <param name="settings">The settings.</param>
    /// <param name="number">The number of the structure.</param>
    /// <param name="lifeLevel">The level of its life.</param>
    /// <returns>The health; 0 if the settings don't have the level.</returns>
    public static int GetMaximumHealth(CastleSiegeConfiguration settings, short number, byte lifeLevel)
        => GetUpgrades(settings, number, CastleSiegeUpgradeType.Life)?.FirstOrDefault(x => x.Level == lifeLevel)?.Value ?? 0;

    /// <summary>Gives the castle to the alliance which has captured it. The sides swap, and the new owner begins without taxes and money.</summary>
    /// <param name="data">The data of the castle.</param>
    /// <param name="capturingSide">The side which has captured it.</param>
    /// <returns><c>false</c> if no alliance attacks on this side.</returns>
    public static bool TryChangeOwner(CastleSiegeData data, CastleSiegeJoinSide capturingSide)
    {
        if (capturingSide is not (CastleSiegeJoinSide.Attack1 or CastleSiegeJoinSide.Attack2 or CastleSiegeJoinSide.Attack3)
            || data.Guilds.FirstOrDefault(x => x.Side == capturingSide && x.IsAllianceMaster) is not { } master)
        {
            return false;
        }

        foreach (var guild in data.Guilds)
        {
            guild.Side = guild.Side == capturingSide ? CastleSiegeJoinSide.Defense
                : guild.Side == CastleSiegeJoinSide.Defense ? capturingSide
                : guild.Side;
        }

        (data.IsOccupied, data.OwnerGuildId) = (true, master.GuildId);
        (data.TaxChaos, data.TaxStore, data.TaxHunt, data.TributeMoney, data.IsHuntZoneEnabled) = (0, 0, 0, 0, false);
        return true;
    }
}
