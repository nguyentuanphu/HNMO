// <copyright file="CastleSiegeRules.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CastleSiege;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Views.CastleSiege;
using HNMO.Pathfinding;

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

    /// <summary>The step of the price for the hunting zone in the client. The server takes any number.</summary>
    public const int HuntZonePriceStep = 10_000;

    /// <summary>The highest number of alliances which attack.</summary>
    public const int MaximumAttackers = 3;

    /// <summary>The default damage reduction percentage between opposing sides during an active siege (0 disables).</summary>
    public const int DefaultOpposingSideDamageReductionPercent = 40;

    /// <summary>Applies the opposing-side siege damage reduction percentage.</summary>
    /// <param name="damage">The damage before the siege reduction.</param>
    /// <param name="reductionPercent">The reduction percentage; values &lt;= 0 disable the reduction and values &gt; 100 clamp to 100.</param>
    /// <returns>The adjusted damage (at least 1 when <paramref name="damage"/> is positive).</returns>
    public static int ApplyOpposingSideDamageReduction(int damage, int reductionPercent)
    {
        if (damage <= 0 || reductionPercent <= 0)
        {
            return damage;
        }

        var clamped = Math.Clamp(reductionPercent, 0, 100);
        return Math.Max(1, (int)Math.Round(damage * (1.0 - (clamped / 100.0))));
    }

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
        CastleSiegeTaxType.HuntingZoneEntranceFee => value <= MaximumHuntZonePrice,
        _ => false,
    };

    /// <summary>Determines whether something can be destroyed and has a stored state.</summary>
    /// <param name="number">The number of the kind.</param>
    /// <returns><c>true</c> for gates and statues.</returns>
    public static bool IsStructure(short number) => number is GateNumber or StatueNumber;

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

        SetOwner(data, master.GuildId);
        return true;
    }

    /// <summary>Gives the castle to a guild, which begins without taxes and money.</summary>
    /// <param name="data">The data of the castle.</param>
    /// <param name="guildId">The guild.</param>
    public static void SetOwner(CastleSiegeData data, Guid guildId)
    {
        (data.IsOccupied, data.OwnerGuildId) = (true, guildId);
        (data.TaxChaos, data.TaxStore, data.TaxHunt, data.TributeMoney, data.IsHuntZoneEnabled) = (0, 0, 0, 0, false);
    }

    /// <summary>Gets the tiles which a gate blocks.</summary>
    /// <param name="place">The place of the gate.</param>
    /// <returns>The first and the last tile.</returns>
    public static (byte StartX, byte StartY, byte EndX, byte EndY) GetGateArea(Point place)
    {
        var (x, y) = (Math.Clamp(place.X - 3, 0, 250), Math.Clamp((int)place.Y, 0, 254));
        return ((byte)x, (byte)y, (byte)(x + 5), (byte)(y + 1));
    }

    /// <summary>Determines whether a teleport leads through a gate.</summary>
    /// <param name="area">The tiles of the closed gate.</param>
    /// <param name="from">The start.</param>
    /// <param name="to">The target.</param>
    /// <returns><c>true</c> if a tile of the straight line, with its ends, belongs to the gate.</returns>
    public static bool IsBetween((byte StartX, byte StartY, byte EndX, byte EndY) area, Point from, Point to)
        => GetLine(from, to).Any(tile => tile.X >= area.StartX && tile.X <= area.EndX && tile.Y >= area.StartY && tile.Y <= area.EndY);

    /// <summary>Gets all tiles which a straight line touches. Where it goes exactly through a corner, both tiles beside it count, too.</summary>
    /// <param name="from">The first tile.</param>
    /// <param name="to">The last tile.</param>
    /// <returns>The tiles.</returns>
    public static IEnumerable<(int X, int Y)> GetLine(Point from, Point to)
    {
        var (x, y) = ((int)from.X, (int)from.Y);
        var (width, height) = (Math.Abs(to.X - x), Math.Abs(to.Y - y));
        var (stepX, stepY) = (Math.Sign(to.X - x), Math.Sign(to.Y - y));
        yield return (x, y);
        for (var (column, row) = (0, 0); column < width || row < height;)
        {
            // Which border of the tile comes first.
            var difference = (((2 * column) + 1) * height) - (((2 * row) + 1) * width);
            if (difference == 0)
            {
                yield return (x + stepX, y);
                yield return (x, y + stepY);
            }

            if (difference <= 0)
            {
                (x, column) = (x + stepX, column + 1);
            }

            if (difference >= 0)
            {
                (y, row) = (y + stepY, row + 1);
            }

            yield return (x, y);
        }
    }

    /// <summary>Gets the health which a statue recovers each time.</summary>
    /// <param name="maximumHealth">The highest health.</param>
    /// <param name="percent">The percentage of its upgrade.</param>
    /// <returns>The health.</returns>
    public static int GetRegeneration(int maximumHealth, int percent) => percent <= 0 ? 0 : (int)Math.Max(1, (long)maximumHealth * percent / 100);

    /// <summary>Creates the place of something which the siege sets up. It doesn't come back by itself.</summary>
    /// <param name="definition">What it is.</param>
    /// <param name="map">The map.</param>
    /// <param name="place">The place.</param>
    /// <param name="direction">Where it looks.</param>
    /// <param name="maximumHealth">The highest health.</param>
    /// <returns>The place.</returns>
    internal static MonsterSpawnArea CreateSpawnArea(MonsterDefinition definition, GameMapDefinition map, Point place, Direction direction, int? maximumHealth = null) => new()
    {
        MonsterDefinition = definition,
        GameMap = map,
        X1 = place.X,
        X2 = place.X,
        Y1 = place.Y,
        Y2 = place.Y,
        Direction = direction,
        Quantity = 1,
        SpawnTrigger = SpawnTrigger.ManuallyForEvent,
        MaximumHealthOverride = maximumHealth,
    };
}
