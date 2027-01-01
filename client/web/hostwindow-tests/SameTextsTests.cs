// <copyright file="SameTextsTests.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.HostWindow.Tests;

using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using NUnit.Framework;

/// <summary>Both host windows say the same in English and Vietnamese.</summary>
[TestFixture]
public sealed partial class SameTextsTests
{
    /// <summary>What only Linux says: its alerts aren't called "Windows alerts", and its window isn't an icon next to the clock.</summary>
    private static readonly string[] OnlyLinux =
    [
        "Desktop alert: season stopped or restarted", "Desktop alert: backup failed", "Desktop alert: disk low", "Desktop alert: update ready",

        // Windows writes these in another form or doesn't say them.
        "Internet: not set up", "Opened the log.", "HNMO stopped by itself. Open the log to see why?", "The backup failed.",
        // Shown on Linux only when the desktop offers no tray icon area.
        "Open HNMO again to show this window again.",
        // Linux hostwindow-only UI labels (collapsible quick help, figures toggle, and dynamic community link status).
        "Quick help | Trợ giúp nhanh",
        "• Start, restart or stop HNMO and each season independently.",
        "Loading figures... | Đang tải số liệu...",
        "▾ Hide figures | ▾ Ẩn số liệu",
        "▸ Figures | ▸ Số liệu",
        "Opened {}. | Đã mở {}.",
    ];

    [Test]
    public void EveryTextOfTheLinuxWindowIsTheOneOfTheWindowsWindow()
    {
        var web = Path.GetFullPath(Path.Combine(Here(), "..", ".."));
        var windows = Pairs(Path.Combine(web, "tray"));
        var linux = Pairs(Path.Combine(web, "hostwindow"));
        Assert.That(windows, Has.Count.GreaterThan(150), "the texts of the Windows window were not found");
        Assert.That(linux.Except(windows).Where(p => !OnlyLinux.Any(o => p.StartsWith(o, StringComparison.Ordinal))), Is.Empty);
    }

    private static HashSet<string> Pairs(string folder) =>
        [.. Directory.GetFiles(folder, "*.cs").SelectMany(f => Pair().Matches(File.ReadAllText(f))).Where(m => !"),".Contains(m.Groups[1].Value.FirstOrDefault(',')) && (m.Groups[1].Value.Contains(' ') || m.Groups[2].Value.Any(c => c > 127))).Select(m => Hole().Replace(m.Groups[1].Value + " | " + m.Groups[2].Value, "{}"))];

    private static string Here([CallerFilePath] string file = "") => file;

    // Looks ahead only, so that the second text of a call can also be the first of the next pair.
    [GeneratedRegex("""\$?"(?=((?:[^"\\]|\\.)*)",\s*\$?"((?:[^"\\]|\\.)*)")""")]
    private static partial Regex Pair();

    [GeneratedRegex(@"\{[^{}]*\}")]
    private static partial Regex Hole();
}
