// <copyright file="Pg16PoolBudgetTelemetry.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Interfaces;

using System;

/// <summary>
/// Read-only PostgreSQL 16 connection pool budget telemetry DTO.
/// Contains only numeric capacity metrics and bilingual warnings — never connection strings or credentials.
/// </summary>
/// <param name="ConfiguredRealms">Number of configured playable realms.</param>
/// <param name="PerRealmMaxPool">Effective per-realm connection budget.</param>
/// <param name="ReservedHeadroom">Fixed connections reserved for admin/superuser, auth, Hub/HVR, and migrations.</param>
/// <param name="PgMaxConnections">PostgreSQL <c>max_connections</c> capacity.</param>
/// <param name="IsOverBudget"><c>true</c> when allocated connections plus headroom exceed <paramref name="PgMaxConnections"/>.</param>
/// <param name="WarningEn">English actionable warning when <paramref name="IsOverBudget"/> is <c>true</c>.</param>
/// <param name="WarningVi">Vietnamese actionable warning when <paramref name="IsOverBudget"/> is <c>true</c>.</param>
public sealed record Pg16PoolBudgetTelemetryDto(
    int ConfiguredRealms,
    int PerRealmMaxPool,
    int ReservedHeadroom,
    int PgMaxConnections,
    bool IsOverBudget,
    string? WarningEn,
    string? WarningVi)
{
    /// <summary>Creates a read-only telemetry snapshot for <paramref name="configuredRealms"/> and <paramref name="pgMaxConnections"/>.</summary>
    public static Pg16PoolBudgetTelemetryDto Create(int configuredRealms, int pgMaxConnections, bool includeSharedHost = true)
    {
        var eval = DatabaseConnectionLimits.EvaluatePg16PoolBudget(configuredRealms, pgMaxConnections, includeSharedHost);
        return new Pg16PoolBudgetTelemetryDto(
            ConfiguredRealms: eval.ConfiguredRealms,
            PerRealmMaxPool: eval.PerRealmBudget,
            ReservedHeadroom: eval.Headroom,
            PgMaxConnections: eval.PgMaxConnections,
            IsOverBudget: eval.ExceedsCapacity,
            WarningEn: eval.WarningEn,
            WarningVi: eval.WarningVi);
    }

    /// <summary>Creates a read-only telemetry snapshot from <paramref name="settings"/>.</summary>
    public static Pg16PoolBudgetTelemetryDto FromHostSettings(HostSettings settings, int? pgMaxConnections = null, bool includeSharedHost = true)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var realms = HnmoSeasonInstance.EnabledPlayableSeasons(settings).Count;
        return Create(realms, pgMaxConnections ?? DatabaseConnectionLimits.ServerConnections, includeSharedHost);
    }
}
