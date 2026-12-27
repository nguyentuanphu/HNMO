// <copyright file="HostWindowCopyParityTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.HostWindow.Tests;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;

/// <summary>
/// Keeps Windows (<c>client/web/tray</c>) and Linux/macOS (<c>client/web/hostwindow</c>) host window texts aligned
/// and enforces <c>server</c>/<c>Server</c> instead of <c>máy chủ</c>.
/// </summary>
[TestFixture]
public sealed class HostWindowCopyParityTests
{
    private static readonly Regex ActionRegex = new(
        "(?:this\\.ActionButton|this\\.Action)\\(\\s*\"(?<key>[^\"]+)\"\\s*,\\s*\"(?<en>(?:\\\\.|[^\"])*)\"\\s*,\\s*\"(?<vi>(?:\\\\.|[^\"])*)\"",
        RegexOptions.Compiled);

    private static readonly Regex TrayMenuRegex = new(
        "(?:this\\.AddMenuItem\\(menu,\\s*|Add\\(\\s*)\"(?<en>(?:\\\\.|[^\"])*)\"\\s*,\\s*\"(?<vi>(?:\\\\.|[^\"])*)\"|\\(\\s*\"(?<en>(?:\\\\.|[^\"])*)\"\\s*,\\s*\"(?<vi>(?:\\\\.|[^\"])*)\"\\s*,\\s*\\(\\)\\s*=>",
        RegexOptions.Compiled);

    /// <summary>Every shared literal action button key must have identical EN and VI labels on Windows and Linux/macOS.</summary>
    [Test]
    public void SharedActionButtons_MatchBetweenWindowsTrayAndHostWindow()
    {
        var repoRoot = FindRepoRoot();
        var winActions = ParseActions([Path.Combine(repoRoot, "client", "web", "tray", "HostWindowForm.cs")]);
        var hwActions = ParseActions(Directory.GetFiles(Path.Combine(repoRoot, "client", "web", "hostwindow"), "HostWindow*.cs"));

        var shared = winActions.Keys.Intersect(hwActions.Keys, StringComparer.Ordinal).OrderBy(k => k, StringComparer.Ordinal).ToList();
        Assert.That(shared.Count, Is.GreaterThanOrEqualTo(20), "Expected at least 20 shared action keys.");

        Assert.Multiple(() =>
        {
            foreach (var key in shared)
            {
                Assert.That(hwActions[key].En, Is.EqualTo(winActions[key].En), $"EN mismatch for action '{key}'");
                Assert.That(hwActions[key].Vi, Is.EqualTo(winActions[key].Vi), $"VI mismatch for action '{key}'");
            }
        });
    }

    /// <summary>The macOS tray menu items must match the Windows tray menu items in EN and VI.</summary>
    [Test]
    public void TrayMenuItems_MatchBetweenWindowsAndMacOs()
    {
        var repoRoot = FindRepoRoot();
        var winItems = ParseMenuItems(Path.Combine(repoRoot, "client", "web", "tray", "Program.cs"));
        var macItems = ParseMenuItems(Path.Combine(repoRoot, "client", "web", "hostwindow", "Program.cs"));

        // Both files define 7 menu items (Host window uses a constant tuple in hostwindow/Program.cs).
        Assert.That(winItems.Count, Is.EqualTo(7));
        Assert.That(macItems.Count, Is.EqualTo(6));
        Assert.That(winItems[0], Is.EqualTo(("Host window", "Cửa sổ server")));
        Assert.That(macItems, Is.EqualTo(winItems.Skip(1).ToList()));
    }

    /// <summary>Host window files on Windows, Linux, and macOS must use <c>server</c>/<c>Server</c> instead of <c>máy chủ</c>.</summary>
    [Test]
    public void HostWindowFiles_DoNotUseLegacyMayChuTerm()
    {
        var repoRoot = FindRepoRoot();
        var files = Directory.GetFiles(Path.Combine(repoRoot, "client", "web", "tray"), "*.cs")
            .Concat(Directory.GetFiles(Path.Combine(repoRoot, "client", "web", "hostwindow"), "*.cs"))
            .OrderBy(f => f, StringComparer.Ordinal);

        Assert.Multiple(() =>
        {
            foreach (var file in files)
            {
                var lines = File.ReadAllLines(file);
                for (var i = 0; i < lines.Length; i++)
                {
                    var trimmed = lines[i].TrimStart();
                    if (trimmed.StartsWith("//", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    Assert.That(
                        lines[i],
                        Does.Not.Contain("máy chủ").IgnoreCase,
                        $"Legacy term in {Path.GetFileName(file)}:{i + 1}: {trimmed}");
                }
            }
        });
    }

    private static Dictionary<string, (string En, string Vi)> ParseActions(IEnumerable<string> paths)
    {
        var map = new Dictionary<string, (string En, string Vi)>(StringComparer.Ordinal);
        foreach (var path in paths)
        {
            foreach (Match m in ActionRegex.Matches(File.ReadAllText(path)))
            {
                map[m.Groups["key"].Value] = (
                    Regex.Unescape(m.Groups["en"].Value),
                    Regex.Unescape(m.Groups["vi"].Value));
            }
        }

        return map;
    }

    private static List<(string En, string Vi)> ParseMenuItems(string path)
    {
        var items = new List<(string En, string Vi)>();
        foreach (Match m in TrayMenuRegex.Matches(File.ReadAllText(path)))
        {
            items.Add((
                Regex.Unescape(m.Groups["en"].Value),
                Regex.Unescape(m.Groups["vi"].Value)));
        }

        return items;
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (Directory.Exists(Path.Combine(dir.FullName, "client", "web", "tray")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate repository root.");
    }
}
