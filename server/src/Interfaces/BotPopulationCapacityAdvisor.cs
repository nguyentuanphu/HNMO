// <copyright file="BotPopulationCapacityAdvisor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Interfaces;

using System;
using System.Collections.Generic;
using System.Linq;

/// <summary>Input configuration for <see cref="BotPopulationCapacityAdvisor"/> (<c>HVR-110-BOTS-CAPACITY-ADVISOR</c>).</summary>
/// <param name="BotAccounts">The accounts which the host wants.</param>
/// <param name="CharsPerAccount">The bots of each account.</param>
/// <param name="MaxPlayers">The places of the server.</param>
/// <param name="BotCapacityPct">The share of the places which bots may take.</param>
/// <param name="HostBotLimit">The most bots which this host may have; <c>null</c>, if there is no such limit.</param>
/// <param name="ForbiddenMapNumbers">The numbers of the maps which are forbidden for bots.</param>
/// <param name="ServerMapNumbers">The numbers of the maps which the server has; <c>null</c>, if they are not known.</param>
/// <param name="ComputerCpuCores">The CPU cores of the computer; 0, if they are not known.</param>
/// <param name="ComputerRamMb">The memory of the computer in MB; 0, if it's not known.</param>
public sealed record BotCapacityAdvisorInput(
    int BotAccounts,
    int CharsPerAccount,
    int MaxPlayers,
    double BotCapacityPct,
    int? HostBotLimit,
    IEnumerable<short>? ForbiddenMapNumbers,
    IEnumerable<short>? ServerMapNumbers = null,
    int ComputerCpuCores = 0,
    double ComputerRamMb = 0);

/// <summary>Estimated bot capacity, resource footprint, and EN/VI warnings.</summary>
public sealed record BotCapacityAdvisorResult(
    int RequestedBots,
    int EffectiveAllowedBots,
    int MaxAllowedByCapacityRule,
    bool IsWithinCapacityRule,
    bool IsUnlinkedCapApplied,
    int? ComputerCanCarry,
    double EstimatedCpuCores,
    double EstimatedRamMb,
    IReadOnlyList<string> MissingRecommendedForbiddenMaps,
    IReadOnlyList<string> WarningsEn,
    IReadOnlyList<string> WarningsVi,
    string GuidanceEn,
    string GuidanceVi);

/// <summary>
/// Deterministic bot population capacity advisor (<c>HVR-110-BOTS-CAPACITY-ADVISOR</c>):
/// estimates CPU cores &amp; RAM (<c>~0.35 core / 760 MB</c> at 250 bots, <c>~1.7 core / 1.2 GB</c> at 1,100 bots),
/// validates <c>accounts * charsPerAccount &lt;= maxPlayers * (botCapacityPct / 100)</c>,
/// compares the bots which come online with the limit of the host and with what the computer carries, and warns when
/// Arena or Crywolf Fortress are missing from <c>Maps forbidden for bots</c>.
/// </summary>
public static class BotPopulationCapacityAdvisor
{
    /// <summary>The bots of a host without account when its own limit is not handed over.</summary>
    public const int UnlinkedHostBotCap = 10;

    /// <summary>The number of the map Arena.</summary>
    public const short ArenaMapNumber = 6;

    /// <summary>The number of the map Crywolf Fortress.</summary>
    public const short CrywolfMapNumber = 34;

    /// <summary>The part of the computer which bots may use; the rest is for the server itself, the database and the system.</summary>
    public const double ComputerShareForBots = 0.5;

    private static readonly (short Number, string Name)[] RecommendedForbiddenMaps =
    [
        (ArenaMapNumber, "Arena"),
        (CrywolfMapNumber, "Crywolf Fortress"),
    ];

    /// <summary>Evaluates bot population capacity and hardware footprint.</summary>
    /// <param name="input">Bot capacity input.</param>
    /// <returns>Deterministic <see cref="BotCapacityAdvisorResult"/>.</returns>
    public static BotCapacityAdvisorResult Evaluate(BotCapacityAdvisorInput input)
    {
        ArgumentNullException.ThrowIfNull(input);

        int accounts = Math.Max(0, input.BotAccounts);
        int charsPer = Math.Max(0, input.CharsPerAccount);
        int maxPlayers = Math.Max(0, input.MaxPlayers);
        double pct = double.IsFinite(input.BotCapacityPct) ? Math.Clamp(input.BotCapacityPct, 0.0, 100.0) : 0.0;

        int requestedBots = accounts * charsPer;
        int maxByRule = (int)Math.Floor(maxPlayers * (pct / 100.0));
        bool withinRule = requestedBots <= maxByRule;

        bool unlinkedCapApplied = input.HostBotLimit is { } hostLimit && requestedBots > hostLimit;
        int maxBots = Math.Min(maxByRule, Math.Max(input.HostBotLimit ?? int.MaxValue, 0));

        // Whole accounts come online, see BotServerPartition; the bots above the limit stay offline.
        int effectiveBots = charsPer == 0 ? 0 : Math.Min(accounts, maxBots / charsPer) * charsPer;

        (double cpuCores, double ramMb) = EstimateFootprint(effectiveBots);
        int? canCarry = input.ComputerCpuCores > 0 && input.ComputerRamMb > 0
            ? GetBotsFor(input.ComputerCpuCores * ComputerShareForBots, input.ComputerRamMb * ComputerShareForBots)
            : null;

        var forbiddenMaps = (input.ForbiddenMapNumbers ?? []).ToHashSet();
        var serverMaps = input.ServerMapNumbers?.ToHashSet();
        var missingMaps = RecommendedForbiddenMaps
            .Where(map => !forbiddenMaps.Contains(map.Number) && serverMaps?.Contains(map.Number) != false)
            .Select(map => map.Name)
            .ToList();

        var warningsEn = new List<string>();
        var warningsVi = new List<string>();

        if (!withinRule)
        {
            warningsEn.Add($"Requested bots ({requestedBots}) exceed capacity rule limit ({maxByRule} = {maxPlayers} * {pct:0.#}%).");
            warningsVi.Add($"Số bot yêu cầu ({requestedBots}) vượt giới hạn cho phép ({maxByRule} = {maxPlayers} * {pct:0.#}%).");
        }

        if (unlinkedCapApplied)
        {
            warningsEn.Add($"This server can have up to {input.HostBotLimit} bots at once. With a linked HNMO account up to {maxByRule} fit into its places.");
            warningsVi.Add($"Server này có tối đa {input.HostBotLimit} bot cùng lúc. Liên kết tài khoản HNMO thì số chỗ cho phép tới {maxByRule}.");
        }

        if (effectiveBots > canCarry)
        {
            warningsEn.Add($"{effectiveBots} bots are more than this computer can carry (about {canCarry}). Players may notice lag.");
            warningsVi.Add($"{effectiveBots} bot là quá sức máy tính này (khoảng {canCarry} bot). Người chơi có thể bị giật lag.");
        }

        if (missingMaps.Count > 0)
        {
            string joined = string.Join(", ", missingMaps);
            warningsEn.Add($"Recommended maps missing from 'Maps forbidden for bots': {joined}.");
            warningsVi.Add($"Thiếu bản đồ khuyến nghị trong mục 'Bản đồ cấm bot': {joined}.");
        }

        string guidanceEn = $"Bots: {effectiveBots}/{maxBots} (est. ~{cpuCores:0.##} CPU cores, ~{ramMb:0} MB RAM). Warnings: {warningsEn.Count}.";
        string guidanceVi = $"Bot: {effectiveBots}/{maxBots} (ước tính ~{cpuCores:0.##} nhân CPU, ~{ramMb:0} MB RAM). Cảnh báo: {warningsVi.Count}.";

        return new BotCapacityAdvisorResult(
            requestedBots,
            effectiveBots,
            maxByRule,
            withinRule,
            unlinkedCapApplied,
            canCarry,
            cpuCores,
            ramMb,
            missingMaps,
            warningsEn,
            warningsVi,
            guidanceEn,
            guidanceVi);
    }

    /// <summary>The reverse of <see cref="EstimateFootprint"/>: the most bots for the given cores and memory.</summary>
    private static int GetBotsFor(double cpuCores, double ramMb)
    {
        static double Reverse(double value, double at250, double at1100)
            => value <= at250 ? value / at250 * 250.0 : 250.0 + ((value - at250) / (at1100 - at250) * (1100.0 - 250.0));

        return (int)Math.Min(Reverse(cpuCores, 0.35, 1.7), Reverse(ramMb, 760.0, 1228.8));
    }

    private static (double CpuCores, double RamMb) EstimateFootprint(int bots)
    {
        if (bots <= 0)
        {
            return (0.0, 0.0);
        }

        if (bots <= 250)
        {
            double ratio = bots / 250.0;
            return (Math.Round(ratio * 0.35, 2), Math.Round(ratio * 760.0, 1));
        }

        // Interpolate smoothly from 250 (0.35 core, 760 MB) through 1,100 (1.7 core, 1,228.8 MB = 1.2 GB)
        double t = (bots - 250.0) / (1100.0 - 250.0);
        double cpu = 0.35 + (t * (1.7 - 0.35));
        double ram = 760.0 + (t * (1228.8 - 760.0));
        return (Math.Round(cpu, 2), Math.Round(ram, 1));
    }
}
