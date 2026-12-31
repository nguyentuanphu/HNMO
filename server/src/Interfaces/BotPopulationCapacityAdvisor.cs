// <copyright file="BotPopulationCapacityAdvisor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Interfaces;

using System;
using System.Collections.Generic;
using System.Linq;

/// <summary>Input configuration for <see cref="BotPopulationCapacityAdvisor"/> (<c>HVR-110-BOTS-CAPACITY-ADVISOR</c>).</summary>
public sealed record BotCapacityAdvisorInput(
    int BotAccounts,
    int CharsPerAccount,
    int MaxPlayers,
    double BotCapacityPct,
    bool IsHostLinked,
    IEnumerable<string>? ForbiddenBotMaps);

/// <summary>Estimated bot capacity, resource footprint, and EN/VI warnings.</summary>
public sealed record BotCapacityAdvisorResult(
    int RequestedBots,
    int EffectiveAllowedBots,
    int MaxAllowedByCapacityRule,
    bool IsWithinCapacityRule,
    bool IsUnlinkedCapApplied,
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
/// enforces the unlinked-host 10-bot cap notice, and warns when <c>Arena</c>/<c>Crywolf</c> are missing
/// from <c>Maps forbidden for bots</c>.
/// </summary>
public static class BotPopulationCapacityAdvisor
{
    /// <summary>Maximum bots allowed on an unlinked host.</summary>
    public const int UnlinkedHostBotCap = 10;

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

        bool unlinkedCapApplied = !input.IsHostLinked && requestedBots > UnlinkedHostBotCap;
        int effectiveBots = unlinkedCapApplied ? UnlinkedHostBotCap : requestedBots;

        (double cpuCores, double ramMb) = EstimateFootprint(effectiveBots);

        var forbiddenSet = new HashSet<string>(
            (input.ForbiddenBotMaps ?? Array.Empty<string>())
                .Where(m => !string.IsNullOrWhiteSpace(m))
                .Select(m => m.Trim()),
            StringComparer.OrdinalIgnoreCase);

        var missingMaps = new List<string>();
        if (!forbiddenSet.Contains("Arena"))
        {
            missingMaps.Add("Arena");
        }

        if (!forbiddenSet.Contains("Crywolf"))
        {
            missingMaps.Add("Crywolf");
        }

        var warningsEn = new List<string>();
        var warningsVi = new List<string>();

        if (!withinRule)
        {
            warningsEn.Add($"Requested bots ({requestedBots}) exceed capacity rule limit ({maxByRule} = {maxPlayers} * {pct:0.#}%).");
            warningsVi.Add($"Số bot yêu cầu ({requestedBots}) vượt giới hạn cho phép ({maxByRule} = {maxPlayers} * {pct:0.#}%).");
        }

        if (unlinkedCapApplied)
        {
            warningsEn.Add($"Unlinked host cap active: capped at {UnlinkedHostBotCap} bots (link host to unlock up to {maxByRule}).");
            warningsVi.Add($"Máy chủ chưa liên kết Hub: giới hạn tối đa {UnlinkedHostBotCap} bot (liên kết Hub để mở khóa tối đa {maxByRule}).");
        }

        if (missingMaps.Count > 0)
        {
            string joined = string.Join(", ", missingMaps);
            warningsEn.Add($"Recommended maps missing from 'Maps forbidden for bots': {joined}.");
            warningsVi.Add($"Thiếu bản đồ khuyến nghị trong mục 'Bản đồ cấm bot': {joined}.");
        }

        string guidanceEn = $"Bots: {effectiveBots}/{maxByRule} (est. ~{cpuCores:0.##} CPU cores, ~{ramMb:0} MB RAM). Warnings: {warningsEn.Count}.";
        string guidanceVi = $"Bot: {effectiveBots}/{maxByRule} (ước tính ~{cpuCores:0.##} nhân CPU, ~{ramMb:0} MB RAM). Cảnh báo: {warningsVi.Count}.";

        return new BotCapacityAdvisorResult(
            requestedBots,
            effectiveBots,
            maxByRule,
            withinRule,
            unlinkedCapApplied,
            cpuCores,
            ramMb,
            missingMaps,
            warningsEn,
            warningsVi,
            guidanceEn,
            guidanceVi);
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
