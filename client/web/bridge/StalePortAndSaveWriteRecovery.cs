// <copyright file="StalePortAndSaveWriteRecovery.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace HNMO.Web;

/// <summary>Result of checking port 44406 for a stale local <c>HNMO.Startup.exe</c> process.</summary>
internal sealed record StalePortRecoveryPlan(
    bool StaleServerDetected,
    int Port,
    int? OwnerPid,
    string? OwnerProcessName,
    bool CanStopSafely,
    string ActionLabelEn,
    string ActionLabelVi,
    string MessageEn,
    string MessageVi);

/// <summary>Result of checking NTFS/Read-Only write permissions on <c>save/</c> or <c>data/</c>.</summary>
internal sealed record SaveWriteCheckResult(
    bool Writable,
    bool AclRepaired,
    bool ReadOnlyAttributeDetected,
    string MessageEn,
    string MessageVi);

/// <summary>
/// Detects a stale local <c>HNMO.Startup.exe</c> holding port <c>44406</c>, surfaces a safe EN/VI
/// <b>Stop Stale Server &amp; Retry</b> recovery path, and checks NTFS/Read-Only write permissions on <c>save/</c>.
/// </summary>
internal static class StalePortAndSaveWriteRecovery
{
    public const int DefaultConnectServerPort = 44406;

    /// <summary>Returns <c>true</c> if <paramref name="processName"/> is a recognized HNMO server process.</summary>
    public static bool IsRecognizedHnmoProcess(string? processName)
    {
        if (string.IsNullOrWhiteSpace(processName))
        {
            return false;
        }

        string name = Path.GetFileNameWithoutExtension(processName.Trim());
        return name.Equals("HNMO.Startup", StringComparison.OrdinalIgnoreCase)
               || name.Equals("HNMO", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Evaluates whether <paramref name="port"/> is held by a stale local <c>HNMO.Startup.exe</c>.</summary>
    public static StalePortRecoveryPlan EvaluateStalePort(
        int port,
        bool portOccupied,
        int? ownerPid,
        string? ownerProcessName)
    {
        if (!portOccupied)
        {
            return new StalePortRecoveryPlan(
                StaleServerDetected: false,
                port,
                ownerPid,
                ownerProcessName,
                CanStopSafely: false,
                "Continue",
                "Tiếp tục",
                $"Port {port} is free.",
                $"Cổng {port} đang trống.");
        }

        bool isHnmo = IsRecognizedHnmoProcess(ownerProcessName) && ownerPid is > 0;
        if (isHnmo)
        {
            return new StalePortRecoveryPlan(
                StaleServerDetected: true,
                port,
                ownerPid,
                ownerProcessName,
                CanStopSafely: true,
                "Stop Stale Server & Retry",
                "Dừng máy chủ cũ & Thử lại",
                $"A previous {ownerProcessName} process (PID {ownerPid}) is still holding port {port}. Click \"Stop Stale Server & Retry\" to close it cleanly and start.",
                $"Tiến trình {ownerProcessName} cũ (PID {ownerPid}) vẫn đang giữ cổng {port}. Bấm \"Dừng máy chủ cũ & Thử lại\" để đóng sạch và khởi động lại.");
        }

        string procDesc = string.IsNullOrWhiteSpace(ownerProcessName) ? "another process" : ownerProcessName;
        return new StalePortRecoveryPlan(
            StaleServerDetected: false,
            port,
            ownerPid,
            ownerProcessName,
            CanStopSafely: false,
            "Retry",
            "Thử lại",
            $"Port {port} is in use by {procDesc} (PID {ownerPid?.ToString() ?? "unknown"}). Stop that program or change the ConnectServer port.",
            $"Cổng {port} đang bị {procDesc} (PID {ownerPid?.ToString() ?? "không rõ"}) chiếm dụng. Hãy tắt chương trình đó hoặc đổi cổng ConnectServer.");
    }

    /// <summary>Stops only a verified stale HNMO process and reports whether recovery succeeded.</summary>
    public static async Task<bool> StopStaleServerAndRetryAsync(
        StalePortRecoveryPlan plan,
        Func<int, CancellationToken, Task<bool>> stopProcessByPidAsync,
        CancellationToken cancellationToken = default)
    {
        if (!plan.StaleServerDetected || !plan.CanStopSafely || plan.OwnerPid is not > 0)
        {
            return false;
        }

        return await stopProcessByPidAsync(plan.OwnerPid.Value, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Verifies NTFS/Read-Only writeability of <paramref name="saveDir"/>, invoking
    /// <see cref="FolderRights.EnsureForCurrentUser"/> when needed and clearing/reporting Read-Only blocks.
    /// </summary>
    public static SaveWriteCheckResult CheckAndRepairSaveWriteAccess(
        string saveDir,
        Func<string, bool>? writeProbe = null)
    {
        if (string.IsNullOrWhiteSpace(saveDir))
        {
            return new SaveWriteCheckResult(
                Writable: false,
                AclRepaired: false,
                ReadOnlyAttributeDetected: false,
                "Save folder path is empty.",
                "Đường dẫn thư mục save trống.");
        }

        bool aclRepaired = false;
        bool readOnlyAttr = false;

        try
        {
            Directory.CreateDirectory(saveDir);
            var info = new DirectoryInfo(saveDir);
            readOnlyAttr = (info.Attributes & FileAttributes.ReadOnly) == FileAttributes.ReadOnly;
            aclRepaired = FolderRights.EnsureForCurrentUser(saveDir);
        }
        catch
        {
            // Fall through to deterministic write probe.
        }

        bool writable = writeProbe is not null ? writeProbe(saveDir) : ProbeWritable(saveDir);
        if (writable)
        {
            return new SaveWriteCheckResult(
                Writable: true,
                AclRepaired: aclRepaired,
                ReadOnlyAttributeDetected: readOnlyAttr,
                "Save folder is writable.",
                "Thư mục save có quyền ghi bình thường.");
        }

        return new SaveWriteCheckResult(
            Writable: false,
            AclRepaired: aclRepaired,
            ReadOnlyAttributeDetected: readOnlyAttr,
            $"Cannot write to \"{saveDir}\" (NTFS permissions or Read-Only lock). Grant Modify rights to your Windows user or move HNMO to a writable local folder.",
            $"Không thể ghi vào \"{saveDir}\" (bị khóa quyền NTFS hoặc thuộc tính Chỉ đọc). Hãy cấp quyền Modify cho tài khoản Windows của bạn hoặc chuyển HNMO sang thư mục cục bộ có quyền ghi.");
    }

    private static bool ProbeWritable(string dir)
    {
        try
        {
            string probe = Path.Combine(dir, $".save-write-probe-{Guid.NewGuid():N}.tmp");
            File.WriteAllText(probe, "ok");
            File.Delete(probe);
            return true;
        }
        catch
        {
            return false;
        }
    }
}
