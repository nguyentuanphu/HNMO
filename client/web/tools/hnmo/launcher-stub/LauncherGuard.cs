// <copyright file="LauncherGuard.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace HNMO.ServerLauncher
{

/// <summary>Deterministic exit codes for <c>HNMO Server.exe</c>.</summary>
internal enum LauncherExitCode
{
    Ok = 0,
    UnextractedZip = 10,
    MissingAppRuntime = 11,
    MissingDataPacks = 12,
    NotWritable = 13,
    ClientCollision = 14,
    ChildCrash = 15,
    UpdateLocked = 16,
    UncOrNetworkShare = 17,
}

/// <summary>Result of pre-launch checks performed by <see cref="LauncherGuard"/>.</summary>
internal sealed record LauncherPreflightOutcome(
    LauncherExitCode ExitCode,
    string MessageEn,
    string MessageVi,
    string? TargetBinaryPath = null,
    string? TargetDotnetPath = null,
    string? AppDir = null,
    string? DataDir = null)
{
    public bool CanLaunch => this.ExitCode == LauncherExitCode.Ok;
}

/// <summary>
/// Pure, testable pre-launch checks and native Mark-of-the-Web cleanup for <c>HNMO Server.exe</c>.
/// </summary>
internal static class LauncherGuard
{
    private static readonly string[] PassthroughCliFlags =
    [
        "--create-admin",
        "--reset-admin-password",
        "--move-world-data-back",
        "--uninstall-cleanup",
    ];

    private static readonly string[] ConsoleFlags =
    [
        "/window",
        "--window",
        "/console",
        "--console",
        "-window",
        "--foreground",
    ];

    /// <summary>Checks whether <paramref name="path"/> is a UNC or network-share path (e.g. Parallels <c>\\Mac\Home\Downloads\...</c>).</summary>
    public static bool IsUncOrNetworkPath(string? path, Func<string, bool>? isNetworkDrive = null)
    {
        if (path is null || string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        string trimmed = path!.Trim();
        if (trimmed.StartsWith(@"\\", StringComparison.Ordinal) || trimmed.StartsWith("//", StringComparison.Ordinal))
        {
            return true;
        }

        if (!IsPathFullyQualifiedCompat(trimmed))
        {
            return true;
        }

        if (Uri.TryCreate(trimmed, UriKind.Absolute, out var uri) && uri.IsUnc)
        {
            return true;
        }

        if (isNetworkDrive is not null && isNetworkDrive(trimmed))
        {
            return true;
        }

        return false;
    }

    private static bool IsPathFullyQualifiedCompat(string path)
    {
#if NETFRAMEWORK
        if (path.Length >= 3 && char.IsLetter(path[0]) && path[1] == ':' && (path[2] == '\\' || path[2] == '/'))
        {
            return true;
        }

        return path.StartsWith(@"\\", StringComparison.Ordinal) || path.StartsWith("//", StringComparison.Ordinal);
#else
        return Path.IsPathFullyQualified(path);
#endif
    }

    /// <summary>Checks whether the folder looks like an unextracted Windows Explorer zip temp directory.</summary>
    public static bool IsInsideUnextractedZip(string? rootDir)
    {
        if (rootDir is null || string.IsNullOrWhiteSpace(rootDir))
        {
            return true;
        }

        string normalized = rootDir!.Replace('/', '\\');
        return normalized.IndexOf(@"\Temp\Temp", StringComparison.OrdinalIgnoreCase) >= 0
               && normalized.IndexOf(".zip", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    /// <summary>
    /// Returns <see langword="false"/> when launching the desktop launcher window (<c>Start HNMO.exe</c>)
    /// so <c>HNMO Server.exe</c> exits immediately (allowing updates to replace it and letting a second
    /// double-click reach the tray's show-window signal).
    /// </summary>
    public static bool ShouldWaitForChild(string? targetBinaryPath, bool wantsConsole, bool headless)
    {
        if (wantsConsole || headless || string.IsNullOrEmpty(targetBinaryPath))
        {
            return true;
        }

        return !string.Equals(Path.GetFileName(targetBinaryPath), "Start HNMO.exe", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Evaluates all first-run safety checks before spawning <c>app/launcher/Start HNMO.exe</c> (or <c>app/web/HNMO.exe</c> when headless).</summary>
    public static LauncherPreflightOutcome Evaluate(
        string rootDir,
        Func<string, bool>? isNetworkDrive = null,
        Func<string, bool>? isDirWritable = null,
        bool preferHeadless = false)
    {
        if (IsUncOrNetworkPath(rootDir, isNetworkDrive))
        {
            return new LauncherPreflightOutcome(
                LauncherExitCode.UncOrNetworkShare,
                $"HNMO Server cannot run from a network share or UNC path ({rootDir}). Copy this folder to a local drive (such as the HNMO-Server folder on your system drive) — or use the native macOS build if you are on a Mac.",
                $"HNMO Server không thể chạy từ đường dẫn mạng hoặc thư mục chia sẻ ({rootDir}). Hãy chép thư mục này sang ổ đĩa cục bộ (ví dụ thư mục HNMO-Server trên ổ hệ thống) — hoặc dùng bản macOS gốc nếu bạn đang dùng Mac.");
        }

        if (IsInsideUnextractedZip(rootDir))
        {
            return new LauncherPreflightOutcome(
                LauncherExitCode.UnextractedZip,
                "Extract HNMO Server before starting. Right-click the archive, choose Extract All, then open HNMO Server.exe.",
                "Hãy giải nén HNMO Server trước khi chạy. Nhấp chuột phải vào tệp nén, chọn Giải nén tất cả, rồi mở HNMO Server.exe.");
        }

        // Support clean 1.1.0 layout (app/ + save/) as well as legacy 1.0.9 root layout.
        string appDir = Directory.Exists(Path.Combine(rootDir, "app"))
            ? Path.Combine(rootDir, "app")
            : rootDir;
        string dataDir = Path.Combine(rootDir, "save");

        string updateLock = Path.Combine(dataDir, "updates", "update.lock");
        if (File.Exists(updateLock))
        {
            return new LauncherPreflightOutcome(
                LauncherExitCode.UpdateLocked,
                "An update is currently finishing. Please wait a moment and try again.",
                "Bản cập nhật đang hoàn tất. Vui lòng đợi một lát rồi thử lại.");
        }

        if (HasClientCollision(rootDir, appDir))
        {
            return new LauncherPreflightOutcome(
                LauncherExitCode.ClientCollision,
                "Desktop Client files were found in the same folder as HNMO Server. Move the Desktop Client to a separate folder (HNMO-Client on your system drive).",
                "Phát hiện tệp Desktop Client nằm chung thư mục với HNMO Server. Hãy chuyển Desktop Client sang thư mục riêng (HNMO-Client trên ổ hệ thống).");
        }

        string trayExe = Path.Combine(appDir, "launcher", "Start HNMO.exe");
        string webDir = Path.Combine(appDir, "web");
        string exePath = Path.Combine(webDir, "HNMO.exe");
        string dllPath = Path.Combine(webDir, "HNMO.dll");
        string portableDotnet = Path.Combine(appDir, "runtime", "win-x64", "dotnet.exe");

        string? targetBinary = null;
        string? targetDotnet = null;
        if (!preferHeadless && File.Exists(trayExe))
        {
            targetBinary = trayExe;
        }
        else if (File.Exists(portableDotnet) && File.Exists(dllPath))
        {
            targetDotnet = portableDotnet;
            targetBinary = dllPath;
        }
        else if (File.Exists(exePath))
        {
            targetBinary = exePath;
        }
        else if (File.Exists(dllPath))
        {
            targetBinary = dllPath;
        }
        else
        {
            return new LauncherPreflightOutcome(
                LauncherExitCode.MissingAppRuntime,
                "Program files are incomplete (missing app/web/HNMO). Re-extract or repair HNMO Server.",
                "Tệp chương trình bị thiếu (không thấy app/web/HNMO). Hãy giải nén lại hoặc sửa cài đặt HNMO Server.");
        }

        if (!HasGameDataPacks(rootDir, appDir, dataDir))
        {
            return new LauncherPreflightOutcome(
                LauncherExitCode.MissingDataPacks,
                "Game data packs are missing. Ensure app/Data/packs or Data/packs is present.",
                "Thiếu gói dữ liệu trò chơi. Hãy kiểm tra thư mục app/Data/packs hoặc Data/packs.");
        }

        bool writable = isDirWritable is not null ? isDirWritable(dataDir) : ProbeDirectoryWritable(dataDir);
        if (!writable)
        {
            return new LauncherPreflightOutcome(
                LauncherExitCode.NotWritable,
                "Cannot write to the data folder. Move HNMO Server to a writable folder such as HNMO-Server on your system drive.",
                "Không thể ghi vào thư mục dữ liệu. Hãy chuyển HNMO Server sang thư mục có quyền ghi như HNMO-Server trên ổ hệ thống.");
        }

        return new LauncherPreflightOutcome(
            LauncherExitCode.Ok,
            "Ready",
            "Sẵn sàng",
            targetBinary,
            targetDotnet,
            appDir,
            dataDir);
    }

    /// <summary>Detects Desktop Client files placed inside the Server root directory.</summary>
    public static bool HasClientCollision(string rootDir, string appDir)
    {
        return File.Exists(Path.Combine(rootDir, "HNMO Client.exe"))
               || File.Exists(Path.Combine(rootDir, "HNMO.ClientLauncher.exe"))
               || Directory.Exists(Path.Combine(rootDir, "client"))
               || File.Exists(Path.Combine(appDir, "HNMO Client.exe"));
    }

    /// <summary>Checks whether game data packs exist in <c>app/Data</c> or legacy <c>Data/</c>.</summary>
    public static bool HasGameDataPacks(string rootDir, string appDir, string dataDir)
    {
        return Directory.Exists(Path.Combine(appDir, "Data", "packs"))
               || Directory.Exists(Path.Combine(appDir, "Data", "Monsters"))
               || Directory.Exists(Path.Combine(rootDir, "Data", "packs"))
               || Directory.Exists(Path.Combine(rootDir, "Data", "Monsters"));
    }

    /// <summary>Returns <c>true</c> if any argument requests a diagnostic console window.</summary>
    public static bool WantsConsoleWindow(string[] args)
        => args.Any(a => ConsoleFlags.Contains(a, StringComparer.OrdinalIgnoreCase));

    /// <summary>Returns <c>true</c> if arguments contain a pass-through CLI command.</summary>
    public static bool IsPassthroughCliCommand(string[] args)
        => args.Length > 0 && PassthroughCliFlags.Contains(args[0], StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Natively removes NTFS <c>Zone.Identifier</c> alternate data streams inside <paramref name="appDir"/> ONLY,
    /// without invoking PowerShell and without touching <c>data/</c> or <c>save/</c>.
    /// </summary>
    public static int StripMarkOfTheWeb(string appDir)
    {
        if (!Directory.Exists(appDir))
        {
            return 0;
        }

        int stripped = 0;
        foreach (string file in Directory.EnumerateFiles(appDir, "*", SearchOption.AllDirectories))
        {
            string ads = file + ":Zone.Identifier";
            try
            {
                if (File.Exists(ads))
                {
                    File.Delete(ads);
                    stripped++;
                }
            }
            catch
            {
                // Best-effort per file; never fail startup if an ADS cannot be deleted.
            }
        }

        return stripped;
    }

    private static bool ProbeDirectoryWritable(string dir)
    {
        try
        {
            Directory.CreateDirectory(dir);
            string probe = Path.Combine(dir, $".write-probe-{Guid.NewGuid():N}.tmp");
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
}

#if NETFRAMEWORK
namespace System.Runtime.CompilerServices
{
    internal static class IsExternalInit
    {
    }
}
#endif
