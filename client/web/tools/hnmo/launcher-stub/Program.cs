// <copyright file="Program.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace HNMO.ServerLauncher;

internal static class Program
{
    internal static string SingleInstanceMutexName(string rootDir)
    {
        var normalized = Path.GetFullPath(rootDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).ToLowerInvariant();
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(normalized)))[..16];
        return $@"Local\HNMO.Server.Launcher.{hash}";
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AllocConsole();

    [STAThread]
    private static int Main(string[] args)
    {
        bool headless = string.Equals(Environment.GetEnvironmentVariable("HNMO_LAUNCHER_HEADLESS"), "1", StringComparison.Ordinal);
        bool wantsConsole = LauncherGuard.WantsConsoleWindow(args) || LauncherGuard.IsPassthroughCliCommand(args);
        if (wantsConsole && !headless)
        {
            AllocConsole();
        }

        string rootDir = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        using var singleInstance = new Mutex(initiallyOwned: true, SingleInstanceMutexName(rootDir), out bool createdNew);
        if (!createdNew && !LauncherGuard.IsPassthroughCliCommand(args))
        {
            return (int)LauncherExitCode.Ok;
        }
        var outcome = LauncherGuard.Evaluate(
            rootDir,
            isNetworkDrive: path =>
            {
                try
                {
                    var root = Path.GetPathRoot(path);
                    return !string.IsNullOrEmpty(root) && new DriveInfo(root).DriveType == DriveType.Network;
                }
                catch
                {
                    return false;
                }
            });

        if (!outcome.CanLaunch)
        {
            ShowError(outcome, headless || wantsConsole);
            return (int)outcome.ExitCode;
        }

        if (outcome.AppDir is not null)
        {
            LauncherGuard.StripMarkOfTheWeb(outcome.AppDir);
        }

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = outcome.TargetDotnetPath ?? outcome.TargetBinaryPath!,
                WorkingDirectory = Path.GetDirectoryName(outcome.TargetBinaryPath) ?? rootDir,
                UseShellExecute = false,
                CreateNoWindow = !wantsConsole,
            };

            if (outcome.TargetDotnetPath is not null)
            {
                psi.ArgumentList.Add(outcome.TargetBinaryPath!);
                psi.Environment["DOTNET_ROOT"] = Path.GetDirectoryName(outcome.TargetDotnetPath)!;
            }

            foreach (string arg in args)
            {
                psi.ArgumentList.Add(arg);
            }

            using var child = Process.Start(psi);
            if (child is null)
            {
                WriteCrashLog(outcome.DataDir ?? rootDir, "Process.Start returned null.");
                return (int)LauncherExitCode.ChildCrash;
            }

            child.WaitForExit();
            return child.ExitCode == 0 ? (int)LauncherExitCode.Ok : child.ExitCode;
        }
        catch (Exception ex)
        {
            WriteCrashLog(outcome.DataDir ?? rootDir, ex.ToString());
            ShowRawError(
                $"HNMO Server failed to start. See data/logs/launcher-crash.log.\n{ex.Message}",
                $"HNMO Server không thể khởi động. Xem data/logs/launcher-crash.log.\n{ex.Message}",
                headless || wantsConsole);
            return (int)LauncherExitCode.ChildCrash;
        }
    }

    private static void ShowError(LauncherPreflightOutcome outcome, bool consoleOnly)
        => ShowRawError(outcome.MessageEn, outcome.MessageVi, consoleOnly);

    private static void ShowRawError(string en, string vi, bool consoleOnly)
    {
        bool isVi = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase);
        string msg = isVi ? vi : en;
        if (consoleOnly)
        {
            Console.Error.WriteLine(msg);
            return;
        }

        MessageBox.Show(msg, "HNMO Server", MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }

    private static void WriteCrashLog(string dataDir, string details)
    {
        try
        {
            string logsDir = Path.Combine(dataDir, "logs");
            Directory.CreateDirectory(logsDir);
            File.AppendAllText(
                Path.Combine(logsDir, "launcher-crash.log"),
                $"[{DateTimeOffset.UtcNow:O}] {details}{Environment.NewLine}");
        }
        catch
        {
            // Ignore secondary logging errors.
        }
    }
}
