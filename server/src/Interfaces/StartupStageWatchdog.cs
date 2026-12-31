// <copyright file="StartupStageWatchdog.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Interfaces;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

/// <summary>Ordered per-realm startup phase (<c>HVR-110-STARTUP-WATCHDOG</c>).</summary>
public enum StartupStage
{
    /// <summary>PostgreSQL 16 service startup and readiness check.</summary>
    Pg16 = 0,

    /// <summary>EF Core schema migration and initial game data seeding.</summary>
    SchemaMigration = 1,

    /// <summary>ConnectServer listener initialization.</summary>
    ConnectServer = 2,

    /// <summary>GameServer map &amp; realm initialization.</summary>
    GameServer = 3,

    /// <summary>Web / AdminPanel readiness probe.</summary>
    WebReadiness = 4,

    /// <summary>All startup stages completed.</summary>
    Ready = 5,
}

/// <summary>Per-realm startup progress input for <see cref="StartupStageWatchdog"/>.</summary>
public sealed record StartupStageInput(
    string RealmId,
    StartupStage CurrentStage,
    double ElapsedSecondsInStage,
    bool IsFirstSeed = false,
    string? LogDirectory = null);

/// <summary>Watchdog evaluation for a single realm.</summary>
public sealed record StartupWatchdogRealmResult(
    string RealmId,
    StartupStage CurrentStage,
    double ElapsedSecondsInStage,
    double BudgetSeconds,
    bool IsStuck,
    string? LogFileToInspect,
    string MessageEn,
    string MessageVi);

/// <summary>Multi-realm startup watchdog summary.</summary>
public sealed record StartupWatchdogSummary(
    bool AnyStuck,
    int TotalRealms,
    int StuckRealms,
    IReadOnlyList<StartupWatchdogRealmResult> Realms,
    string SummaryEn,
    string SummaryVi);

/// <summary>
/// Deterministic multi-realm startup stage-timeout &amp; stuck-stage watchdog (<c>HVR-110-STARTUP-WATCHDOG</c>):
/// tracks <c>PG16 -&gt; SchemaMigration -&gt; ConnectServer -&gt; GameServer -&gt; WebReadiness</c>,
/// flags any stage exceeding its budget (accounting for slower first-seed migrations), and produces
/// EN/VI diagnostics naming the exact stuck phase and log file to inspect.
/// </summary>
public static class StartupStageWatchdog
{
    /// <summary>Gets the timeout budget in seconds for a startup stage.</summary>
    /// <param name="stage">Current startup stage.</param>
    /// <param name="isFirstSeed">Whether this boot is performing a first-time database seed.</param>
    /// <returns>Budget in seconds.</returns>
    public static double GetStageBudgetSeconds(StartupStage stage, bool isFirstSeed) => stage switch
    {
        StartupStage.Pg16 => 30.0,
        StartupStage.SchemaMigration => isFirstSeed ? 240.0 : 60.0,
        StartupStage.ConnectServer => 20.0,
        StartupStage.GameServer => 45.0,
        StartupStage.WebReadiness => 20.0,
        StartupStage.Ready => double.PositiveInfinity,
        _ => 30.0,
    };

    /// <summary>Gets the expected log file name for a startup stage.</summary>
    /// <param name="stage">Startup stage.</param>
    /// <returns>Log file name.</returns>
    public static string GetLogFileName(StartupStage stage) => stage switch
    {
        StartupStage.Pg16 => "pg16-startup.log",
        StartupStage.SchemaMigration => "schema-migration.log",
        StartupStage.ConnectServer => "connectserver.log",
        StartupStage.GameServer => "gameserver.log",
        StartupStage.WebReadiness => "web-readiness.log",
        _ => "host-startup.log",
    };

    /// <summary>Evaluates a single realm's startup stage against its budget.</summary>
    /// <param name="input">Realm startup input.</param>
    /// <returns>Deterministic <see cref="StartupWatchdogRealmResult"/>.</returns>
    public static StartupWatchdogRealmResult EvaluateRealm(StartupStageInput input)
    {
        ArgumentNullException.ThrowIfNull(input);

        string realmId = string.IsNullOrWhiteSpace(input.RealmId) ? "unknown-realm" : input.RealmId.Trim();
        double elapsed = double.IsNaN(input.ElapsedSecondsInStage) || input.ElapsedSecondsInStage < 0
            ? 0.0
            : input.ElapsedSecondsInStage;

        if (input.CurrentStage == StartupStage.Ready)
        {
            return new StartupWatchdogRealmResult(
                realmId,
                input.CurrentStage,
                elapsed,
                0.0,
                false,
                null,
                $"Realm '{realmId}' is ready.",
                $"Realm '{realmId}' đã sẵn sàng.");
        }

        double budget = GetStageBudgetSeconds(input.CurrentStage, input.IsFirstSeed);
        string logFileName = GetLogFileName(input.CurrentStage);
        string logPath = string.IsNullOrWhiteSpace(input.LogDirectory)
            ? logFileName
            : Path.Combine(input.LogDirectory.Trim(), logFileName);

        bool isStuck = elapsed > budget;
        if (isStuck)
        {
            return new StartupWatchdogRealmResult(
                realmId,
                input.CurrentStage,
                elapsed,
                budget,
                true,
                logPath,
                $"Realm '{realmId}' stuck in {input.CurrentStage} ({elapsed:0.#}s > {budget:0.#}s budget). Inspect '{logPath}'.",
                $"Realm '{realmId}' bị kẹt ở bước {input.CurrentStage} ({elapsed:0.#}s > giới hạn {budget:0.#}s). Kiểm tra tệp '{logPath}'.");
        }

        return new StartupWatchdogRealmResult(
            realmId,
            input.CurrentStage,
            elapsed,
            budget,
            false,
            null,
            $"Realm '{realmId}' starting ({input.CurrentStage}: {elapsed:0.#}s / {budget:0.#}s).",
            $"Realm '{realmId}' đang khởi động ({input.CurrentStage}: {elapsed:0.#}s / {budget:0.#}s).");
    }

    /// <summary>Evaluates all realms and produces a combined EN/VI watchdog summary.</summary>
    /// <param name="realms">Realm startup inputs.</param>
    /// <returns>Combined <see cref="StartupWatchdogSummary"/>.</returns>
    public static StartupWatchdogSummary EvaluateAll(IEnumerable<StartupStageInput>? realms)
    {
        var results = (realms ?? Array.Empty<StartupStageInput>())
            .Where(r => r is not null)
            .Select(EvaluateRealm)
            .ToList();

        int stuckCount = results.Count(r => r.IsStuck);
        bool anyStuck = stuckCount > 0;

        string summaryEn = anyStuck
            ? $"Startup watchdog alert: {stuckCount}/{results.Count} realm(s) exceeded stage timeout."
            : $"Startup healthy: {results.Count} realm(s) within stage budgets.";

        string summaryVi = anyStuck
            ? $"Cảnh báo khởi động: {stuckCount}/{results.Count} realm vượt quá thời gian chờ."
            : $"Khởi động bình thường: {results.Count} realm trong giới hạn thời gian.";

        return new StartupWatchdogSummary(anyStuck, results.Count, stuckCount, results, summaryEn, summaryVi);
    }
}
