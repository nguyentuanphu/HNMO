// <copyright file="LocaleKeyCoverageTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using NUnit.Framework;

/// <summary>
/// Guards against adding new English localization keys in the desktop game, launcher, or AdminPanel
/// without adding them to the Vietnamese file (baseline-guarded for pre-existing legacy gaps). HNMO supports English and
/// Vietnamese (owner, 2026-12-31).
/// </summary>
[TestFixture]
public sealed class LocaleKeyCoverageTests
{
    private static readonly IReadOnlyDictionary<string, int> DesktopMissingBaselines = new Dictionary<string, int>(StringComparer.Ordinal)
    {
        ["Game.vi.resx"] = 1142,
        ["Dialog.vi.resx"] = 0,
        ["Editor.vi.resx"] = 0,
        ["Metadata.vi.resx"] = 0,
    };

    private static readonly IReadOnlyDictionary<string, int> AdminPanelMissingBaselines = new Dictionary<string, int>(StringComparer.Ordinal)
    {
        ["Resources.vi.resx"] = 0,
    };

    /// <summary>
    /// Verifies that no new English keys in <c>client/src/Localization/*.en.resx</c> are missing in Vietnamese.
    /// </summary>
    [Test]
    public void DesktopLocalization_NoNewMissingKeysComparedToEnglish()
    {
        var root = FindRepoRoot();
        var dir = Path.Combine(root, "client", "src", "Localization");
        var failures = new List<string>();

        foreach (var group in new[] { "Game", "Dialog", "Editor", "Metadata" })
        {
            var enPath = Path.Combine(dir, $"{group}.en.resx");
            var enKeys = ReadResxKeys(enPath);
            foreach (var file in Directory.GetFiles(dir, $"{group}.vi.resx"))
            {
                var name = Path.GetFileName(file);
                var keys = ReadResxKeys(file);
                var missingCount = enKeys.Count(k => !keys.Contains(k));
                var baseline = DesktopMissingBaselines.TryGetValue(name, out var b) ? b : 0;
                if (missingCount > baseline)
                {
                    failures.Add($"{name}: {missingCount} missing keys (baseline {baseline})");
                }
            }
        }

        Assert.That(failures, Is.Empty, string.Join(Environment.NewLine, failures));
    }

    /// <summary>
    /// Verifies that no new English keys in <c>AdminPanel/Properties/Resources.resx</c> are missing in Vietnamese.
    /// </summary>
    [Test]
    public void AdminPanelLocalization_NoNewMissingKeysComparedToEnglish()
    {
        var root = FindRepoRoot();
        var dir = Path.Combine(root, "server", "src", "Web", "AdminPanel", "Properties");
        var enKeys = ReadResxKeys(Path.Combine(dir, "Resources.resx"));
        var failures = new List<string>();

        foreach (var file in Directory.GetFiles(dir, "Resources.vi.resx"))
        {
            var name = Path.GetFileName(file);
            var keys = ReadResxKeys(file);
            var missingCount = enKeys.Count(k => !keys.Contains(k));
            var baseline = AdminPanelMissingBaselines.TryGetValue(name, out var b) ? b : 0;
            if (missingCount > baseline)
            {
                failures.Add($"{name}: {missingCount} missing keys (baseline {baseline})");
            }
        }

        Assert.That(failures, Is.Empty, string.Join(Environment.NewLine, failures));
    }

    /// <summary>
    /// Verifies that every entry in the Windows and macOS launcher <c>LauncherLocalization.cs</c> tables has both EN and VI text.
    /// </summary>
    [Test]
    public void LauncherLocalization_AllEntriesHaveEnglishAndVietnamese()
    {
        var root = FindRepoRoot();
        var files = new[]
        {
            Path.Combine(root, "server", "src", "ClientLauncher", "LauncherLocalization.cs"),
            Path.Combine(root, "server", "src", "ClientLauncher.Core", "LauncherLocalization.cs"),
        };

        var entryRegex = new Regex(@"\[\s*""([^""]+)""\s*\]\s*=\s*\(\s*""([^""]*)""\s*,\s*""([^""]*)""\s*\)", RegexOptions.Compiled);
        foreach (var file in files)
        {
            var content = File.ReadAllText(file);
            var matches = entryRegex.Matches(content);
            Assert.That(matches.Count, Is.GreaterThan(10), $"Expected localization entries in {Path.GetFileName(file)}");
            foreach (Match m in matches)
            {
                Assert.That(m.Groups[2].Value, Is.Not.Empty, $"{Path.GetFileName(file)} key '{m.Groups[1].Value}' has empty EN");
                Assert.That(m.Groups[3].Value, Is.Not.Empty, $"{Path.GetFileName(file)} key '{m.Groups[1].Value}' has empty VI");
            }
        }
    }

    /// <summary>
    /// Refuses the retired Vietnamese phrase <c>máy chủ</c> in <c>*.vi.resx</c>, <c>L("...", "...")</c> calls,
    /// and <c>client/web/**/vi.json</c> (must say <c>server</c>/<c>Server</c> instead).
    /// </summary>
    [Test]
    public void VietnameseCopy_RefusesRetiredMayChuWord()
    {
        var root = FindRepoRoot();
        var violations = new List<string>();
        var serverSrc = Path.Combine(root, "server", "src");
        var clientWeb = Path.Combine(root, "client", "web");

        foreach (var file in Directory.EnumerateFiles(serverSrc, "*.vi.resx", SearchOption.AllDirectories))
        {
            var doc = XDocument.Load(file);
            foreach (var data in doc.Root?.Elements("data") ?? [])
            {
                var value = data.Element("value")?.Value;
                if (value is not null && value.Contains("máy chủ", StringComparison.OrdinalIgnoreCase))
                {
                    violations.Add($"{Path.GetRelativePath(root, file)}[{data.Attribute("name")?.Value}]");
                }
            }
        }

        var lCallRegex = new Regex(@"\bL\s*\(\s*""(?:\\.|[^""\\])*""\s*,\s*""((?:\\.|[^""\\])*)""\s*\)", RegexOptions.Compiled);
        foreach (var file in Directory.EnumerateFiles(serverSrc, "*.*", SearchOption.AllDirectories)
            .Where(f => f.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".razor", StringComparison.OrdinalIgnoreCase)))
        {
            var content = File.ReadAllText(file);
            foreach (Match match in lCallRegex.Matches(content))
            {
                if (match.Groups[1].Value.Contains("máy chủ", StringComparison.OrdinalIgnoreCase))
                {
                    violations.Add($"{Path.GetRelativePath(root, file)}: {match.Groups[1].Value}");
                }
            }
        }

        foreach (var file in Directory.EnumerateFiles(clientWeb, "vi.json", SearchOption.AllDirectories))
        {
            if (file.Contains("node_modules", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (File.ReadAllText(file).Contains("máy chủ", StringComparison.OrdinalIgnoreCase))
            {
                violations.Add(Path.GetRelativePath(root, file));
            }
        }

        Assert.That(violations, Is.Empty, "Vietnamese texts must say 'server', never 'máy chủ':" + Environment.NewLine + string.Join(Environment.NewLine, violations));
    }

    private static HashSet<string> ReadResxKeys(string path)
    {
        var doc = XDocument.Load(path);
        return doc.Root?
            .Elements("data")
            .Select(e => (string?)e.Attribute("name"))
            .Where(n => !string.IsNullOrEmpty(n))
            .Select(n => n!)
            .ToHashSet(StringComparer.Ordinal) ?? [];
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
        while (dir is not null)
        {
            if (Directory.Exists(Path.Combine(dir.FullName, "client")) && Directory.Exists(Path.Combine(dir.FullName, "server")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate HNMO repository root.");
    }
}
