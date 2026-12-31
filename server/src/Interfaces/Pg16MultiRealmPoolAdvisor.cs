// <copyright file="Pg16MultiRealmPoolAdvisor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Interfaces;

using System;

/// <summary>Multi-realm PG16 connection pool scaling advice (<c>HVR-110-PG16-POOL-ADVISOR</c>).</summary>
public sealed record Pg16PoolAdvisorResult(
    int ActiveRealmCount,
    int EffectivePerRealmPoolSize,
    int SharedHostConnections,
    int BackupReserveConnections,
    int TotalRequiredConnections,
    int MaxConnectionsBudget,
    bool IsWithinSafeBudget,
    bool IsScaledForFivePlusRealms,
    string GuidanceEn,
    string GuidanceVi);

/// <summary>
/// Deterministic PG16 multi-season connection pool advisor (<c>HVR-110-PG16-POOL-ADVISOR</c>):
/// computes total required PG16 connections across <c>N</c> active realms + Shared Host + backup reserve
/// (<c>max_connections = 300</c>), applies <c>Math.Max(2, baseSize * 4 / activeRealmCount)</c> when
/// <c>activeRealmCount &gt; 4</c>, verifies <c>TotalRequiredConnections &lt;= max_connections - backupReserve</c>,
/// and emits EN/VI host guidance when <c>N &gt;= 5</c>.
/// </summary>
public static class Pg16MultiRealmPoolAdvisor
{
    /// <summary>Default PostgreSQL 16 <c>max_connections</c> budget.</summary>
    public const int DefaultMaxConnections = 300;

    /// <summary>Default per-realm base pool size for up to 4 realms.</summary>
    public const int DefaultBasePerRealmPoolSize = 55;

    /// <summary>Default Shared Host connection pool allocation.</summary>
    public const int DefaultSharedHostConnections = 24;

    /// <summary>Default reserved connections for backups, migrations, and superuser maintenance.</summary>
    public const int DefaultBackupReserveConnections = 16;

    /// <summary>Evaluates PG16 pool scaling for <paramref name="activeRealmCount"/> active realms.</summary>
    /// <param name="activeRealmCount">Number of active realms (&gt;= 1).</param>
    /// <param name="basePerRealmPoolSize">Base per-realm pool size (default 55).</param>
    /// <param name="sharedHostConnections">Shared Host pool size (default 24).</param>
    /// <param name="backupReserveConnections">Backup/maintenance reserve (default 16).</param>
    /// <param name="maxConnections">PG16 <c>max_connections</c> (default 300).</param>
    /// <returns>Deterministic <see cref="Pg16PoolAdvisorResult"/>.</returns>
    public static Pg16PoolAdvisorResult Evaluate(
        int activeRealmCount,
        int basePerRealmPoolSize = DefaultBasePerRealmPoolSize,
        int sharedHostConnections = DefaultSharedHostConnections,
        int backupReserveConnections = DefaultBackupReserveConnections,
        int maxConnections = DefaultMaxConnections)
    {
        int realms = Math.Max(1, activeRealmCount);
        int baseSize = Math.Max(2, basePerRealmPoolSize);
        int shared = Math.Max(0, sharedHostConnections);
        int reserve = Math.Max(0, backupReserveConnections);
        int maxConn = Math.Max(10, maxConnections);

        int effectivePerRealm = realms > 4
            ? Math.Max(2, (baseSize * 4) / realms)
            : baseSize;

        int realmConnections = realms * effectivePerRealm;
        int totalRequired = realmConnections + shared + reserve;
        int usableBudget = maxConn - reserve;
        bool withinSafeBudget = (realmConnections + shared) <= usableBudget && totalRequired <= maxConn;
        bool isScaled = realms > 4;

        string guidanceEn = !withinSafeBudget
            ? $"PG16 budget exceeded: {totalRequired}/{maxConn} connections ({realms} realms x {effectivePerRealm} + {shared} shared + {reserve} reserve). Reduce per-realm pool or raise max_connections."
            : realms >= 5
                ? $"5+ realm scaling active ({realms} realms): per-realm pool scaled from {baseSize} to {effectivePerRealm} ({totalRequired}/{maxConn} total incl. {shared} shared + {reserve} reserve)."
                : $"Standard PG16 pool ({realms} realm(s) x {effectivePerRealm} + {shared} shared + {reserve} reserve = {totalRequired}/{maxConn}).";

        string guidanceVi = !withinSafeBudget
            ? $"Vượt ngưỡng kết nối PG16: {totalRequired}/{maxConn} ({realms} realm x {effectivePerRealm} + {shared} Shared Host + {reserve} dự phòng sao lưu). Hãy giảm pool mỗi realm hoặc tăng max_connections."
            : realms >= 5
                ? $"Đang bật tự cân bằng cho 5+ realm ({realms} realm): giảm pool mỗi realm từ {baseSize} xuống {effectivePerRealm} (tổng {totalRequired}/{maxConn} gồm {shared} Shared Host + {reserve} dự phòng)."
                : $"Cấu hình PG16 tiêu chuẩn ({realms} realm x {effectivePerRealm} + {shared} Shared Host + {reserve} dự phòng = {totalRequired}/{maxConn}).";

        return new Pg16PoolAdvisorResult(
            realms,
            effectivePerRealm,
            shared,
            reserve,
            totalRequired,
            maxConn,
            withinSafeBudget,
            isScaled,
            guidanceEn,
            guidanceVi);
    }
}
