// <copyright file="HostPreflightChecker.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Startup;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;

/// <summary>Input snapshot for <see cref="HostPreflightChecker"/>.</summary>
internal sealed record HostPreflightInput(
    IReadOnlySet<int> OccupiedTcpPorts,
    long FreeDiskBytes,
    bool PostgresDataDirExists,
    bool PostgresDataDirWritable,
    bool EmptyUnseededSchemaDetected = false,
    bool ServerClientSameFolderCollision = false,
    string? InstallFolder = null);

/// <summary>Non-destructive preflight result with EN/VI blockers and warnings.</summary>
internal sealed record HostPreflightResult(
    bool CanStart,
    IReadOnlyList<string> BlockersEn,
    IReadOnlyList<string> BlockersVi,
    IReadOnlyList<string> WarningsEn,
    IReadOnlyList<string> WarningsVi,
    IReadOnlyList<string> NoticesEn,
    IReadOnlyList<string> NoticesVi);

/// <summary>
/// Non-destructive host preflight checker verifying required ports (<c>44406</c>, <c>55901</c>, <c>8080</c>),
/// free disk space (<c>&gt;= 2 GB</c>), PostgreSQL data directory health, empty-schema auto-recovery readiness,
/// and server/client same-folder collision safety.
/// </summary>
internal static class HostPreflightChecker
{
    /// <summary>Minimum recommended free disk space (2 GB).</summary>
    public const long MinRecommendedFreeDiskBytes = 2L * 1024 * 1024 * 1024;

    /// <summary>Default HNMO host ports checked before startup.</summary>
    public static readonly IReadOnlyList<(int Port, string RoleEn, string RoleVi)> RequiredPorts =
    [
        (44406, "ConnectServer", "ConnectServer"),
        (55901, "GameServer", "GameServer"),
        (8080, "Web / Admin", "Web / Admin"),
    ];

    /// <summary>Evaluates host preflight state from an injectable <see cref="HostPreflightInput"/>.</summary>
    public static HostPreflightResult Evaluate(HostPreflightInput input)
    {
        ArgumentNullException.ThrowIfNull(input);

        var blockersEn = new List<string>();
        var blockersVi = new List<string>();
        var warningsEn = new List<string>();
        var warningsVi = new List<string>();
        var noticesEn = new List<string>();
        var noticesVi = new List<string>();

        foreach (var (port, roleEn, roleVi) in RequiredPorts)
        {
            if (input.OccupiedTcpPorts.Contains(port))
            {
                blockersEn.Add($"Port {port} ({roleEn}) is already in use; stop the conflicting process or change the port in settings.");
                blockersVi.Add($"Cổng {port} ({roleVi}) đang được sử dụng; hãy tắt tiến trình xung đột hoặc đổi cổng trong cài đặt.");
            }
        }

        if (input.FreeDiskBytes < MinRecommendedFreeDiskBytes)
        {
            double freeGb = Math.Max(0, input.FreeDiskBytes) / (1024.0 * 1024.0 * 1024.0);
            warningsEn.Add($"Low free disk space ({freeGb:F2} GB < 2.00 GB); PostgreSQL WAL and backups may fail.");
            warningsVi.Add($"Dung lượng ổ đĩa trống thấp ({freeGb:F2} GB < 2.00 GB); PostgreSQL WAL và sao lưu có thể lỗi.");
        }

        if (!input.PostgresDataDirExists)
        {
            warningsEn.Add("PostgreSQL data directory does not exist yet; ensure local PostgreSQL is initialized.");
            warningsVi.Add("Thư mục dữ liệu PostgreSQL chưa tồn tại; hãy bảo đảm PostgreSQL cục bộ đã được khởi tạo.");
        }
        else if (!input.PostgresDataDirWritable)
        {
            blockersEn.Add("PostgreSQL data directory is not writable by the current user.");
            blockersVi.Add("Người dùng hiện tại không có quyền ghi vào thư mục dữ liệu PostgreSQL.");
        }

        if (input.EmptyUnseededSchemaDetected)
        {
            noticesEn.Add("Empty unseeded schema detected (0 accounts/characters/configuration); Empty-Schema Auto-Recovery will resume initial seeding.");
            noticesVi.Add("Phát hiện schema trống chưa nạp dữ liệu (0 tài khoản/nhân vật/cấu hình); hệ thống sẽ tự động tiếp tục khởi tạo.");
        }

        if (input.ServerClientSameFolderCollision)
        {
            string loc = string.IsNullOrWhiteSpace(input.InstallFolder) ? "this folder" : input.InstallFolder.Trim();
            blockersEn.Add($"HNMO Server and HNMO Client are unpacked into the same folder ({loc}); unpack HNMO Client into a separate folder.");
            blockersVi.Add($"HNMO Server và HNMO Client đang giải nén chung một thư mục ({loc}); hãy giải nén HNMO Client sang thư mục riêng.");
        }

        return new HostPreflightResult(
            CanStart: blockersEn.Count == 0,
            BlockersEn: blockersEn,
            BlockersVi: blockersVi,
            WarningsEn: warningsEn,
            WarningsVi: warningsVi,
            NoticesEn: noticesEn,
            NoticesVi: noticesVi);
    }

    /// <summary>Probes live local TCP listeners and disk free space non-destructively.</summary>
    public static HostPreflightResult ProbeLive(
        string installFolder,
        string? postgresDataDir,
        bool emptyUnseededSchemaDetected = false,
        bool serverClientSameFolderCollision = false)
    {
        var activePorts = IPGlobalProperties.GetIPGlobalProperties()
            .GetActiveTcpListeners()
            .Select(ep => ep.Port)
            .ToHashSet();

        long freeBytes = MinRecommendedFreeDiskBytes;
        try
        {
            var root = Path.GetPathRoot(Path.GetFullPath(installFolder));
            if (!string.IsNullOrEmpty(root))
            {
                freeBytes = new DriveInfo(root).AvailableFreeSpace;
            }
        }
        catch
        {
            freeBytes = 0;
        }

        bool pgExists = !string.IsNullOrWhiteSpace(postgresDataDir) && Directory.Exists(postgresDataDir);
        bool pgWritable = pgExists;

        return Evaluate(new HostPreflightInput(
            OccupiedTcpPorts: activePorts,
            FreeDiskBytes: freeBytes,
            PostgresDataDirExists: pgExists,
            PostgresDataDirWritable: pgWritable,
            EmptyUnseededSchemaDetected: emptyUnseededSchemaDetected,
            ServerClientSameFolderCollision: serverClientSameFolderCollision,
            InstallFolder: installFolder));
    }
}
