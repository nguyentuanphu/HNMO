// <copyright file="SharedDbTopologyValidator.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Interfaces;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

/// <summary>Database sharing mode for a realm (<c>HVR-110-SHARED-DB-TOPOLOGY</c>).</summary>
public enum SharedDbTopologyMode
{
    /// <summary>All enabled realms share one database (no 2PC coordinator required).</summary>
    SameDatabase = 0,

    /// <summary>At least one realm uses its own database while sharing accounts/coins (requires 2PC).</summary>
    SeparateDatabaseSharedCoins = 1,
}

/// <summary>Database descriptor for one enabled realm.</summary>
public sealed record RealmDatabaseSpec(
    string SeasonKey,
    string RealmDatabaseName,
    string SharedCoinDatabaseName);

/// <summary>Deterministic validation result for shared-DB vs separate-DB 2PC topology.</summary>
public sealed record SharedDbTopologyResult(
    SharedDbTopologyMode Mode,
    bool RequiresTwoPhaseCommit,
    bool IsValid,
    IReadOnlyList<string> SeparateDatabaseRealms,
    string MessageEn,
    string MessageVi,
    string? RemediationEn,
    string? RemediationVi);

/// <summary>
/// Deterministic validator distinguishing same-DB realms (2PC optional) from separate-DB shared-coin realms
/// (<c>max_prepared_transactions &gt;= 64</c> required, with EN/VI <c>postgresql.conf</c> remediation).
/// </summary>
public static class SharedDbTopologyValidator
{
    /// <summary>Minimum <c>max_prepared_transactions</c> required for separate-DB shared-coin 2PC.</summary>
    public const int RequiredPreparedTransactions = DatabaseConnectionLimits.ServerMaxPreparedTransactions;

    /// <summary>Validates <paramref name="realms"/> against <paramref name="maxPreparedTransactions"/>.</summary>
    public static SharedDbTopologyResult Validate(
        IReadOnlyList<RealmDatabaseSpec> realms,
        int maxPreparedTransactions)
    {
        ArgumentNullException.ThrowIfNull(realms);
        ArgumentOutOfRangeException.ThrowIfNegative(maxPreparedTransactions);

        var separateRealms = realms
            .Where(r => !string.Equals(r.RealmDatabaseName.Trim(), r.SharedCoinDatabaseName.Trim(), StringComparison.OrdinalIgnoreCase))
            .Select(r => r.SeasonKey)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(k => k, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        if (separateRealms.Length == 0)
        {
            return new SharedDbTopologyResult(
                Mode: SharedDbTopologyMode.SameDatabase,
                RequiresTwoPhaseCommit: false,
                IsValid: true,
                SeparateDatabaseRealms: [],
                MessageEn: "All configured realms use the same database; two-phase commit (2PC) is not required.",
                MessageVi: "Tất cả season đang dùng chung một cơ sở dữ liệu; không bắt buộc bật giao dịch hai pha (2PC).",
                RemediationEn: null,
                RemediationVi: null);
        }

        var listText = string.Join(", ", separateRealms);
        if (maxPreparedTransactions < RequiredPreparedTransactions)
        {
            return new SharedDbTopologyResult(
                Mode: SharedDbTopologyMode.SeparateDatabaseSharedCoins,
                RequiresTwoPhaseCommit: true,
                IsValid: false,
                SeparateDatabaseRealms: separateRealms,
                MessageEn: string.Create(CultureInfo.InvariantCulture, $"Separate-DB shared-coin realms ({listText}) require max_prepared_transactions >= {RequiredPreparedTransactions}, but PostgreSQL has {maxPreparedTransactions}."),
                MessageVi: string.Create(CultureInfo.InvariantCulture, $"Các season dùng DB riêng chia sẻ coin ({listText}) yêu cầu max_prepared_transactions >= {RequiredPreparedTransactions}, nhưng PostgreSQL đang để {maxPreparedTransactions}."),
                RemediationEn: string.Create(CultureInfo.InvariantCulture, $"Set max_prepared_transactions = {RequiredPreparedTransactions} in postgresql.conf and restart PostgreSQL."),
                RemediationVi: string.Create(CultureInfo.InvariantCulture, $"Hãy đặt max_prepared_transactions = {RequiredPreparedTransactions} trong postgresql.conf rồi khởi động lại PostgreSQL."));
        }

        return new SharedDbTopologyResult(
            Mode: SharedDbTopologyMode.SeparateDatabaseSharedCoins,
            RequiresTwoPhaseCommit: true,
            IsValid: true,
            SeparateDatabaseRealms: separateRealms,
            MessageEn: string.Create(CultureInfo.InvariantCulture, $"Separate-DB shared-coin realms ({listText}) verified with max_prepared_transactions={maxPreparedTransactions}."),
            MessageVi: string.Create(CultureInfo.InvariantCulture, $"Các season dùng DB riêng chia sẻ coin ({listText}) đạt yêu cầu với max_prepared_transactions={maxPreparedTransactions}."),
            RemediationEn: null,
            RemediationVi: null);
    }
}
