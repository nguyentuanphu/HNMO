// <copyright file="HostMoveChecklistPlanner.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Interfaces;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

/// <summary>Target environment for a host move (<c>HVR-110-HOST-MOVE-PLANNER</c>).</summary>
public enum HostMoveTargetKind
{
    /// <summary>Moving from one Windows PC to another Windows PC.</summary>
    WindowsPcToPc = 0,

    /// <summary>Moving from a Windows PC to a VPS (Windows or Linux).</summary>
    WindowsPcToVps = 1,
}

/// <summary>Single step in the localized EN/VI host migration checklist.</summary>
public sealed record HostMoveStep(
    int StepNumber,
    string TitleEn,
    string TitleVi,
    string DetailEn,
    string DetailVi);

/// <summary>Deterministic migration readiness and step-by-step move plan.</summary>
public sealed record HostMovePlan(
    bool CanProceed,
    string? BlockCode,
    string? BlockMessageEn,
    string? BlockMessageVi,
    string DpapiNoticeEn,
    string DpapiNoticeVi,
    IReadOnlyList<HostMoveStep> Steps);

/// <summary>
/// Deterministic host migration checklist &amp; verifier (<c>PC -&gt; PC</c> and <c>PC -&gt; VPS</c>):
/// validates pre-move backup SHA-256, warns that Windows DPAPI-encrypted secrets must be re-entered on the new machine,
/// checks target PG16 readiness, and emits EN + VI step-by-step move instructions.
/// </summary>
public static partial class HostMoveChecklistPlanner
{
    /// <summary>Builds and validates a host migration plan.</summary>
    public static HostMovePlan Plan(
        HostMoveTargetKind targetKind,
        string? verifiedBackupSha256Hex,
        int targetPgMajorVersion,
        int targetMaxPreparedTransactions,
        int targetPgMaxConnections,
        int configuredRealms,
        IReadOnlyList<int> requiredPublicPorts)
    {
        ArgumentNullException.ThrowIfNull(requiredPublicPorts);

        const string dpapiEn = "Windows DPAPI-encrypted secrets (database password, Stripe/OAuth keys, backup key) are bound to the old machine and must be re-entered on the new host.";
        const string dpapiVi = "Các bí mật mã hóa bằng Windows DPAPI (mật khẩu DB, khóa Stripe/OAuth, khóa sao lưu) gắn với máy cũ và cần nhập lại trên máy mới.";

        if (string.IsNullOrWhiteSpace(verifiedBackupSha256Hex)
            || !Sha256HexRegex().IsMatch(verifiedBackupSha256Hex.Trim()))
        {
            return new HostMovePlan(
                CanProceed: false,
                BlockCode: "missing_verified_backup_sha256",
                BlockMessageEn: "Migration blocked: create and SHA-256 verify a full backup before moving to a new host.",
                BlockMessageVi: "Đã chặn di chuyển: hãy tạo và xác minh SHA-256 bản sao lưu đầy đủ trước khi chuyển máy.",
                DpapiNoticeEn: dpapiEn,
                DpapiNoticeVi: dpapiVi,
                Steps: []);
        }

        if (targetPgMajorVersion < Pg16UpgradePreflightChecker.RequiredMajorVersion || targetMaxPreparedTransactions <= 0)
        {
            return new HostMovePlan(
                CanProceed: false,
                BlockCode: "target_pg16_not_ready",
                BlockMessageEn: "Migration blocked: target PostgreSQL must be >= 16 with max_prepared_transactions > 0.",
                BlockMessageVi: "Đã chặn di chuyển: PostgreSQL đích phải >= 16 và bật max_prepared_transactions > 0.",
                DpapiNoticeEn: dpapiEn,
                DpapiNoticeVi: dpapiVi,
                Steps: []);
        }

        var poolEval = DatabaseConnectionLimits.EvaluatePg16PoolBudget(configuredRealms, Math.Max(1, targetPgMaxConnections), includeSharedHost: true);
        if (poolEval.ExceedsCapacity)
        {
            return new HostMovePlan(
                CanProceed: false,
                BlockCode: "target_pg16_pool_exceeded",
                BlockMessageEn: poolEval.WarningEn,
                BlockMessageVi: poolEval.WarningVi,
                DpapiNoticeEn: dpapiEn,
                DpapiNoticeVi: dpapiVi,
                Steps: []);
        }

        var portsText = requiredPublicPorts.Count > 0
            ? string.Join(", ", requiredPublicPorts)
            : "none";

        var firewallEn = targetKind == HostMoveTargetKind.WindowsPcToVps
            ? string.Create(CultureInfo.InvariantCulture, $"Open VPS security-group / firewall ports ({portsText}) and keep PostgreSQL bound to loopback/private LAN only.")
            : string.Create(CultureInfo.InvariantCulture, $"Allow Windows Firewall / router UPnP forwarding for ports ({portsText}) on the new PC.");

        var firewallVi = targetKind == HostMoveTargetKind.WindowsPcToVps
            ? string.Create(CultureInfo.InvariantCulture, $"Mở cổng tường lửa / security group trên VPS ({portsText}) và chỉ cho PostgreSQL nghe nội bộ.")
            : string.Create(CultureInfo.InvariantCulture, $"Mở Windows Firewall / UPnP router cho các cổng ({portsText}) trên máy PC mới.");

        var steps = new[]
        {
            new HostMoveStep(
                1,
                "Stop old host cleanly",
                "Dừng máy cũ an toàn",
                "Drain players and stop all realms on the source PC so no writes occur after backup.",
                "Ngắt kết nối người chơi và dừng toàn bộ season trên máy cũ để không phát sinh dữ liệu mới."),
            new HostMoveStep(
                2,
                "Transfer verified backup",
                "Chuyển bản sao lưu đã xác minh",
                string.Create(CultureInfo.InvariantCulture, $"Copy the backup archive (SHA-256 {verifiedBackupSha256Hex.Trim()[..12]}...) and re-verify checksum on the target."),
                string.Create(CultureInfo.InvariantCulture, $"Chép tệp sao lưu (SHA-256 {verifiedBackupSha256Hex.Trim()[..12]}...) sang máy mới và kiểm tra lại checksum.")),
            new HostMoveStep(
                3,
                "Re-enter DPAPI secrets & Hub link",
                "Nhập lại bí mật DPAPI & liên kết Hub",
                dpapiEn,
                dpapiVi),
            new HostMoveStep(
                4,
                "Configure firewall & ports",
                "Cấu hình tường lửa & cổng",
                firewallEn,
                firewallVi),
            new HostMoveStep(
                5,
                "Restore & run preflight",
                "Khôi phục & kiểm tra trước khi chạy",
                "Restore the backup on the target PG16 instance and run pre-flight checks before opening to players.",
                "Khôi phục dữ liệu vào PostgreSQL 16 trên máy mới và chạy kiểm tra sẵn sàng trước khi mở cho người chơi."),
        };

        return new HostMovePlan(
            CanProceed: true,
            BlockCode: null,
            BlockMessageEn: null,
            BlockMessageVi: null,
            DpapiNoticeEn: dpapiEn,
            DpapiNoticeVi: dpapiVi,
            Steps: steps);
    }

    [GeneratedRegex("^[0-9a-fA-F]{64}$", RegexOptions.CultureInvariant)]
    private static partial Regex Sha256HexRegex();
}
