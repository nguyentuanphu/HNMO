// <copyright file="NoAutoOpenBrowserGuardTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.Tests;

using System.IO;
using System.Text.RegularExpressions;

/// <summary>
/// Owner rule: HNMO never opens a browser by itself. Every call to <c>OpenBrowser</c>, <c>OpenUrl</c>,
/// or <c>UseShellExecute = true</c> in <c>client/web/{bridge,tray,hostwindow}</c> must be on the approved
/// explicit-user-click allowlist (or non-browser helper) so no new auto-open slips in.
/// </summary>
[TestFixture]
public class NoAutoOpenBrowserGuardTests
{
    private static readonly Regex Pattern = new(
        @"\b(OpenBrowser\s*\(|OpenBrowserForTest\s*\(|OpenUrl\s*\(|UseShellExecute\s*=\s*true)",
        RegexOptions.Compiled);

    /// <summary>
    /// Approved callers mapped to the explicit user click or non-browser reason that allows them.
    /// Adding a new auto-open call anywhere in bridge/tray/hostwindow will fail this test.
    /// </summary>
    private static readonly (string RelativePath, string Substring, string Reason)[] ApprovedCallers =
    [
        ("client/web/bridge/Program.cs", "HandleConsoleOpenShortcut", "Explicit user press of key 'O' in console"),
        ("client/web/bridge/GameLauncher.cs", "internal static bool OpenBrowser(", "Helper definition used only by key 'O' shortcut"),
        ("client/web/bridge/GameLauncher.cs", "shell (default browser)", "Inside OpenBrowser helper definition"),
        ("client/web/bridge/ControlEndpoints.cs", "Verb = \"runas\"", "Elevated non-browser system tool helper (RunElevatedSystemTool)"),
        ("client/web/tray/HostSetupPanel.cs", "Process.Start(new ProcessStartInfo(url)", "Explicit user click on Discord/Zalo/Open in browser button"),
        ("client/web/tray/HostWindowForm.cs", "Process.Start(new ProcessStartInfo(url)", "Explicit user click on community/external link button"),
        ("client/web/tray/HostWindowForm.cs", "explorer.exe", "Explicit user click opening local folder in Explorer"),
        ("client/web/tray/Program.cs", "OpenUrl(parsed.ToString())", "Explicit user click on Create host account / offline sign-up"),
        ("client/web/tray/Program.cs", "OpenUrl(TrayState.GameUrl", "Explicit user click on Open the game (guarded by TrayStatus.Ready)"),
        ("client/web/tray/Program.cs", "OpenUrl(TrayState.AdminUrl", "Explicit user click on Open the admin panel (guarded by TrayStatus.Ready)"),
        ("client/web/tray/Program.cs", "OpenUrl(TrayState.LogUrl", "Explicit user click on Show the log fallback"),
        ("client/web/tray/Program.cs", "notepad.exe", "Explicit user click opening log file in Notepad"),
        ("client/web/tray/Program.cs", "private static void OpenUrl(", "Helper definition"),
        ("client/web/tray/Program.cs", "Process.Start(new ProcessStartInfo(url)", "Inside OpenUrl helper definition"),
    ];

    [Test]
    public void BridgeTrayAndHostWindow_HaveNoUnapprovedBrowserAutoOpenCallers()
    {
        var repoRoot = FindRepoRoot();
        var violations = new List<string>();
        string[] folders = ["client/web/bridge", "client/web/tray", "client/web/hostwindow"];

        foreach (var folder in folders)
        {
            var fullFolder = Path.Combine(repoRoot, folder);
            if (!Directory.Exists(fullFolder))
            {
                continue;
            }

            foreach (var file in Directory.EnumerateFiles(fullFolder, "*.cs", SearchOption.AllDirectories))
            {
                var relPath = Path.GetRelativePath(repoRoot, file).Replace('\\', '/');
                var lines = File.ReadAllLines(file);
                for (var i = 0; i < lines.Length; i++)
                {
                    var line = lines[i];
                    var trimmed = line.TrimStart();
                    if (trimmed.StartsWith("//", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    if (!Pattern.IsMatch(line))
                    {
                        continue;
                    }

                    var windowStart = Math.Max(0, i - 2);
                    var windowEnd = Math.Min(lines.Length - 1, i + 2);
                    var context = string.Join("\n", lines[windowStart..(windowEnd + 1)]);
                    var approved = ApprovedCallers.Any(a =>
                        string.Equals(a.RelativePath, relPath, StringComparison.OrdinalIgnoreCase)
                        && context.Contains(a.Substring, StringComparison.Ordinal));
                    if (!approved)
                    {
                        violations.Add($"{relPath}:{i + 1}: {line.Trim()}");
                    }
                }
            }
        }

        Assert.That(
            violations,
            Is.Empty,
            "Unapproved browser/shell open callers found (HNMO must never open a browser by itself):\n"
            + string.Join("\n", violations));
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
        while (dir is not null)
        {
            if (Directory.Exists(Path.Combine(dir.FullName, "client", "web", "bridge")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate repository root containing client/web/bridge.");
    }
}
