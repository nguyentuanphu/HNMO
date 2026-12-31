// <copyright file="EmptySchemaRecoveryGuard.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

using System;
using System.IO;

namespace HNMO.Web;

/// <summary>Decision returned by <see cref="EmptySchemaRecoveryGuard"/>.</summary>
internal enum EmptySchemaRecoveryAction
{
    Healthy = 0,
    AutoReseed = 1,
    RefusePlayerDataPresent = 2,
    RetryLimitReached = 3,
}

/// <summary>Result of evaluating whether an empty/interrupted schema can be safely re-seeded.</summary>
internal sealed record EmptySchemaRecoveryDecision(
    EmptySchemaRecoveryAction Action,
    string MessageEn,
    string MessageVi);

/// <summary>
/// Guards Empty-Schema Auto-Recovery so an interrupted first start cleanly re-runs idempotent seeders
/// once when <c>Account</c> and <c>Character</c> are empty, while failing closed if player data exists.
/// </summary>
internal static class EmptySchemaRecoveryGuard
{
    private const string RetryMarkerFileName = "empty-schema-recovery.attempts";

    /// <summary>Evaluates recovery eligibility and persists a single-retry guard in <paramref name="stateDir"/>.</summary>
    public static EmptySchemaRecoveryDecision Evaluate(
        long accountCount,
        long characterCount,
        long catalogSeedRowCount,
        bool startupHitNoDataInstalledError,
        string stateDir,
        int maxRetries = 1)
    {
        bool emptyCatalog = catalogSeedRowCount <= 0 || startupHitNoDataInstalledError;
        if (!emptyCatalog)
        {
            return new EmptySchemaRecoveryDecision(
                EmptySchemaRecoveryAction.Healthy,
                "Database catalog seed state is healthy.",
                "Dữ liệu khởi tạo cơ sở dữ liệu bình thường.");
        }

        if (accountCount > 0 || characterCount > 0)
        {
            return new EmptySchemaRecoveryDecision(
                EmptySchemaRecoveryAction.RefusePlayerDataPresent,
                "Catalog seed data appears incomplete while player accounts or characters already exist. Auto-reseed was blocked to protect player saves; restore from data/backups/.",
                "Dữ liệu cấu hình gốc bị thiếu trong khi đã có tài khoản hoặc nhân vật người chơi. Hệ thống chặn nạp lại tự động để bảo vệ dữ liệu; hãy khôi phục từ data/backups/.");
        }

        Directory.CreateDirectory(stateDir);
        string markerPath = Path.Combine(stateDir, RetryMarkerFileName);
        int attempts = 0;
        if (File.Exists(markerPath) && int.TryParse(File.ReadAllText(markerPath).Trim(), out int parsed))
        {
            attempts = parsed;
        }

        if (attempts >= Math.Max(1, maxRetries))
        {
            return new EmptySchemaRecoveryDecision(
                EmptySchemaRecoveryAction.RetryLimitReached,
                "Empty-schema auto-recovery already ran once and did not resolve the issue. Restore a backup or re-initialize data/pgdata.",
                "Tự động khôi phục schema trống đã chạy một lần nhưng chưa khắc phục được. Hãy khôi phục bản sao lưu hoặc khởi tạo lại data/pgdata.");
        }

        File.WriteAllText(markerPath, (attempts + 1).ToString());
        return new EmptySchemaRecoveryDecision(
            EmptySchemaRecoveryAction.AutoReseed,
            "Empty unseeded schema detected with 0 player records; running one-time idempotent seed recovery.",
            "Phát hiện schema trống chưa có dữ liệu người chơi; đang tự động chạy lại khởi tạo an toàn một lần.");
    }
}
